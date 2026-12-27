"""Blender-side read-only rest and temporary bend probes for a just-exported FootPoseBaker body.
No mesh creation, body rescale, animation export, replacement rig or file save."""
import hashlib, json, math, sys
from pathlib import Path
import bpy
import numpy as np
from mathutils import Vector, Matrix
from mathutils.bvhtree import BVHTree

dest, audit, unit=sys.argv[sys.argv.index('--')+1:]
dest,audit=map(Path,(dest,audit))
bpy.ops.wm.open_mainfile(filepath=str(dest/(unit+'.blend')),load_ui=False,use_scripts=False)
sc=bpy.context.scene
rig,=[o for o in sc.objects if o.type=='ARMATURE']
body,=[o for o in sc.objects if o.type=='MESH' and any(m.type=='ARMATURE' and m.object==rig for m in o.modifiers)]
for ob in sc.objects: ob.hide_render=(ob!=body)
mesh=body.data
B={b.name.split(':')[-1]:b for b in rig.data.bones}
world=rig.matrix_world
j={k:world@b.head_local for k,b in B.items()}
S=('Left','Right')
needed={'Hips','Spine','Spine1','Spine2','Neck','Head','socket_hand_R','socket_hand_L'}
for s in S:
    needed.update(s+b for b in ('Shoulder','Arm','ForeArm','Hand','UpLeg','Leg','Foot','ToeBase'))
    needed.update(s+'Hand'+d+str(i) for d in ('Thumb','Index','Middle','Ring','Pinky') for i in range(1,5))
assert not needed-B.keys(), 'Missing critical joint(s): '+str(sorted(needed-B.keys()))
assert len(body.material_slots)==len(mesh.uv_layers)==1 and len(B)==len(rig.data.bones)
assert not (rig.animation_data and rig.animation_data.action), 'Unexpected action in rest file'
report=dict(blender=bpy.app.version_string,failures=[],review=[],rig='Mixamo biped',stage='Blender only')
def note(ok,text,fail=False):
    if not ok: report['failures' if fail else 'review'].append(text)
def xyz(v): return [round(float(x),6) for x in v]
def asnum(a): return round(float(a),6)
def mean(a,b): return (a+b)*.5
def coords(ob):
    m=ob.data
    data=np.empty((len(m.vertices),3),dtype=np.float32)
    m.vertices.foreach_get('co',data.ravel())
    w=np.array(ob.matrix_world,dtype=np.float64)
    return data@w[:3,:3].T+w[:3,3]
def q(a,t=0.5): return asnum(np.quantile(a,t)) if len(a) else None
def length(a, b):return (a-b).length

# The FBX file is deliberately left at its native scale. This right/up/forward projection
# mirrors FootPoseBaker after Unity's FBX handedness conversion. It is for validation only.
hip=j['Hips']
right=(j['RightArm']-j['LeftArm']).normalized()
refUp=j['Head']-mean(j['LeftFoot'],j['RightFoot'])
up=(refUp-refUp.dot(right)*right).normalized()
front=up.cross(right).normalized()
note(front.dot(Vector((0,-1,0)))>.90 and up.z>.97 and right.x<-.95,'rest orientation inconsistent with +Z Unity',True)
legs={s:sum(length(j[s+a],j[s+b]) for a,b in [('UpLeg','Leg'),('Leg','Foot')]) for s in S}
span=mean(*legs.values()); assert span>1e-5
scale=.812/span
axes=np.array([right[:],up[:],front[:]])
def normalized(raw): return (raw-np.array(hip))@axes.T*scale
def canon(p):return Vector((right.dot(p-hip),up.dot(p-hip),front.dot(p-hip)))*scale
def raw(v):return hip+(right*v.x+up*v.y+front*v.z)/scale
rest=coords(body)
V=normalized(rest)
assert np.isfinite(V).all()
floor=V[:,1].min()
height=V[:,1].max()-floor
c={k:canon(v) for k,v in j.items()}
floorAt=lambda v:asnum(v.y-floor)
shoulder=mean(c['LeftArm'],c['RightArm'])
head=c['Head']
note(1.40<height<2.60,'inspect overall height including headgear',True)
note(abs(legs['Left']-legs['Right'])*scale<.025,'leg chain difference exceeds 25 mm')
note(abs(V[:,1].min())>.66 and height>1.5, 'check sole and hip relationship')
note(abs(rest[:,2].min())<.002, 'source floor not near raw z=0')
report['projection']=dict(origin='Hips',axes='metres, Unity +X right +Y up +Z forward. Quality-control estimate only; do not scale FBX again.',
    rawBlenderAxes=dict(right=xyz(right),up=xyz(up),forward=xyz(front)),rawHips=xyz(hip),rawAverageLeg=asnum(span),factor=asnum(scale),targetLeg=.812,
    groundY=asnum(floor),heightWithCrest=asnum(height),groundToHips=asnum(-floor),
    groundToShoulders=floorAt(shoulder),groundToNeck=floorAt(c['Neck']),groundToChinJoint=floorAt(head),
    shoulderSpan=asnum(length(c['LeftArm'],c['RightArm'])),
    groundToEyeLine=None,eyeLineMethod='measure from Face.png, no eyeball bones; see projection file')
