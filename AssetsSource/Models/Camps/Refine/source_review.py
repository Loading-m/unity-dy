"""Offline, read-only receipt checks for the three approved Studio tent directories."""
import argparse
import base64
import hashlib
import json
import struct
from pathlib import Path

HOME = Path(__file__).resolve().parent
SOURCE = HOME.parent / "Source"
SITES = {
    "Command_v01": ("CampCenter", 0., 45.75, 4.50),
    "West_v01": ("CampLeft", -14.50, 44.95, 3.82),
    "East_v01": ("CampRight", 14.50, 44.95, 3.82)
}
DIRECTIONS = ("front", "left", "back", "right")

def digest(path):
    sha = hashlib.sha256()
    with path.open("rb") as stream:
        for section in iter(lambda: stream.read(1048576), b""):
            sha.update(section)
    return sha.hexdigest()

def check(ok, label):
    if not ok:
        raise ValueError(label)

def local(folder, filename):
    path = folder/filename
    check(not path.is_symlink() and path.is_file() and folder.resolve() in path.resolve().parents,
          "Missing or non-local source " + str(filename))
    return path

def receipt(item):
    check(item in SITES, "Unrecognized site")
    folder = SOURCE/item
    journal = local(folder, "studio.json")
    review = local(folder, "review.json")
    info = json.loads(journal.read_text())
    selected = json.loads(review.read_text())
    concept = local(folder, "concept.png")
    check(digest(concept) == info["concept_sha256"], "Concept changed")
    refs = {}
    for side in DIRECTIONS:
        supplied = selected["verified_inputs"][side]
        f = selected.get("input_files",{}).get(side)
        if isinstance(supplied, dict):
            f = supplied.get("file",f)
            supplied = supplied["sha256"]
        check(isinstance(supplied,str) and len(supplied) == 64, "Missing verified " + side + " digest")
        f = f or info["views"][side]["file"]
        path = local(folder,f)
        got = digest(path)
        check(got == supplied.lower(), side + " input changed after review")
        check(digest(local(folder,info["views"][side]["file"])) == got, side + " differs from submitted view")
        refs[side] = dict(file=str(path.relative_to(folder)),sha256=got)
    check(len(set(i["sha256"] for i in refs.values())) == 4, "Repeated input direction")
    raw = local(folder, item+"_Studio.glb")
    check(info["model_sha256"] == digest(raw), "GLB is not the recorded export")
    generation = info["tasks"]["generate"]
    export = info["tasks"]["export"]
    for task in (generation,export):
        check(task["status"] == "success" and task["task_id"] and task["idempotency_key"],
              "Only completed, recorded Studio tasks are accepted")
    recipe = generation["params"]
    check(recipe["family"] == "smart_mesh" and recipe["model_version"] == "Nexus-v2.0-20260801"
          and recipe["quad"] is False and recipe["texture"] is True and recipe["texture_quality"] == "detailed",
          "Unexpected mesh or texture recipe")
    check(export["params"]["format"] == "glb" and export["export_id"], "Unexpected delivery format")
    identifier = export["params"]["source_model_id"]
    if "model_id" in generation:
        check(identifier == generation["model_id"], "Export belongs to another model")
    if generation.get("model_ids"):
        check(identifier in generation["model_ids"], "Export ID not found among the generated model IDs")
    return raw, {
        "item": item, "original": raw.name, "glb_sha256": info["model_sha256"],
        "concept_sha256": info["concept_sha256"], "verified_inputs": refs,
        "review_sha256": digest(review), "studio_sha256": digest(journal),
        "model_id":identifier, "export_id":export["export_id"],
        "generation_task":generation["task_id"], "export_task":export["task_id"],
        "model_key":generation["idempotency_key"], "export_key":export["idempotency_key"],
        "recipe":{k:recipe[k] for k in ("family","model_version","face_limit","quad","texture","texture_quality","pbr") if k in recipe},
        "requested_texture_size":export["params"].get("texture_size")
    }

class Original:
    def __init__(self,item):
        self.path,self.evidence = receipt(item)
        blob = self.path.read_bytes()
        check(struct.unpack_from("<4sII",blob)==(b"glTF",2,len(blob)),"Corrupt GLB header")
        position = 12
        chunks = {}
        while position < len(blob):
            length,kind=struct.unpack_from("<I4s",blob,position)
            position += 8
            check(kind not in chunks and position + length <= len(blob),"GLB chunk length")
            chunks[kind]=memoryview(blob)[position:position+length]
            position+=length
        doc=self.gltf=json.loads(bytes(chunks[b"JSON"]).decode("utf-8"))
        self.payload=chunks[b"BIN\x00"]
        check(doc["buffers"] and all("uri" not in b for b in doc["buffers"]) and
              all(b.get("extensions",{}).get("EXT_meshopt_compression",{}).get("fallback")
                  for b in doc["buffers"][1:]),"External buffers rejected")
        check(not doc.get("skins") and not doc.get("animations"),"Only static Studio objects expected")
        check(all("uri" not in im or im["uri"].startswith("data:image/") for im in doc.get("images",[])),
              "External image references rejected")
        check(doc.get("meshes") and doc.get("materials"), "No textured mesh")
        tris=0
        for obj in doc["meshes"]:
            for part in obj["primitives"]:
                check(part.get("mode",4)==4 and "TEXCOORD_0" in part["attributes"],"Expected textured triangles")
                count=doc["accessors"][part.get("indices",part["attributes"]["POSITION"])]["count"]
                check(count>0 and count%3==0,"Invalid index count")
                tris+=count//3
        self.tris=tris

    def tex_bytes(self,ref):
        check(ref.get("texCoord",0)==0 and not ref.get("extensions",{}).get("KHR_texture_transform"),
              "Inspect alternate UV transform before export")
        image_id = self.gltf["textures"][ref["index"]]["source"]
        image=self.gltf["images"][image_id]
        if image.get("uri"):
            data=base64.b64decode(image["uri"].split(",",1)[1],validate=True)
        else:
            view=self.gltf["bufferViews"][image["bufferView"]]
            check(view["buffer"]==0,"Images must be embedded in the GLB binary payload")
            start=view.get("byteOffset",0)
            data=bytes(self.payload[start:start+view["byteLength"]])
            check(len(data)==view["byteLength"],"Truncated image")
        return image_id, data

if __name__ == "__main__":
    parser=argparse.ArgumentParser()
    parser.add_argument("item",choices=SITES)
    name=parser.parse_args().item
    try:
        original=Original(name)
        print(json.dumps({**original.evidence,"triangles":original.tris},ensure_ascii=False,indent=2))
    except (OSError,KeyError,ValueError) as exc:
        parser.exit(2,f"{name} pending: {exc}\n")
