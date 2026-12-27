"""East-only, rigid translations of the existing detached Tripo furniture pieces.

The input is the archived, checked first fit of this exact GLB. No faces,
vertices or material slots are created, deleted or reassigned.
"""
import json
import sys
import tempfile
import shutil
from pathlib import Path
import numpy as np
import bpy
sys.dont_write_bytecode=True
sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from source_review import HOME, SITES, Original, digest, check
import geometry as geo
from views import CameraPass

item="East_v01"
key,site="CampRight",SITES[item]
master=key+".blend"
source=Original(item)
glb=source.evidence["glb_sha256"]
check(glb=="7668ffa4106a792c27525cf94b69aee2cfc58493dffa3741eb4665ee6a4eb5a4","Unreviewed source")
archive=HOME/"Archive"/item/"StudioFit_01"
deliver=HOME/"Deliver"/item
work=HOME/"Working"/item/glb[:16]
run=Path(tempfile.mkdtemp(prefix="seating.",dir=work))
target=run/"verified"
name=Path(__file__).resolve().relative_to(HOME).as_posix()
print("Work",run,flush=True)

def save(p,value):
    p.write_text(json.dumps(value,indent=2,ensure_ascii=False,allow_nan=False)+"\n")

def read_verified(root):
    entry=json.loads((root/"manifest.json").read_text())
    check(entry["recipe"]["source"]==source.evidence,"Evidence changed")
    for f,h in entry["files"].items():check(digest(root/f)==h,"Changed original "+f)
    return entry

if not archive.exists():
    first=read_verified(deliver)
    check("seating" not in first["recipe"],"No archived first fit")
    shutil.copytree(deliver,archive)
first=read_verified(archive)
recipe=first["recipe"]
for f,h in recipe["scripts"].items():check(digest(HOME/f)==h,"Base script changed")
check(recipe["blender"]==bpy.app.version_string,"Use the same Blender version")
check(recipe["site"]==list(site) and recipe["front"]==90. and recipe["burial"]==.032 and
      recipe["radius"]==3.75 and "seating" not in recipe,"Incorrect base placement")
recipe["seating"]={"archive_manifest_sha256":digest(archive/"manifest.json"),
                   "base_master_sha256":digest(archive/master),
                   "revision":"East entry 02, rigid moves only"}
recipe["scripts"][name]=digest(Path(__file__))
if deliver.is_dir():
    previous=read_verified(deliver)
    if previous["recipe"]==recipe:
        print("Current revision verified")
        raise SystemExit(0)
target.mkdir()
for f in first["files"]:
    if f.endswith(".png") and "/" not in f or f=="materials.json":
        shutil.copy2(archive/f,target/f)

bpy.ops.wm.open_mainfile(filepath=str(archive/master),load_ui=False,use_scripts=False)
objects=[o for o in bpy.context.scene.objects if o.type=="MESH"]
check(len(objects)==1 and objects[0].matrix_world.is_identity,"Unexpected transform")
obj=objects[0]
mesh=obj.data
report=json.loads((archive/"geometry.json").read_text())
old=geo.report(obj)
raw=geo.xyz(obj)
uv=geo.uv(obj)
normals=geo.world_normals(obj)
loops=geo.index(obj)
check(old["triangles"]==source.tris==22491 and old["vertices"]==30674,"Unexpected input topology")
unity=raw[:,[0,2,1]]*np.array([-1.,1.,-1.])
p,split=np.unique(np.round(unity,5),axis=0,return_inverse=True)
split=split.ravel()
parent=np.arange(len(p))
def root(i):
    while parent[i]!=i:
        parent[i]=parent[parent[i]]
        i=parent[i]
    return i
for i,j,k in split[loops.reshape((-1,3))]:
    a=root(i)
    parent[root(j)]=a
    parent[root(k)]=a
island=np.array([root(i) for i in range(len(p))])
ids=island[split]
delta=np.zeros_like(raw)
record={}

def seat(label,groups,dx,dy,dz,floor=True):
    for tag,size in groups.items():
        check(int((island==tag).sum())==size,"Component identifier changed "+label)
    selected=np.isin(ids,list(groups))
    check(not delta[selected].any(),"Object selected twice")
    a=unity[selected]
    move=np.array([dx,dy,dz])
    b=a+move
    if floor:check(-.005<=b[:,1].min()<=-.001,"Component misses ground "+label)
    record[label]=dict(groups=groups,vertices=int(selected.sum()),translation_unity_m=geo.vec(move),
        before=[geo.vec(a.min(axis=0)),geo.vec(a.max(axis=0))],after=[geo.vec(b.min(axis=0)),geo.vec(b.max(axis=0))])
    delta[selected]=(-dx,-dz,dy)
    print(label,"seated",record[label],flush=True)