note(shoulder.y<head.y and head.y-c['Neck'].y>.015,'check neck, head and shoulder order',True)
note(length(c['LeftArm'],c['RightArm'])>.2,'unusually narrow upper body')
normals=np.empty_like(rest,dtype=np.float32);mesh.vertices.foreach_get('normal',normals.ravel())
# An area-weighted average can be undefined for a collinear or opposing fan.
# Verify every rendered corner, and allow only precisely documented geometric exceptions.
bad=np.where(np.linalg.norm(normals,axis=1)<.9)[0].tolist()
rendered=np.asarray([(*n.vector,) for n in mesh.corner_normals])
note(np.isfinite(normals).all() and bad=={'Bow':[8397],'Blade':[1744,1746]}[unit]
     and np.isfinite(rendered).all() and np.linalg.norm(rendered,axis=1).min()>.999,
     'invalid normals',True)
# Weights of fingers, boots, face, torso and explicitly unweighted sockets.
groups=[g.name.split(':')[-1] for g in body.vertex_groups]
weights=np.zeros((len(V),len(groups)),dtype=np.float32)
for v in mesh.vertices:
    for g in v.groups:weights[v.index,g.group]=g.weight
def share(f):return weights[:,[i for i,b in enumerate(groups) if f(b)]].sum(axis=1)
note(float(share(lambda n:n.startswith('socket_')).max())<1e-6,'an attachment is deforming skin',True)
note((weights>1e-4).sum(axis=1).max()<=4 and np.allclose(weights.sum(axis=1),1,atol=.001),'non-normalized or excessive influences',True)
face=(V[:,1]>head.y+.025)&(V[:,1]<head.y+.145)&(abs(V[:,0]-head.x)<.065)&(V[:,2]>head.z+.015)
armInfluence=share(lambda n: n.endswith('Arm') or 'Hand' in n)
note(face.sum()>=8,'inspect narrow face sample')
faceMax=float(armInfluence[face].max()) if face.any() else 0
note(faceMax<.1,'arm influence near front of head')
chest=(V[:,1]>c['Spine1'].y)&(V[:,1]<c['Neck'].y-.02)&(abs(V[:,0])<.078)&(V[:,2]>.01)
report['weights']=dict(maxFaceArm=asnum(faceMax),faceSamples=int(face.sum()),chestArmP95=q(armInfluence[chest],.95),
    peakInfluences=int((weights>1e-4).sum(axis=1).max()),maxSumError=asnum(abs(weights.sum(axis=1)-1).max()))
