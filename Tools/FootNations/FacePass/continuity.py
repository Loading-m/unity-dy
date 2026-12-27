"""Face-only custom corner normals on two approved Blender bodies. No underlying vertex, texture,
UV, skeleton, weight or other material change. Input camera and contours measured from verified
840x840 Face.png. Estimate continuous lighting normals over the real front surface (MLS local normals)."""
import bpy,sys,hashlib,math,json,shutil
from pathlib import Path
import numpy as np
from mathutils import Matrix,Vector
from mathutils.bvhtree import BVHTree
batch,where=sys.argv[sys.argv.index('--')+1:]
unit=batch.split('_')[0]
regions={
 'Pike_Chu_v01':('fe487a25707fd475fbad3a87df456239ebb244aa7326494ea165c79d654cd1f1',
      [(304,374),(347,371),(398,382),(454,368),(496,372),(513,403),(514,448),(497,512),(476,553),(430,584),(401,592),(380,587),(348,566),(319,517),(297,447),(296,410)]),
 'Blade_Zhao_v01':('f4f1571434010288c3a95b6f2b2d54ecbcb3c624a4c82bc2671a9985a2b7d954',
      [(317,351),(374,362),(409,358),(456,361),(496,350),(514,378),(519,437),(491,522),(471,558),(434,584),(400,591),(365,576),(332,544),(306,481),(292,427),(296,389)])}
sha,polygon=regions[batch]
base=Path.cwd()/'AssetsSource/Models/Characters'/batch
out=Path(where).resolve()
assert out.is_relative_to(Path.cwd()/'Build/Verification/FacePass')
out.mkdir(parents=True,exist_ok=True)
src=base/(unit+'.blend')
assert hashlib.sha256(src.read_bytes()).hexdigest()==sha
bpy.ops.wm.open_mainfile(filepath=str(src),load_ui=False,use_scripts=False)
sc=bpy.context.scene
ob,=[o for o in sc.objects if o.type=='MESH' and o.vertex_groups]
rig,=[o for o in sc.objects if o.type=='ARMATURE']
mat=ob.data.materials[0]
assert np.max(np.abs(np.array(ob.matrix_world)-np.eye(4)))<1e-6
m=ob.data
ge=json.loads((base/'geometry.json').read_text())
p=ge['calibration']['projection']
factor=p['factor']
up=Vector(p['rawBlenderAxes']['up']).normalized()
outward=Vector(p['rawBlenderAxes']['forward']).normalized()
axisX=up.cross(outward).normalized()
axisY=outward.cross(axisX).normalized()
basis=np.asarray([axisX[:],axisY[:],outward[:]],dtype=np.float64)
head=Vector(ge['joints']['mixamorig:Head'])
origin=head+axisY*(.10/factor)
px_factor=factor*840/.445
verts=np.asarray([v.co[:] for v in m.vertices],dtype=np.float64)
screen=(verts-np.asarray(origin))@basis.T*px_factor
screen[:,0]+=420;screen[:,1]=420-screen[:,1]
def distance(u,v):
    x,y=polygon[-1]
    d=1e10
    inside=False
    for a,b in polygon:
        dx,dy=a-x,b-y
        t=max(0.,min(1.,((u-x)*dx+(v-y)*dy)/(dx*dx+dy*dy)))
        d=min(d,(u-x-t*dx)**2+(v-y-t*dy)**2)
        if (y>v)!=(b>v) and u<x+dx*(v-y)/dy:inside=not inside
        x,y=a,b
    return math.sqrt(d) if inside else -math.sqrt(d)
bvh=BVHTree.FromPolygons(screen.tolist(),[t.vertices[:] for t in m.polygons],all_triangles=True)
def surface(x,y):
    v,_,_,_=bvh.ray_cast(Vector((x,y,1500)),Vector((0,0,-1)))
    return v.z if v is not None else -1e10
samples=np.asarray([(u,v,surface(u,v)) for u in range(288,530,3) for v in range(343,595,3) if distance(u,v)>1.])
assert len(samples)>2950 and samples[:,2].min()>10
def smooth(t):
    t=max(0.,min(1.,t));return t*t*(3-2*t)
