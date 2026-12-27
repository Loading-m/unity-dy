"""Blender export of a verified, body-specific stage3 result. No upload, reduction or animation."""
import bpy, os, sys, json
from pathlib import Path
from mathutils import Vector

src, out = map(lambda x: Path(x).resolve(), sys.argv[sys.argv.index('--')+1:][:2])
unit=out.name.split('_')[0]
bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.gltf(filepath=str(src), merge_vertices=False)
rig, = [o for o in bpy.context.scene.objects if o.type == 'ARMATURE']
print('meshes',[(o.name,len(o.vertex_groups)) for o in bpy.context.scene.objects if o.type=='MESH'])
body, = [o for o in bpy.context.scene.objects if o.type == 'MESH' and o.vertex_groups]
bpy.context.view_layer.update()
assert len(body.data.uv_layers) and body.vertex_groups and len(body.material_slots)==1
assert any(m.type=='ARMATURE' and m.object==rig for m in body.modifiers)
bones=rig.data.bones
def point(name):
    return rig.matrix_world @ bones[name].head_local
def vec(v):return [round(t,6) for t in v]
assert point('mixamorig:LeftHand').x > point('mixamorig:RightHand').x
materials=body.data.materials[0]
materials.name=unit+'Lamellar'
nodes=materials.node_tree.nodes
bsdf=next(n for n in nodes if n.type=='BSDF_PRINCIPLED')
def texture(name):
    node=bsdf.inputs[name]
    if node.is_linked:
        tex=node.links[0].from_node
        if tex.type=='TEX_IMAGE':return tex.image
        if tex.type=='NORMAL_MAP':return tex.inputs['Color'].links[0].from_node.image
albedo=texture('Base Color')
assert albedo and albedo.size[0]>0
for im,name in [(albedo,'Albedo'),(texture('Normal'),'Normal')]:
    if not im:continue
    im.filepath_raw=str(out/(name+'.png'))
    im.file_format='PNG'
    im.save()
    im.pack()
if not bsdf.inputs['Roughness'].is_linked:bsdf.inputs['Roughness'].default_value=.56
mesh=body.data
mesh.calc_loop_triangles()
vertices=[body.matrix_world@v.co for v in mesh.vertices]
info=dict(mesh=body.name,tris=len(mesh.loop_triangles),verts=len(vertices),bones=len(bones),
          image=list(albedo.size),feet=min(p.z for p in vertices),top=max(p.z for p in vertices),
          joints={b.name:vec(point(b.name)) for b in bones},
          maps=[(n.image.name,list(n.image.size)) for n in nodes if n.type=='TEX_IMAGE' and n.image])
assert 0 < info['tris'] <= 22000 and {'socket_hand_R','socket_hand_L'} <= set(info['joints'])
assert max(len([g for g in v.groups if g.weight>.0001]) for v in mesh.vertices)<=4
bpy.ops.object.select_all(action='DESELECT')
for ob in (body,rig):ob.select_set(True)
bpy.context.view_layer.objects.active=rig
bpy.context.preferences.filepaths.save_version=0
bpy.ops.wm.save_as_mainfile(filepath=str(out/f'{unit}.blend'),relative_remap=True,compress=True)
bpy.ops.export_scene.fbx(filepath=str(out/f'{unit}.fbx'),use_selection=True,global_scale=1.,apply_unit_scale=True,
   apply_scale_options='FBX_SCALE_UNITS',object_types={'ARMATURE','MESH'},use_mesh_modifiers=False,mesh_smooth_type='OFF',
   axis_forward='-Z',axis_up='Y',add_leaf_bones=False,use_armature_deform_only=False,
   bake_anim=False,path_mode='STRIP',embed_textures=False)
(out/'geometry.json').write_text(json.dumps(info,ensure_ascii=False,indent=2)+'\n')
print(unit,'exported',info['tris'],info['bones'],info['image'],info['feet'],info['top'])