# Group keys are welded *measurement* indices of the unmodified source.
# Every split vertex of a component receives the same translation.
seat("table_both_legs_brace_and_bowls",{5520:20,5539:20,5570:16,6865:20,5561:82,6503:82},0.,-.087,0.)
seat("entry_barrel_with_hoops",{4659:64,4697:64,5399:77},0.,-.084,0.)
seat("basket_clear_of_table_leg",{6799:162},-.105,-.062,-.183)
seat("rear_barrel_with_hoops",{3515:100,3523:80,3642:80,4454:101},-.13,-.056,-.15)
seat("loose_board_as_low_threshold",{5471:20},-.285,-.654,-.592)
perface=delta[loops.reshape(-1,3)]
check(not np.any(np.ptp(perface,axis=1)),"A triangle would stretch")
mesh.vertices.foreach_set("co",(raw+delta).astype(np.float32).ravel())
mesh.update()
check(np.array_equal(geo.index(obj),loops) and np.array_equal(geo.uv(obj),uv),"Topology or UV changed")
actual=geo.xyz(obj)
check(np.allclose(actual,raw+delta,atol=.0000003,rtol=0.),"Unexpected movement")
check(np.array_equal(raw[(delta==0).all(axis=1)],actual[(delta==0).all(axis=1)]),"Unselected vertex changed")
agreement=np.einsum("ij,ij->i",normals,geo.world_normals(obj))
check(agreement.min()>.99999,"Normal discontinuity")
new=geo.report(obj)
for k in ("triangles","vertices","uv_sha256","flat_faces","flat_uv_faces","slots"):
    check(old[k]==new[k],"Original mesh condition changed: "+k)
report["seating"]=dict(**recipe["seating"],groups=record,
    moved_vertices=int(np.any(delta,axis=1).sum()),normal_min_cosine=round(float(agreement.min()),9))
report["fitted"]=[new]
report["placement"]=geo.placement(objects,site)
check(report["placement"]["local_aabb"]==json.loads((archive/"geometry.json").read_text())["placement"]["local_aabb"],"Outer footprint changed")
save(run/"corrections.json",report["seating"])
bpy.context.preferences.filepaths.save_version=0
bpy.ops.wm.save_as_mainfile(filepath=str(target/master),compress=True,relative_remap=True)
bpy.ops.object.select_all(action="DESELECT")
obj.select_set(True)
bpy.context.view_layer.objects.active=obj
fbx=target/(key+".fbx")
res=bpy.ops.export_scene.fbx(filepath=str(fbx),use_selection=True,global_scale=1.,
    apply_unit_scale=True,apply_scale_options="FBX_SCALE_UNITS",object_types={"MESH"},
    axis_forward="-Z",axis_up="Y",use_space_transform=True,bake_space_transform=True,
    mesh_smooth_type="OFF",use_mesh_modifiers=False,use_tspace=True,add_leaf_bones=False,
    bake_anim=False,embed_textures=False,use_custom_props=False,path_mode="STRIP",check_existing=False)
check("FINISHED" in res and fbx.stat().st_size>1000,"Missing FBX")
report["fbx_roundtrip"]=geo.roundtrip(geo.corners(objects),fbx)
check(report["fbx_roundtrip"]["triangles"]==source.tris,"FBX triangles changed")
print("FBX roundtrip",report["fbx_roundtrip"],flush=True)
bpy.ops.wm.open_mainfile(filepath=str(target/master),load_ui=False,use_scripts=False)
check(all(i.packed_file for i in bpy.data.images if i.type=="IMAGE" and i.users),"External data dependency")
objects=[o for o in bpy.context.scene.objects if o.type=="MESH"]
proofs=target/"Previews"
proofs.mkdir()
camera=CameraPass(objects,geo.vertices(objects))
camera.beauty(proofs)
camera.broadcast(proofs,site,38.)
camera.broadcast(proofs,site,34.)
camera.view(proofs/"Entrance.png",(.2,4.5,.38),(.2,1.37,.38),1200,720,8,24.)
camera.rotate_key(180.)
camera.view(proofs/"Rear.png",(0.,-12.,2.2),(0.,0.,1.3),1280,840,8,30.,4.88)
report["previews"]=camera.record
save(target/"geometry.json",report)
files={str(f.relative_to(target)):digest(f) for f in sorted(target.rglob("*")) if f.is_file()}
save(target/"manifest.json",dict(recipe=recipe,files=files))
read_verified(target)
check(digest(source.path)==glb,"GLB changed during work")
if deliver.exists():deliver.rename(run/"prior")
try:target.rename(deliver)
except Exception:
    if (run/"prior").exists() and not deliver.exists():(run/"prior").rename(deliver)
    raise
print("Verified and delivered",deliver,flush=True)