report['sides']={}
centres={}
floorEach=[]
tree=BVHTree.FromPolygons(V.tolist(),[tuple(t.vertices) for t in mesh.polygons],all_triangles=True)
for s in S:
    sign=-1 if s=='Left' else 1
    side=report['sides'][s]={}
    thigh,knee,ankle,toe=(c[s+t] for t in ('UpLeg','Leg','Foot','ToeBase'))
    side30=(V[:,0]*sign>0)&(abs(V[:,0]-ankle.x)<.152)&(abs(V[:,2]-ankle.z)<.337)&(V[:,1]<ankle.y+.021)
    boots=V[side30]
    note(len(boots)>6 and thigh.y>knee.y>ankle.y>toe.y,'wrong leg height/order: '+s,True)
    if len(boots)<1: raise ValueError('No boot vertices near '+s+' ankle')
    level=boots[:,1].min();floorEach.append(level)
    low=boots[boots[:,1]<level+.012]
    advance=(toe-ankle).z
    note(advance>.01,'toe not forward: '+s,True)
    note(abs(level-floor)<.022,'inspect boot landing: '+s)
    axle=(ankle-thigh).normalized()
    kneeOffset=(knee-thigh)-axle*(knee-thigh).dot(axle)
    note(kneeOffset.z>-.048,'backward knee: '+s)
    side.update(rawLeg=asnum(legs[s]),leg=asnum(legs[s]*scale),hip=xyz(thigh),knee=xyz(knee),ankle=xyz(ankle),toe=xyz(toe),
        kneeAboveGround=floorAt(knee),kneePoleOffset=xyz(kneeOffset),toeAdvance=asnum(advance),soleHeight=asnum(level-floor),
        sole12mmSamples=len(low),soleCentre=xyz(low.mean(axis=0)),ankleToSole=asnum(ankle.y-level),
        bootDepth=asnum(np.ptp(boots[:,2])),bootWidth=asnum(np.ptp(boots[:,0])),shoulderHeight=floorAt(c[s+'Arm']))
    name='socket_hand_'+s[0]
    assert B[name].parent==B[s+'Hand'],name+' is not attached to the hand'
    wrist,elbow,socket=(c[s+'Hand'],c[s+'ForeArm'],c[name])
    index,pinky,middle,tip=(c[s+'Hand'+n] for n in ('Index1','Pinky1','Middle3','Middle4'))
    knuckles=mean(index,pinky)
    grip=socket.copy();method='socket'
    if length(middle,tip)<.066 and length(knuckles,tip)<.112:
        candidate=.5*knuckles+.32*tip+.18*middle
        if length(candidate,grip)>.032:grip=candidate;method='curled_fingers'
    elif length(grip,wrist)<.048:
        grip=knuckles;method='knuckles'
    if not .036<=length(grip,wrist)<=.175:
        grip=wrist+(wrist-elbow).normalized()*.088;method='forearm_fallback'
        note(False,'check hand fit: '+s+' uses forearm fallback')
    palm=(grip-wrist).normalized()
    along=index-pinky
    axis=along-palm*along.dot(palm)
    if axis.length_squared<1e-6: axis=Vector((0,0,1))-palm*palm.z
    axis.normalize()
    assert axis.length_squared>.5
    centres[s]=grip.copy()
    hand=V[share(lambda n:n.startswith(s+'Hand'))>.25]
    note(len(hand)>4,'missing hand weights: '+s,True)
    dist=np.linalg.norm(hand-np.array(grip),axis=1).min() if len(hand) else 1.
    note(dist<.075,'palm reference detached: '+s,True)
    probe=tree.find_nearest(grip)
    # Diagnostic only. A gloved fist may be closed. A hit does not prove weapon clipping.
    rays=[]
    for d in (axis,-axis):
        _,_,_,hit=tree.ray_cast(grip,d,.10);rays.append(asnum(hit) if hit is not None else None)
    side['hand']=dict(shoulder=xyz(c[s+'Arm']),elbow=xyz(elbow),wrist=xyz(wrist),socket=xyz(socket),grip=xyz(grip),
        gripRule=method,gripAxis=xyz(axis),forearmLength=asnum(length(wrist,elbow)),gripAboveGround=floorAt(grip),
        wristToGrip=asnum(length(wrist,grip)),deltaFromSocket=asnum(length(grip,socket)),
        nearestHandVertex=asnum(dist),nearestMeshSurface=asnum(probe[3]),axialSurfaceDistance=rays,
        handVertexCount=len(hand),requiresWeaponTest=True)
note(max(floorEach)-min(floorEach)<.025,'uneven soles')
report['soleDifference']=asnum(max(floorEach)-min(floorEach))

# Read the shell itself at three thigh elevations. The descriptor includes any layered
# lamellae and cloth in that section. It is not a claim that a skirt was segmented.
knee=mean(c['LeftLeg'],c['RightLeg']); pelvis=mean(c['LeftUpLeg'],c['RightUpLeg'])
edges=np.array([tuple(e.vertices) for e in mesh.edges],dtype=np.int32)
a,b=edges[:,0],edges[:,1]
section=[]
for z in (pelvis.y-.085,mean(pelvis,knee).y,knee.y+.075):
    subset=((V[a,1]<z)!=(V[b,1]<z))
    lo,hi=V[a[subset]],V[b[subset]]
    ring=lo+(hi-lo)*((z-lo[:,1])/(hi[:,1]-lo[:,1]))[:,None]
    # Reject detached sleeves of an A-pose when measuring the hip envelope.
    ring=ring[np.abs(ring[:,0])<.255]
    if not len(ring):continue
    gap=ring[np.abs(ring[:,0])<.055]
    section.append(dict(aboveGround=asnum(z-floor),crossings=len(ring),front=asnum(ring[:,2].max()),
        rear=asnum(ring[:,2].min()),width=asnum(np.ptp(ring[:,0])),middleDepth=asnum(np.ptp(gap[:,2])) if len(gap) else None))
