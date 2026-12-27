"""Explicit exceptions for the two approved asset hashes. The source files are immutable.
Only set six zero-valued loop normals at the one approved Yan vertex. Float corner
storage avoids perturbing unrelated normals by a second int16 recompression."""
import bpy,json,sys
import numpy as np
from pathlib import Path
dest,audit,role,phase=sys.argv[sys.argv.index('--')+1:]
dest,audit=Path(dest),Path(audit)
assert role in ('Bow','Blade')
bpy.ops.wm.open_mainfile(filepath=str(dest/(role+'.blend')),load_ui=False,use_scripts=False)
s=bpy.context.scene
rig,=[o for o in s.objects if o.type=='ARMATURE']
ob,=[o for o in s.objects if o.type=='MESH' and o.vertex_groups]
m=ob.data
def corners():
    return np.asarray([(*n.vector,) for n in m.corner_normals],dtype=np.float32)
old=corners()
bad=np.where(np.linalg.norm(old,axis=1)<.90)[0].tolist()
vbad=[v.index for v in m.vertices if v.normal.length<.9]
assert np.isfinite(old).all()
deg=[t.index for t in m.polygons if t.area==0]
e=dict(role=role,invalidAveragedVertices=vbad,zeroAreaFace=deg,invalidRenderedCorners=bad,unchangedOtherCorners=len(old)-len(bad))
if role=='Blade':
    assert vbad==[1744,1746] and deg==[862] and not bad
    assert list(m.polygons[862].vertices)==[1744,1745,1746]
    e.update(note="Studio face 862 (912/913/914) is collinear. Preserve points and all three valid original rendered custom normals.")
else:
    assert vbad==[8397] and deg==[] and bad==[38231,38232,38236,38239,38242,38245]
    assert all(m.loops[k].vertex_index==8397 for k in bad)
    assert all(np.array_equal(old[k],(0,0,0)) for k in bad)
    n=old.copy()
    for k in bad:
        t=m.polygons[k//3]
        assert k in t.loop_indices and t.area>0 and t.normal.length>.999
        n[k]=t.normal[:]
    m.attributes.remove(m.attributes['custom_normal'])
    field=m.attributes.new('custom_normal','FLOAT_VECTOR','CORNER')
    field.data.foreach_set('vector',n.ravel())
    m.update()
    assert np.array_equal(corners(),n) and np.linalg.norm(n,axis=1).min()>.999
    e.update(note="At one bind vertex a fan of six opposing faces cancels its mean. Give each previously zero corner the existing incident face normal.",applied=n[bad].tolist())
    bpy.ops.object.select_all(action='DESELECT')
    for o in (ob,rig):o.select_set(True)
    bpy.context.view_layer.objects.active=rig
    bpy.context.preferences.filepaths.save_version=0
    bpy.ops.wm.save_as_mainfile(filepath=str(dest/(role+'.blend')),relative_remap=True,compress=True)
    bpy.ops.export_scene.fbx(filepath=str(dest/(role+'.fbx')),use_selection=True,global_scale=1.,apply_unit_scale=True,
       apply_scale_options='FBX_SCALE_UNITS',object_types={'ARMATURE','MESH'},use_mesh_modifiers=False,mesh_smooth_type='OFF',
       axis_forward='-Z',axis_up='Y',add_leaf_bones=False,use_armature_deform_only=False,
       bake_anim=False,path_mode='STRIP',embed_textures=False)
(audit/('corner-audit-'+phase+'.json')).write_text(json.dumps(e,indent=2)+'\n')
