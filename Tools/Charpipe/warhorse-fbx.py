"""Blender stage for Warhorse_v01. Local, full mesh, real four-leg skin and measured tack markers.
Run from project root with Blender -b --factory-startup --python-exit-code 1 -P Tools/Charpipe/warhorse-fbx.py
"""
from pathlib import Path
from math import radians
import json, bpy
from mathutils import Vector, Matrix

dst=Path(__file__).resolve().parents[2]/'AssetsSource/Models/Warhorse/Warhorse_v01'
bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.gltf(filepath=str(dst/'Warhorse_Source.glb'),merge_vertices=False)
rig,=[o for o in bpy.context.scene.objects if o.type=='ARMATURE']
body,=[o for o in bpy.context.scene.objects if o.type=='MESH' and o.vertex_groups]
for obj in list(bpy.context.scene.objects):
    if obj.type=='MESH' and obj!=body:bpy.data.objects.remove(obj,do_unlink=True)
bpy.context.view_layer.update()
assert any(m.type=='ARMATURE' and m.object==rig for m in body.modifiers)
mesh=body.data
mesh.calc_loop_triangles()
assert 0<len(mesh.loop_triangles)<22500 and mesh.uv_layers and len(mesh.materials)==1
assert max(sum(g.weight>0.0001 for g in v.groups) for v in mesh.vertices)<=4
bones=rig.data.bones
for limb in range(2):
    for side in ('Left','Right'):
        for j in range(4+limb):assert f'tripo::{limb}_{side}_Limb_{j}' in bones
assert (rig.matrix_world@bones['tripo::Head_2'].head_local).x>.28
verts=[body.matrix_world@v.co for v in mesh.vertices]
def avg(group):return sum(group,Vector())/len(group)
def vec(items):return [round(n,6) for n in items]
# This character faces +X in the source file. Locate the central dip in the
# seat between both saddle bows, stirrup floors and left/right cheek rings.
row=[]
for i in range(-9,-1):
    x=i/100
    pts=[p for p in verts if abs(p.x-x)<.009 and abs(p.y)<.044]
    if pts:row.append((max(p.z for p in pts),x))
height=min(z for z,x in row)
seat_x=sum(x for z,x in row if z<=height+.006)/sum(z<=height+.006 for z,x in row)
points={'Saddle':Vector((seat_x,0,height))}
for side,sign in [('L',1),('R',-1)]:
    group=[p for p in verts if p.y*sign>.104 and abs(p.x)<.1 and p.z<.46]
    ring=avg(sorted(group,key=lambda p:p.z)[:17]);ring.z+=.006
    points['Stirrup_'+side]=ring
    cheek=[p for p in verts if .421<p.x<.462 and .731<p.z<.77]
    bit=avg(sorted(cheek,key=lambda p:-p.y*sign)[:20]);bit.y+=sign*.003
    points['Bit_'+side]=bit
# Preserve the root and joint matrices together. The armature is the sole
# parent of both the body and its four real skinned leg chains.
scale=1.612/height
frame=Matrix.Scale(scale,4)@Matrix.Rotation(radians(-90),4,'Z')
rig.matrix_world=frame@rig.matrix_world
rig.name='WarhorseSkeleton'
body.name='WarhorseSkin'
bpy.context.view_layer.update()
for name,pos in points.items():
    node=bpy.data.objects.new(name,None)
    bpy.context.collection.objects.link(node)
    node.location=frame@pos
    node.empty_display_size=.06
    node.empty_display_type='PLAIN_AXES'
mat=mesh.materials[0]
mat.name='WarhorseLamellar'
bsdf=next(n for n in mat.node_tree.nodes if n.type=='BSDF_PRINCIPLED')
albedo=bsdf.inputs['Base Color'].links[0].from_node.image
assert albedo and albedo.size[0]>0
albedo.filepath_raw=str(dst/'Albedo.png')
albedo.file_format='PNG'
albedo.save()
albedo.pack()
bsdf.inputs['Roughness'].default_value=.57
bpy.context.preferences.filepaths.save_version=0
bpy.ops.object.select_all(action='SELECT')
bpy.context.view_layer.objects.active=rig
bpy.context.view_layer.update()
info=dict(tris=len(mesh.loop_triangles),vertices=len(verts),bones=len(bones),albedo=list(albedo.size),
          original_facing='+X',facing='-Y',height=max(p.z for p in verts)*scale,
          scale=scale,markers={name:vec(frame@pt) for name,pt in points.items()},
          joints={b.name:vec(rig.matrix_world@b.head_local) for b in bones})
(dst/'geometry.json').write_text(json.dumps(info,ensure_ascii=False,indent=2)+'\n')
bpy.ops.wm.save_as_mainfile(filepath=str(dst/'Warhorse.blend'),relative_remap=True,compress=True)
bpy.ops.export_scene.fbx(filepath=str(dst/'Warhorse.fbx'),use_selection=True,global_scale=1.,apply_unit_scale=True,
   apply_scale_options='FBX_SCALE_UNITS',object_types={'ARMATURE','MESH','EMPTY'},use_mesh_modifiers=False,
   mesh_smooth_type='OFF',axis_forward='-Z',axis_up='Y',add_leaf_bones=False,use_armature_deform_only=False,
   bake_anim=False,path_mode='STRIP',embed_textures=False)
print('Warhorse',info['tris'],info['bones'],info['albedo'],info['markers'])
