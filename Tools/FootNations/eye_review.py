"""Render unmodified source, intermediate stages and FBX with constant view. No saves to imported files."""
import bpy,sys,os,json,math,mathutils
from pathlib import Path
from mathutils import Vector, Matrix
from mathutils.bvhtree import BVHTree
import numpy as np
root=Path.cwd(); batch=sys.argv[sys.argv.index('--')+1]; role=batch.split('_')[0]
D=root/'AssetsSource/Models/Characters'/batch
rep=json.loads((D/'foot-report.json').read_text())
W=root/rep['evidencePath']/'Build/Verification'/(role+'_v01')
out=root/'Build/Verification/Eye/'/batch;out.mkdir(parents=True,exist_ok=True)
raw=D/(role+'_Source.glb')
results={}
for tag,src in [('Source',raw)]+[(x,W/(x+'.glb')) for x in ('Facing','Face','Body','Torso','Refined')]+[('FBX',D/(role+'.fbx'))]:
    bpy.ops.wm.read_factory_settings(use_empty=True)
    if tag=='FBX':
        bpy.ops.import_scene.fbx(filepath=str(src),use_custom_normals=True,use_anim=False)
    else:
        bpy.ops.import_scene.gltf(filepath=str(src),merge_vertices=False)
    bpy.context.view_layer.update()
    s=bpy.context.scene;m,=[o for o in s.objects if o.type=='MESH' and len(o.data.polygons)>80]
    for o in s.objects:
        if o.type=='ARMATURE':o.data.pose_position='REST'
    bpy.context.view_layer.update()
    vs=[m.matrix_world@v.co for v in m.data.vertices]
    mn=Vector([min(v[i] for v in vs) for i in range(3)])
    mx=Vector([max(v[i] for v in vs) for i in range(3)])
    size=mx-mn;mid=(mx+mn)/2;h=size.z
    s.render.engine="BLENDER_WORKBENCH"
    s.render.resolution_percentage=100;s.render.image_settings.file_format="PNG";s.render.image_settings.color_mode="RGB"
    s.view_settings.view_transform="Standard";s.world=bpy.data.worlds.new("Studio");s.world.color=(.04,.06,.08)
    mask=s.display.shading;mask.color_type='TEXTURE';mask.show_shadows=False;mask.show_specular_highlight=False;mask.show_cavity=False;mask.show_object_outline=False
    mat=m.data.materials[0]
    im=next(n for n in mat.node_tree.nodes if n.type=='TEX_IMAGE')
    mat.node_tree.nodes.active=im
    angle=90 if size.y>size.x else 0
    cam=bpy.data.objects.new("lens",bpy.data.cameras.new("lens"));cam.data.type='ORTHO';s.collection.objects.link(cam);s.camera=cam
    centre=mid.copy();centre.z=mn.z+h*.82
    cam.location=centre+Vector((math.sin(math.radians(angle)),-math.cos(math.radians(angle)),.019))*h*3.5
    cam.rotation_euler=(centre-cam.location).to_track_quat('-Z','Y').to_euler();cam.data.ortho_scale=h*.182
    s.render.resolution_x=s.render.resolution_y=850
    bpy.context.view_layer.update()
    for light in ('FLAT','STUDIO'):
        for cull in ([False,True] if tag in ('FBX','Refined') else [False]):
            mask.light=light;mask.show_backface_culling=cull
            if tag not in ('Source','Refined','FBX'):continue
            s.render.filepath=str(out/(tag+'_'+light+('_cull' if cull else '')+'.png'))
            bpy.ops.render.render(write_still=True)
    local=[cam.matrix_world.inverted()@v for v in vs]
    tree=BVHTree.FromPolygons(local,[t.vertices for t in m.data.polygons],all_triangles=True)
    transform=cam.matrix_world.inverted().to_3x3()@m.matrix_world.to_3x3().inverted().transposed()
    def pixel(x,y):
        pt=Vector(((x+.5-425)/850*cam.data.ortho_scale,(425-y-.5)/850*cam.data.ortho_scale,0))
        direction=Vector((0,0,-1))
        samples=[]
        for _ in range(5):
            v,n,i,l=tree.ray_cast(pt,direction)
            if v==None:break
            t=m.data.polygons[i]
            v0,v1,v2=[local[j] for j in t.vertices]
            bary=mathutils.geometry.barycentric_transform(v,v0,v1,v2,Vector((1,0,0)),Vector((0,1,0)),Vector((0,0,1)))
            normal=Vector((0,0,0));uv=Vector((0,0))
            for j,k in enumerate(t.loop_indices):
                normal+=bary[j]*(transform@m.data.corner_normals[k].vector)
                uv+=bary[j]*m.data.uv_layers.active.data[k].uv
            normal.normalize();samples.append(dict(index=i,uv=[round(t,6) for t in uv],depth=round(-v.z/h,6),face=[round(x,4) for x in n],smooth=[round(x,4) for x in normal]))
            pt=v+direction*.00001
        return samples
    results[tag]={str((x,y)):pixel(x,y) for x in (344,480) for y in (86,94,98,104,110,114)}
    (out/'rays.json').write_text(json.dumps(results,indent=2))
