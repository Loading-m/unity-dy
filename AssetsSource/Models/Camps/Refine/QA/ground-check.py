"""Measure the finished asset's skirt and rope stakes, in Unity local metres."""
from pathlib import Path
import json
import sys
import bpy
import numpy as np
import math
from mathutils import Vector
from mathutils.bvhtree import BVHTree

sys.dont_write_bytecode=True
sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from source_review import HOME,SITES,check,digest
from geometry import vertices,vec

name=sys.argv[sys.argv.index("--")+1]
key=SITES[name][0]
output=HOME/"Deliver"/name
master=output/(key+".blend")
manifest=json.loads((output/"manifest.json").read_text())
check(digest(master)==manifest["files"][master.name],"Unverified master")
bpy.ops.wm.open_mainfile(filepath=str(master),load_ui=False,use_scripts=False)
meshes=[o for o in bpy.context.scene.objects if o.type=="MESH"]
v=vertices(meshes)
unity=np.column_stack((-v[:,0],v[:,2],-v[:,1]))
low=unity[unity[:,1]<.45]
check(len(low)>0,"No ground contact")
mx,mz=np.ptp(unity,axis=0)[[0,2]]*.5
report={}
for label,perp,para,sign,half,across in [
        ("front",2,0,-1,mz,mx), ("back",2,0,1,mz,mx),
        ("left",0,2,-1,mx,mz), ("right",0,2,1,mx,mz)]:
    near=low[(low[:,perp]*sign)>.69*half]
    edges=np.linspace(-across,across,17)
    heights=[]
    for a,b in zip(edges[:-1],edges[1:]):
        points=near[(near[:,para]>=a)&(near[:,para]<b)]
        heights.append(round(float(points[:,1].min()),4) if len(points) else None)
    report[label]=heights
print("Unity local Y at 16 intervals on each wall",flush=True)
print(json.dumps(report,indent=2),flush=True)
print("Global profile",vec(np.quantile([y for line in report.values() for y in line if y!=None],[0.,.25,.5,.75,.90,.95,1.])),flush=True)
for p in [(0.,-1.75),(0.,1.75),(-2.,-1.8),(2.,-1.8)]:
    near=unity[(np.abs(unity[:,0]-p[0])<.45)&(np.abs(unity[:,2]-p[1])<.65)]
    if len(near):
        print("probe",p,"min/max",vec(near.min(axis=0)),vec(near.max(axis=0)))
print("Visible surface cast toward +Z, X=0, measured local Z:")
for height in [.18,.50,1.,1.20,1.40,1.60,1.8,2.,2.2,2.4,2.8,3.2,3.6,4.]:
    hits=[o.ray_cast((0.,8.,height),(0.,-1.,0.)) for o in meshes]
    z=min([-hit[1].y for hit in hits if hit[0]],default=None)
    print(round(height,3),round(z,4) if z is not None else "-")

# Sample from the same camera matrices as the delivered proofs. Flag the
# portion of first intersections that would be hidden by Unity Cull Back.
proofs=json.loads((output/"geometry.json").read_text())["previews"]
graph=bpy.context.evaluated_depsgraph_get()
trees=[BVHTree.FromObject(obj,graph) for obj in meshes]
assert all(obj.parent is None and obj.matrix_world.is_identity for obj in meshes)
for view in proofs:
    eye=Vector(view["eye"])
    aim=Vector(view["target"])
    forward=(aim-eye).normalized()
    basis=forward.to_track_quat('-Z','Y').to_matrix()
    w,h=view["dimensions"]
    left,top,right,bottom=view["pixel_bounds"]
    unit=view["ortho"]/h if view["ortho"] else 2*math.tan(math.radians(view["vertical_fov"])*.5)/h
    count=0
    rear=0
    exposed=0
    for i in np.linspace(max(left,0),min(w,right),260):
        for j in np.linspace(max(top,0),min(h,bottom),180):
            offset=basis @ Vector(((i-.5*w)*unit,(.5*h-j)*unit,0))
            ray=forward if view["ortho"] else (forward+offset).normalized()
            origin=eye+offset if view["ortho"] else eye
            hits=[t.ray_cast(origin,ray) for t in trees]
            found=[v for v in hits if v[0] is not None]
            if not found:continue
            count+=1
            p,n,_,_=min(found,key=lambda h:h[3])
            if n.dot(ray)>0:
                rear+=1
                p=p+ray*.00015
                follow=[t.ray_cast(p,ray) for t in trees]
                if all(v[0] is None or v[1].dot(ray)>0 for v in follow):
                    exposed+=1
    print("Backface risk",view["file"],"samples",count,"first hit",rear,
          "exposed",exposed,"percent",round(exposed*100./max(1,count),4))
