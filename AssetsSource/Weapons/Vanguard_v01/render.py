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
for n in ['Saber','Shield','Pike']:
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
 ((-.46,1.13,.94),(1.,.86,.68),78,.94),((.45,-.21,-1.07),(.65,.8,1),46,.79),
 ((1.2,.47,.28),(.72,.86,1),35,.6),((-1.,.41,-.05),(.65,.84,1),28,.72),
 ((.26,-.97,.85),(1,.67,.47),17,.94)]):
    l=B.data.lights.new('Key','AREA');l.energy=energy;l.size=size;l.color=color
    o=obj('Box'+str(i),l);o.location=xyz(pos);point(o,(0,.2,0))
c=B.data.cameras.new('Studio');c.type='ORTHO';sc.camera=obj('Studio',c)
def shot(name,wh,scale,aim,camera,roll=0):
    if '--pike' in sys.argv and name!='Pike':return
    sc.render.resolution_x,sc.render.resolution_y=wh
    sc.render.filepath=str(P/(name+'.png'))
    c.ortho_scale=scale;sc.camera.location=xyz(camera)
    point(sc.camera,aim)
    sc.camera.rotation_euler=(sc.camera.rotation_euler.to_quaternion()@Quaternion((0,0,1),roll)).to_euler()
    B.ops.render.render(write_still=True)
import sys
def place(name,center,spin=0,tilt=0):
    o=models[name];o.location=xyz(center)
    q=Quaternion((0,1,0),tilt)@Quaternion((0,0,1),spin)
    if name!='Shield':q=q@Quaternion((1,0,0),-pi/2)
    o.rotation_euler=q.to_euler()
test='--test' in sys.argv
place('Saber',(-.56,-.41,.04),-1.35,.1)
place('Pike',(.36,-1.60,-.025),.2,.107)
place('Shield',(0,0,0),-.195,-.07)
sc.cycles.samples=7 if test else 25
shot('Xuantie',(880,928) if test else (1660,1740),1.47,(0,0,0),(.04,.28,3.7))
if not test:
    for n,o in models.items():
        for q in models.values():q.hide_render=q!=o
        if n=='Saber':
            place(n,(0,-.409,0),-1.29)
            shot(n,(426,1740),1.415,(0,0,0),(.07,0,3.7))
            shot('Hilt',(736,1390),.62,(0,-.36,0),(.68,.47,2.1),-.035)
        if n=='Shield':
            place(n,(0,0,0),-.21)
            shot(n,(1450,1450),.809,(0,0,.06),(.16,.22,3.2))
            shot('Back',(980,980),.808,(0,0,.065),(.75,.32,-2.2))
            shot('Taotie',(1120,1120),.43,(0,.006,.115),(.43,.18,2.4))
        if n=='Pike':
            place(n,(0,-.64,0),.21)
            l=B.data.lights.new('ButtLight','AREA')
            l.energy=24;l.size=.76;l.color=(.69,.84,1)
            fill=obj('TailBox',l);fill.location=xyz((-.17,-1.87,.55))
            point(fill,(0,-1.41,0))
            shot(n,(358,2100),3.37,(0,0,0),(.04,0,3.7))
            fill.hide_render=True
            place(n,(0,-1.69,0),.27)
            shot('Point',(680,1610),1.17,(0,0,0),(.06,.11,3.2))
