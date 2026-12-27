"""Read-only three-way comparison of reviewed inputs, Studio exports and final assets."""
import json
import sys
import hashlib
import struct
from pathlib import Path

sys.dont_write_bytecode=True
sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from source_review import HOME, SOURCE, Original, SITES, check, digest

def load(p):
    return json.loads(p.read_text())

def check_files(root,files):
    for rel,sha in files.items():
        p=root/rel
        check(not p.is_symlink() and root in p.resolve().parents and p.is_file() and digest(p)==sha,
              "Changed or non-local file "+str(p))

def size(p):
    with p.open("rb") as f:
        header=f.read(24)
    check(header[:8]==b"\x89PNG\r\n\x1a\n" and header[12:16]==b"IHDR","Not PNG "+str(p))
    return list(struct.unpack(">II",header[16:24]))

base_scripts={p.name:digest(p) for p in sorted(HOME.glob("*.py"))}
expected={"Command_v01":30688,"West_v01":21642,"East_v01":22491}
inventory={}
for item,site in SITES.items():
    src=Original(item)
    actual=src.evidence
    folder=HOME/"Deliver"/item
    m=load(folder/"manifest.json")
    recipe=m["recipe"]
    geometry=load(folder/"geometry.json")
    check(geometry["source"]==recipe["source"]==actual,"Receipt differs from immutable source: "+item)
    check(actual["recipe"]["pbr"] and actual["requested_texture_size"]==4096,"Incorrect PBR export")
    check(load(SOURCE/item/"review.json")["subject"]==item,"Swapped review")
    check(recipe["item"]==item and recipe["site"]==list(site),"Incorrect site")
    scripts=base_scripts.copy()
    if item=="East_v01":
        extra="QA/east-seat.py"
        scripts[extra]=digest(HOME/extra)
        archive=HOME/"Archive"/item/"StudioFit_01"
        original=load(archive/"manifest.json")
        check(original["recipe"]["source"]==actual and original["recipe"]["scripts"]==base_scripts,
              "Archived original has different provenance")
        check_files(archive,original["files"])
        check(recipe["seating"]["archive_manifest_sha256"]==digest(archive/"manifest.json") and
              recipe["seating"]["base_master_sha256"]==digest(archive/(site[0]+".blend")),
              "Wrong first fit for furniture")
        check(geometry["seating"]["normal_min_cosine"]>.99999 and
              all(-.005<=g["after"][0][1]<=0 for g in geometry["seating"]["groups"].values()),
              "Furniture placement needs review")
    check(scripts==recipe["scripts"],"Refinement script changed: "+item)
    check_files(folder,m["files"])
    reread=geometry["fbx_roundtrip"]
    check(src.tris==expected[item]==reread["triangles"]==sum(o["triangles"] for o in geometry["fitted"]),
          "Triangle count changed")
    check(reread["matched_corners"]==src.tris*3 and reread["max_uv_error"]==0 and
          reread["min_normal_cosine"]>.99999,"FBX mismatch")
    check(geometry["placement"]["horizontal_radius"]<=site[3],"Navigation radius exceeded")
    mats=load(folder/"materials.json")
    check(len(mats)==1 and mats[0]["key"]==site[0],"Unexpected material slot")
    mat=mats[0]
    raw=src.gltf["materials"][0]
    pbr=raw["pbrMetallicRoughness"]
    references={"Albedo":pbr["baseColorTexture"],"Normal":raw["normalTexture"],
                "MetallicSmoothness":pbr["metallicRoughnessTexture"]}
    if "occlusionTexture" in raw:references["AO"]=raw["occlusionTexture"]
    check(raw.get("doubleSided",False)==mat["double_sided"] and set(mat["maps"])==set(references),
          "Original material channels differ")
    for kind,ref in references.items():
        data=mat["maps"][kind]
        index,blob=src.tex_bytes(ref)
        check(index==data["source_image"] and hashlib.sha256(blob).hexdigest()==data["source_sha256"],
              "Wrong embedded source "+item+" "+kind)
        filename=data["file"]
        check(filename==site[0]+"_"+kind+".png" and m["files"][filename]==data["sha256"] and
              size(folder/filename)==data["size"]==[4096,4096] and data["max_channel_error"]<=1/255,
              "Wrong texture "+item+" "+kind)
        if item=="East_v01":
            check(m["files"][filename]==original["files"][filename],"PBR changed during furniture correction")
    for camera in geometry["previews"]:
        f="Previews/"+camera["file"]
        check(f in m["files"] and camera["dimensions"]==size(folder/f),"Wrong preview size")
    inventory[item]=dict(glb=actual["glb_sha256"],glb_bytes=src.path.stat().st_size,
         studio=actual["studio_sha256"],review=actual["review_sha256"],model_id=actual["model_id"],
         export_id=actual["export_id"],manifest=digest(folder/"manifest.json"),triangles=src.tris,
         double_sided=mat["double_sided"],maps_4096=len(references),deliverables=len(m["files"]),
         fbx=m["files"][site[0]+".fbx"],scripts=scripts)
for name in ("glb","model_id","export_id","fbx"):
    check(len(set(v[name] for v in inventory.values()))==3,"Repeated asset "+name)
print(json.dumps(dict(items=inventory,total_triangles=sum(v["triangles"] for v in inventory.values()),
    total_maps_4096=sum(v["maps_4096"] for v in inventory.values()),
    total_deliverables=sum(v["deliverables"] for v in inventory.values())),indent=2))