def local(x,y):
    # Weighted local least squares on depth samples from the actual surface.
    # Progressive bandwidth leaves the bridge and nose slightly more articulated.
    sigma=16.8-4.6*math.exp(-((x-405.)/28.)**2-((y-472.)/47.)**2)
    use=samples[(abs(samples[:,0]-x)<3*sigma)&(abs(samples[:,1]-y)<3*sigma)]
    u=(use[:,0]-x)/sigma;v=(use[:,1]-y)/sigma
    A=np.stack((u,v,np.ones(len(u))),axis=1)
    w=np.exp(-.5*(u**2+v**2))
    f=np.linalg.solve(A.T@(w[:,None]*A), A.T@(w*use[:,2]))
    n=np.asarray((-f[0]/sigma,f[1]/sigma,1.))
    n=n@basis
    return n/np.linalg.norm(n)
def normals():return np.array([n.vector[:] for n in m.corner_normals],dtype=np.float32)
before=normals()
after=before.copy()
normal_by_pos={};evidence={};by_vertex={}
headGroup=ob.vertex_groups['mixamorig:Head'].index
for i,(x,y,z) in enumerate(screen):
    if not (289<x<522 and 346<y<594 and z>10):continue
    d=distance(x,y)
    if d<.01:continue
    if sum(g.weight for g in m.vertices[i].groups if g.group==headGroup)<.85:continue
    gap=surface(x,y)-z
    if gap>19:continue
    key=tuple(verts[i])
    if key not in normal_by_pos: normal_by_pos[key]=local(x,y)
    by_vertex[i]=(normal_by_pos[key],smooth(d/15.))
    evidence[i]=[round(float(q),4) for q in (x,y,z,d,gap)]
for k,l in enumerate(m.loops):
    value=by_vertex.get(l.vertex_index)
    if value is None:continue
    n,w=value
    a=before[k]*(1-w)+n*w
    after[k]=a/np.linalg.norm(a)
target=np.flatnonzero(np.any(before!=after,axis=1)).tolist()
assert 250<len(target)<9000 and np.min(np.linalg.norm(after,axis=1))>.999
m.attributes.remove(m.attributes['custom_normal'])
m.attributes.new('custom_normal','FLOAT_VECTOR','CORNER').data.foreach_set('vector',after.ravel())
m.update()
assert np.array_equal(normals(),after)
bpy.ops.object.select_all(action='DESELECT')
for o in (ob,rig):o.select_set(True)
bpy.context.view_layer.objects.active=rig
bpy.context.preferences.filepaths.save_version=0
# Keep the original packed texture and URI, with no link to the original directory.
for tex in (n.image for n in mat.node_tree.nodes if n.type=='TEX_IMAGE'):tex.filepath_raw='//Albedo.png'
bpy.ops.wm.save_as_mainfile(filepath=str(out/(unit+'.blend')),relative_remap=False,compress=True)
bpy.ops.export_scene.fbx(filepath=str(out/(unit+'.fbx')),use_selection=True,global_scale=1.,apply_unit_scale=True,
   apply_scale_options='FBX_SCALE_UNITS',object_types={'ARMATURE','MESH'},use_mesh_modifiers=False,mesh_smooth_type='OFF',
   axis_forward='-Z',axis_up='Y',add_leaf_bones=False,use_armature_deform_only=False,
   bake_anim=False,path_mode='STRIP',embed_textures=False)
angle=np.rad2deg(np.arccos(np.clip((before*after).sum(axis=1)[target],-1.,1.)))
proof=dict(batch=batch,inputBlend=sha,vertices=evidence,corners=target,unchangedCorners=len(before)-len(target),
           projectionContour=polygon,originalHeadWeightFloor=.85,
           uniquePositions=len(normal_by_pos),deltaDegrees=np.quantile(angle,[.50,.90,1]).tolist())
(out/'face-mask.json').write_text(json.dumps(proof,indent=2)+'\n')
print('Face-only',batch,'mask',len(normal_by_pos),'changed',len(target),'degrees',proof['deltaDegrees'])
