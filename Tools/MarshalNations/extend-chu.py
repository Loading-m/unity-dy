"""Offline correction for the approved Chu marshal, after the PBR pass.
Only move the proximal right sleeve. No remesh, added geometry or rig edits.
"""
from pathlib import Path
import hashlib, json, sys, struct
import bpy

raw, root = [Path(f).resolve() for f in sys.argv[sys.argv.index("--")+1:]]
if raw.name != "Marshal_Source.glb" or raw.parent.name != "Marshal_Chu_v01" or root.name != "Marshal_Chu_v01":
    raise ValueError("Only the reviewed Chu marshal is supported")
if root == raw.parent or raw.parent in root.parents:
    raise ValueError("Run this in a new staging directory, never on source files")
if hashlib.sha256(raw.read_bytes()).hexdigest()!="c5b485ee31bf24259541d94451a4253eec29f181f633f926992c7ddb8a288254":
    raise ValueError("Different Chu marshal source. Recheck sleeve islands.")
for name in ("Marshal.blend","Marshal.fbx","Albedo.png","MetallicGloss.png","Normal.png","geometry.json"):
    obj=root/name
    if not obj.is_file() or obj.is_symlink():raise ValueError("Missing staged input "+name)
geo=json.loads((root/"geometry.json").read_text())
if "sleeve" in geo:raise ValueError("Use the uncorrected, freshly refined body")
bpy.ops.wm.open_mainfile(filepath=str(root/"Marshal.blend"),use_scripts=False,load_ui=False)
arm, = [o for o in bpy.context.scene.objects if o.type=='ARMATURE']
body, = [o for o in bpy.context.scene.objects if o.type=='MESH' and o.vertex_groups]
mesh=body.data
assert len(mesh.vertices)==13689 and len(mesh.polygons)==21038 and len(arm.data.bones)==71 and mesh.has_custom_normals
space=body.matrix_world.inverted()@arm.matrix_world
a=space @ arm.data.bones["mixamorig:RightArm"].head_local
b=space @ arm.data.bones["mixamorig:RightForeArm"].head_local
assert abs((b-a).length-.1469713)<.00001
axis=(b-a).normalized()
def structural_data():
    h=hashlib.sha256()
    for poly in mesh.polygons:h.update(struct.pack("<III",*poly.vertices))
    for layer in mesh.uv_layers:
        for x in layer.data:h.update(struct.pack("<2f",*x.uv))
    for v in mesh.vertices:
        h.update(struct.pack("<I",v.index))
        for g in v.groups:h.update(struct.pack("<If",g.group,g.weight))
    for bone in arm.data.bones:
        h.update(bone.name.encode())
        for row in bone.matrix_local:h.update(struct.pack("<4f",*row))
    return h.hexdigest()
structure=structural_data()
original=[v.co.copy() for v in mesh.vertices]
old_normals=[x.vector.copy() for x in mesh.corner_normals]
before=[f.normal.copy() for f in mesh.polygons]
slopes={}
# Resolve split UV seam vertices for island selection only. A few torso
# vertices are also assigned to RightArm, so weight alone is insufficient.
known={}
parents=[known.setdefault(tuple(round(x,5) for x in v.co),v.index) for v in mesh.vertices]
def leader(i):
    while parents[i]!=i:
        parents[i]=parents[parents[i]]
        i=parents[i]
    return i
for e in mesh.edges:
    i,j=e.vertices
    parents[leader(j)]=leader(i)
parts={}
for v in mesh.vertices:parts.setdefault(leader(v.index),[]).append(v)
allowed=set()
for k,part in parts.items():
    if not any(body.vertex_groups[max(x.groups,key=lambda g:g.weight).group].name=="mixamorig:RightArm" for x in part if x.groups):continue
    if len(part) in (1165,108,61):allowed.add(k)
assert sorted(len(parts[k]) for k in allowed)==[61,108,1165]

# Apply a C1 extension in the bind frame. Preserve the profile at the
# elbow and slide only the hidden, open end of the sleeve under the plate.
near,far,reach=.084,.144,.071
for v in mesh.vertices:
    if leader(v.index) not in allowed or not v.groups:continue
    dominant=max(v.groups,key=lambda g:g.weight)
    if body.vertex_groups[dominant.group].name!="mixamorig:RightArm":continue
    t=(v.co-a).dot(axis)
    if t<.082 or t>.149:raise ValueError("Upper sleeve bounds changed")
    if t>=far:continue
    u=max(0,(t-near)/(far-near))
    blend=1-u*u*(3-2*u)
    v.co -= axis*(reach*blend)
    slopes[v.index]=1+6*u*(1-u)*reach/(far-near)
assert 190<=len(slopes)<=242
mesh.update()
# Rotate only the stretched cloth normals by the inverse transpose of the
# local stretch. Keep intentional splits along the original hard edges.
for loop in mesh.loops:
    if loop.vertex_index in slopes:
        n=old_normals[loop.index]
        normal=n+axis*(n.dot(axis)*(1/slopes[loop.vertex_index]-1))
        old_normals[loop.index]=normal.normalized()
mesh.normals_split_custom_set(old_normals)
mesh.update()
assert structure==structural_data()
assert all(i in slopes or (v.co-original[i]).length<1e-7 for i,v in enumerate(mesh.vertices))
def stats():
    flips=[f.index for f in mesh.polygons if f.normal.dot(before[f.index])<-.005]
    return {"moved":len(slopes),"reach":reach,"axis_start":near,"axis_end":far,
            "max_shift":max((v.co-original[v.index]).length for v in mesh.vertices),
            "topology_uv_weights_rig":structure,"normal_flips":len(flips)}
summary=stats()
print("Upper sleeve correction",summary)
assert summary["normal_flips"]==0
geo["sleeve"]=summary
bpy.ops.object.select_all(action="DESELECT")
for obj in (arm,body):obj.select_set(True)
bpy.context.view_layer.objects.active=arm
bpy.context.preferences.filepaths.save_version=0
bpy.ops.wm.save_as_mainfile(filepath=str(root/"Marshal.blend"),check_existing=False,relative_remap=False)
bpy.ops.export_scene.fbx(filepath=str(root/"Marshal.fbx"),use_selection=True,global_scale=1.,apply_unit_scale=True,
   apply_scale_options="FBX_SCALE_UNITS",object_types={"ARMATURE","MESH"},use_mesh_modifiers=False,mesh_smooth_type="OFF",
   axis_forward="-Z",axis_up="Y",add_leaf_bones=False,use_armature_deform_only=False,
   bake_anim=False,path_mode="STRIP",embed_textures=False)
(root/"geometry.json").write_text(json.dumps(geo,ensure_ascii=False,indent=2)+"\n")