hipBand=(V[:,1]<pelvis.y+.08)&(V[:,1]>knee.y-.025)&(np.abs(V[:,0])<.26)
hem=hipBand & (np.abs(V[:,0])<.076)
report['lowerArmor']=dict(hipBandSamples=int(hipBand.sum()),sections=section,
        frontCandidateGroundP05=q(V[hem&(V[:,2]>.095),1]-floor,.05),rearCandidateGroundP05=q(V[hem&(V[:,2]<-.095),1]-floor,.05),
        scope='Shell cross-sections include underlying legs. Confirm hem, open slit and clearance in Skirt and Step views.')
note(len(section)==3,'inspect hip and knee sections')

# Render the actual REST mesh to avoid sub-pixel rounding from blended identity transforms.
# POSE evaluation and bind-vs-rest residual are independently checked below.
rig.data.pose_position='REST'
bpy.context.view_layer.update()
sc.render.engine='BLENDER_WORKBENCH'
sc.render.resolution_percentage=100
sc.render.image_settings.file_format='PNG'
sc.render.image_settings.color_mode='RGB'
sc.render.film_transparent=False
sc.render.use_file_extension=True
sc.view_settings.view_transform='Standard'
shade=sc.display.shading
shade.light='STUDIO';shade.color_type='TEXTURE';shade.show_shadows=False
shade.show_specular_highlight=False
shade.show_cavity=False
shade.show_object_outline=False
shade.background_type='WORLD'
if not sc.world:sc.world=bpy.data.worlds.new('Review studio')
sc.world.color=(.060,.074,.093)
mat=mesh.materials[0]
bsdf=next(n for n in mat.node_tree.nodes if n.type=='BSDF_PRINCIPLED')
texture=bsdf.inputs['Base Color'].links[0].from_node
assert texture.type=='TEX_IMAGE' and texture.image.packed_file
mat.node_tree.nodes.active=texture
camera=bpy.data.objects.new('QA',bpy.data.cameras.new('QA'));sc.collection.objects.link(camera);sc.camera=camera
camera.data.type='ORTHO';camera.data.clip_start=.001;camera.data.clip_end=15
look=(audit/'Views');look.mkdir(exist_ok=True)
def photo(name, target, direction, vertical, w=720, h=960):
    outward=direction.normalized()
    # X right on screen, Y up, Z pointing from the model to the camera.
    axisX=up.cross(outward).normalized()
    axisY=outward.cross(axisX).normalized()
    camera.matrix_world=Matrix((axisX,axisY,outward)).transposed().to_4x4()
    camera.location=raw(target)+outward*(3.5/scale)
    camera.data.ortho_scale=vertical*max(1,w/h)/scale
    sc.render.resolution_x=w;sc.render.resolution_y=h
    sc.render.filepath=str(look/(name+'.png'))
    bpy.context.view_layer.update()
    bpy.ops.render.render(write_still=True)
focus=Vector((0,floor+height*.5,0))
framing=max(height*1.105,float(np.ptp(V[:,0]))*4/3*1.05)
for label,d in (('Front',front),('Back',-front),('SideL',-right),('SideR',right),('Quarter',front+.73*right+.09*up)):
    photo(label,focus,d,framing)
photo('Phone',focus,front+.59*right+.64*up,framing*1.04,450,600)
faceAt=head+Vector((0,.10,0))
photo('Face',faceAt,front,.445,840,840)
report['faceView']=dict(image='Views/Face.png',pixels=840,midAboveSole=floorAt(faceAt),
                        row0TopAboveSole=asnum(faceAt.y-floor+.445*.5),verticalMetres=.445,
                        method='viewer eye row measured downwards from top, at pixel centre',
                        sha256=hashlib.sha256((look/'Face.png').read_bytes()).hexdigest())
for s in S:
    sign=-1 if s=='Left' else 1
    photo('Grip_'+s,centres[s],front*.54+right*sign-up*.15,.31,560,560)
photo('Skirt',mean(knee,pelvis),front+.5*right,.96,640,720)

# Pose in memory only. No animation, keyframes or modified meshes are exported.
# Probe head stability under arm movement and the thigh seam under a long step.
def evaluated():
    bpy.context.view_layer.update()
    obj=body.evaluated_get(bpy.context.evaluated_depsgraph_get())
    return normalized(coords(obj))
