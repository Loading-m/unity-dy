"""Idempotent Blender staging. No Studio calls, mesh construction or topology changes."""
import argparse
from datetime import datetime
import json
import math
from pathlib import Path
import sys
import tempfile
import bpy

sys.dont_write_bytecode=True
sys.path.insert(0,str(Path(__file__).resolve().parent))
from source_review import HOME, Original, SITES, check, digest
import geometry as geo
from pbr import extract
from views import CameraPass

def write(path,obj):
    path.write_text(json.dumps(obj,indent=2,ensure_ascii=False,allow_nan=False)+"\n")

def options():
    parser=argparse.ArgumentParser()
    parser.add_argument("item",choices=SITES)
    parser.add_argument("action",choices=("inspect","finish"))
    parser.add_argument("--angles",type=int,nargs="+",default=[0,90,180,270])
    parser.add_argument("--front",type=float)
    parser.add_argument("--radius",type=float)
    parser.add_argument("--bury",type=float,default=0.)
    parser.add_argument("--note",default="")
    return parser.parse_args(sys.argv[sys.argv.index("--")+1:])

def export_fbx(path,meshes):
    bpy.ops.object.select_all(action="DESELECT")
    for obj in meshes:obj.select_set(True)
    bpy.context.view_layer.objects.active=meshes[0]
    result=bpy.ops.export_scene.fbx(filepath=str(path),use_selection=True,
        global_scale=1.,apply_unit_scale=True,apply_scale_options='FBX_SCALE_UNITS',
        object_types={'MESH'},axis_forward='-Z',axis_up='Y',use_space_transform=True,
        bake_space_transform=True,mesh_smooth_type='OFF',use_mesh_modifiers=False,
        use_tspace=True,add_leaf_bones=False,bake_anim=False,embed_textures=False,
        use_custom_props=False,path_mode='STRIP',check_existing=False)
    check('FINISHED' in result and path.stat().st_size>1000, "FBX not written")

def main():
    opt=options()
    site=SITES[opt.item]
    base=site[0]
    original=Original(opt.item)
    key=original.evidence["glb_sha256"][:16]
    workspace=HOME/"Working"/opt.item/key
    workspace.mkdir(parents=True,exist_ok=True)
    run=Path(tempfile.mkdtemp(prefix=opt.action+".",dir=workspace))
    print("Working",run,flush=True)
    inspection=workspace/"compass.json"
    destination=HOME/"Deliver"/opt.item
    radius=opt.radius if opt.radius is not None else site[3]-.07
    check(math.isfinite(radius) and 1.0<radius<=site[3],"Radius exceeds CampSite")
    if opt.action=="finish":
        check(opt.front is not None and math.isfinite(opt.front),"Specify measured --front angle")
        check(inspection.is_file(),"Inspect this exact original before selecting a door")
        inspected=json.loads(inspection.read_text())
        check(inspected["source"]["glb_sha256"]==original.evidence["glb_sha256"] and
              inspected["source"]["verified_inputs"]==original.evidence["verified_inputs"],
              "Source changed after inspection")
    recipe=dict(item=opt.item,source=original.evidence,site=list(site),radius=radius,
                front=opt.front,burial=opt.bury,review_note=opt.note,blender=bpy.app.version_string,
                scripts={s.name:digest(s) for s in sorted(HOME.glob("*.py"))})
    if opt.action=="finish" and (destination/"manifest.json").is_file():
        prior=json.loads((destination/"manifest.json").read_text())
        if prior["recipe"]==recipe and all((destination/f).is_file() and digest(destination/f)==sha
                                             for f,sha in prior["files"].items()):
            print("Existing verified output unchanged:",destination,flush=True)
            return
    write(run/"receipt.json",recipe)
    objects=geo.model_import(original.path,original.tris)
    source=[geo.report(o) for o in objects]
    fit=geo.fit(objects,radius,opt.front if opt.action=="finish" else 0,opt.bury)
    for n,obj in enumerate(objects):
        obj.name=base+"_%02d"%n
        obj.data.name=obj.name
    fitted=[geo.report(o) for o in objects]
    for a,b in zip(source,fitted,strict=True):
        for prop in ("triangles","vertices","uv_sha256"):
            check(a[prop]==b[prop],"Changed "+prop)
    qa={"source":original.evidence,"imported":source,"fitted":fitted,
        "fit":fit,"placement":geo.placement(objects,site)}
    write(run/"geometry.json",qa)
    print("Placement",json.dumps(qa["placement"]),flush=True)
    print("Topology",json.dumps(fitted),flush=True)
    if opt.action=="inspect":
        rig=CameraPass(objects,geo.vertices(objects))
        rig.compass(run,opt.angles)
        qa.update(directory=run.name,views=rig.record)
        write(run/"compass.json",qa)
        write(inspection,qa)
        print("Inspect",run,flush=True)
        return

    out=run/"verified"
    out.mkdir()
    pbr=extract(original,out,run,base)
    write(out/"materials.json",pbr)
    print("Maps",[(m["key"],list(m["maps"])) for m in pbr],flush=True)
    # Preserve the native packed glTF materials in the editable master.
    for image in tuple(bpy.data.images):
        if image.type=="IMAGE" and image.users and not image.packed_file:
            image.pack()
    bpy.ops.wm.save_as_mainfile(filepath=str(out/(base+".blend")),relative_remap=True,compress=True)
    path=out/(base+".fbx")
    original_corners=geo.corners(objects)
    export_fbx(path,objects)
    qa["fbx_roundtrip"]=geo.roundtrip(original_corners,path)
    print("FBX roundtrip",qa["fbx_roundtrip"],flush=True)
    check(qa["fbx_roundtrip"]["triangles"]==original.tris,"Incorrect triangle count")
    bpy.ops.wm.open_mainfile(filepath=str(out/(base+".blend")),load_ui=False,use_scripts=False)
    objects=[o for o in bpy.context.scene.objects if o.type=="MESH"]
    check(all(im.packed_file for im in bpy.data.images if im.type=="IMAGE" and im.users),
          "Editable master has a missing external image")
    proofs=out/"Previews"
    proofs.mkdir()
    rig=CameraPass(objects,geo.vertices(objects))
    rig.beauty(proofs)
    rig.broadcast(proofs,site,38.)
    rig.broadcast(proofs,site,34.)
    qa["previews"]=rig.record
    qa["preview_note"]="Blender Cycles, Studio geometry only, no Unity render or unseen environment"
    qa["unity_note"]="Local mesh. Position root at anchor_unity. Import normals. MikkTSpace. Y up, door toward -Z."
    write(out/"geometry.json",qa)
    hashes={str(f.relative_to(out)):digest(f) for f in sorted(out.rglob("*")) if f.is_file()}
    write(out/"manifest.json",dict(recipe=recipe,files=hashes))
    check(digest(original.path)==original.evidence["glb_sha256"],"Original changed during refinement")
    destination.parent.mkdir(parents=True,exist_ok=True)
    if destination.exists():
        archived=workspace/("prior."+datetime.now().strftime("%Y%m%d-%H%M%S-%f"))
        destination.rename(archived)
        print("Prior revision preserved under",archived,flush=True)
    out.rename(destination)
    print("Deliver",destination,flush=True)

main()
