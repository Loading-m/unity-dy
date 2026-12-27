"""Independent studio preview. Never transforms production meshes on disk."""
import bpy as B
from mathutils import Vector as Vec, Quaternion
from math import pi
from pathlib import Path
P=Path(__file__).resolve().parent
B.ops.wm.read_factory_settings(use_empty=True)
sc=B.context.scene
def xyz(p):return Vec((p[0],-p[2],p[1]))
def obj(n,data):
    o=B.data.objects.new(n,data);sc.collection.objects.link(o);return o
def point(o,aim):
    o.rotation_euler=(xyz(aim)-o.location).to_track_quat('-Z','Y').to_euler()
models={}
for n in ['Bow','Quiver','Arrow']:
    with B.data.libraries.load(str(P/(n+'.blend')),link=False) as (src,dst):
        dst.objects=[n]
    o=dst.objects[0];sc.collection.objects.link(o);models[n]=o
    for t in o.data.materials[0].node_tree.nodes:
        if t.type=='TEX_IMAGE':
            t.image.filepath=str(P/Path(t.image.filepath).name)
            t.image.reload()
sc.world=B.data.worlds.new('Moon')
sc.world.use_nodes=True
sc.world.node_tree.nodes['Background'].inputs[0].default_value=(.012,.018,.027,1.)
sc.render.engine='CYCLES';sc.cycles.samples=22;sc.cycles.use_denoising=True
sc.view_settings.exposure=-.9;sc.view_settings.view_transform='AgX';sc.view_settings.look='AgX - Medium High Contrast'
sc.render.resolution_percentage=100
sc.render.image_settings.file_format='PNG'
for i,(pos,color,energy,size) in enumerate([
 ((.46,1.37,.9),(1.,.8,.62),65,.85),((.4,-.21,-1.07),(.65,.8,1),31,.76),
 ((1.1,.4,.21),(1,.96,.92),20,.56),((-.5,.61,-.05),(.65,.84,1),29,.72),
 ((.3,-.97,.85),(1,.55,.31),37,.94)]):
    l=B.data.lights.new('Key','AREA');l.energy=energy;l.size=size;l.color=color
    o=obj('Box'+str(i),l);o.location=xyz(pos);point(o,(0,.2,0))
c=B.data.cameras.new('Studio');c.type='ORTHO';sc.camera=obj('Studio',c)
def shot(name,wh,scale,aim,camera,roll=0):
    sc.render.resolution_x,sc.render.resolution_y=wh
    sc.render.filepath=str(P/(name+'.png'))
    c.ortho_scale=scale;sc.camera.location=xyz(camera)
    point(sc.camera,aim)
    sc.camera.rotation_euler=(sc.camera.rotation_euler.to_quaternion()@Quaternion((0,0,1),roll)).to_euler()
    B.ops.render.render(write_still=True)
import sys
for n,o in models.items():
    for q in models.values():q.hide_render=q!=o
    if '--test' in sys.argv:continue
    if n=='Arrow':
        shot(n,(300,1540),.94,(0,0,.435),(.7,2,.435),pi/2)
        shot('Point',(570,980),.204,(0,0,.781),(.34,1.45,.781),pi/2)
        shot('Vanes',(490,1020),.243,(0,0,.105),(.91,1.18,.105),pi/2)
    if n=='Bow':
        shot(n,(560,1690),1.54,(0,0,-.075),(2.8,.06,.81))
        shot('Handle',(630,1120),.59,(0,0,0),(1.42,.12,.7))
    if n=='Quiver':
        shot(n,(600,1470),1.,(0,.45,0),(.83,1.15,-2.2))
for o in models.values():o.hide_render=False
models['Bow'].location=xyz((0,0,.245))
models['Quiver'].location=xyz((-.03,-.455,-.315))
models['Quiver'].rotation_euler[2]=pi/2+.16
models['Arrow'].location=xyz((.018,-.437,-.094))
models['Arrow'].rotation_euler=(Quaternion((1,0,0),-pi/2)@Quaternion((0,1,0),1.26)).to_euler()
shot('Hanxing',(650,940) if '--test' in sys.argv else (1180,1760),1.524,(0,0,-.062),(3,.49,.28),-.17)