def swing(key,axis,degree):
    bone=rig.pose.bones[B[key].name]
    pivot=(world@bone.matrix).translation
    matrix=Matrix.Translation(pivot)@Matrix.Rotation(math.radians(degree),4,axis)@Matrix.Translation(-pivot)
    bone.matrix=world.inverted()@matrix@world@bone.matrix
    bpy.context.view_layer.update()
rig.data.pose_position='POSE'
before=evaluated()
report['maxBindResidualMetres']=round(float(np.linalg.norm(before-V,axis=1).max()),10)
note(np.linalg.norm(before-V,axis=1).max()<.002,'off-rest deformation in saved .blend',True)
starting={b.name:b.matrix_basis.copy() for b in rig.pose.bones}
for s,degree in (('Left',48),('Right',35)):
    swing(s+'Arm',right,degree)
    swing(s+'ForeArm',right,20)
lift=evaluated()
faceDelta=np.linalg.norm((lift-before)[face],axis=1)
chestDelta=np.linalg.norm((lift-before)[chest],axis=1)
photo('ShoulderCheck',mean(head,shoulder),front+.27*right,1.21,720,720)
photo('SkirtArmOnly',mean(knee,pelvis),front+.5*right,.96,640,720)
lowerOnly=hipBand&(np.abs(V[:,0])<min(abs(c['RightHand'].x),abs(c['LeftHand'].x))*.62)&(V[:,1]<pelvis.y-.06)
lowerDelta=np.linalg.norm((lift-before)[lowerOnly],axis=1)
swing('LeftUpLeg',right,33);swing('LeftLeg',right,-46)
swing('RightUpLeg',right,-20);swing('RightLeg',right,-12)
bend=evaluated()
photo('Step',mean(knee,pelvis),front*.72-right,.99,640,720)
photo('StepFront',mean(knee,pelvis),front,.99,640,720)
restLen=np.linalg.norm(before[a]-before[b],axis=1)
bendLen=np.linalg.norm(bend[a]-bend[b],axis=1)
inSkirt=hipBand[a]&hipBand[b]&(restLen>.005)
stretch=bendLen[inSkirt]/restLen[inSkirt]
growth=bendLen[inSkirt]-restLen[inSkirt]
# Coincident vertices are often split on UV boundaries. Compare their posed separation.
owner={}; pairs=[]
for i,v in enumerate(rest):
    pos=tuple(np.round(v,6))
    if pos in owner:pairs.append((i,owner[pos]))
    else:owner[pos]=i
motionSeam=np.array([np.linalg.norm(bend[i]-bend[k]) for i,k in pairs])
report['bendProbe']=dict(temporaryOnly=True,armMotionLowerBodyMax=asnum(lowerDelta.max()) if len(lowerDelta) else None,faceMotionMax=asnum(faceDelta.max()) if len(faceDelta) else None,
    chestMotionP95=q(chestDelta,.95),skirtEdges=len(stretch),skirtStretchP99=q(stretch,.99),
    skirtGrowthMax=asnum(growth.max()) if len(growth) else None,coincidentPairs=len(pairs),
    maxSeamMotion=asnum(motionSeam.max()) if len(pairs) else None)
note(not len(lowerDelta) or lowerDelta.max()<=.02, 'check arm-induced distortion below waist')
note(not len(faceDelta) or faceDelta.max()<=.004,'inspect raised-arm face drift over 4 mm')
note(not len(motionSeam) or motionSeam.max()<=.006,'inspect moving coincident seam over 6 mm')
note(not len(stretch) or np.quantile(stretch,.99)<2.3,'inspect skirt strain in Step views')
for b in rig.pose.bones: b.matrix_basis=starting[b.name]
restored=evaluated()
note(np.linalg.norm(restored-before,axis=1).max()<.0002,'pose reset failed',True)
report['visualReview']='Views/Front, SideL, SideR, Back, Quarter, Phone, Face, Grip_Left, Grip_Right, ShoulderCheck, Skirt, SkirtArmOnly, Step, StepFront. Rest and stress previews only; inspect in game with separate weapons.'
(audit/'calibration.json').write_text(json.dumps(report,indent=2,ensure_ascii=False,allow_nan=False)+'\n')
print('Checked',unit,'leg span',span,'m per file unit',scale,'structural failures',report['failures'],'inspection notes',report['review'])
