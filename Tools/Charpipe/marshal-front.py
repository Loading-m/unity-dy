"""Use the upstream axis detector before the chin scan. The Studio GLB can face +X."""
import os,sys,bpy
sys.path.insert(0,sys.argv[-3])
import refine_body as upstream
upstream.reset_scene()
rig,body=upstream.import_glb(sys.argv[-2])
facing=upstream.front_of(rig)
upstream.face_front(rig,body,turn=facing=='+x')
bpy.context.view_layer.update()
assert upstream.front_of(rig)=='+z'
print(f'Marshal front before chin scan {facing} -> +z')
upstream.export_glb(sys.argv[-1])
