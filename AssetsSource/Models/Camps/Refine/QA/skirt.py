"""Read GLB skirt heights before committing the independent placement of a tent."""
import json
from pathlib import Path
import sys
import numpy as np

sys.dont_write_bytecode=True
sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from source_review import Original, SITES
from geometry import model_import,fit,vertices,vec,xyz,index

item, degrees = sys.argv[sys.argv.index("--")+1:]
source=Original(item)
objects=model_import(source.path,source.tris)
fit(objects,SITES[item][3]-.07,float(degrees),0.)
v=vertices(objects)
u=np.column_stack((-v[:,0],v[:,2],-v[:,1]))
skirt=u[u[:,1]<.45]
mx,mz=np.ptp(u,axis=0)[[0,2]]*.5
heights=[]
for label,perp,para,sign,half,across in [
        ("front",2,0,-1,mz,mx), ("back",2,0,1,mz,mx),
        ("left",0,2,-1,mx,mz), ("right",0,2,1,mx,mz)]:
    row=[]
    near=skirt[(skirt[:,perp]*sign)>.69*half]
    edges=np.linspace(-across,across,17)
    for a,b in zip(edges[:-1],edges[1:]):
        points=near[(near[:,para]>=a)&(near[:,para]<b)]
        low=float(points[:,1].min()) if len(points) else None
        if low is not None: heights.append(low)
        row.append(None if low is None else round(low,4))
    print(label,"pre-burial m",json.dumps(row))
print("Skirt m P0/P10/P25/P50/P75/P90/P95/P100",vec(np.quantile(heights,[0.,.1,.25,.5,.75,.90,.95,1.])))

# A low cloth panel may span an entire bin without any interior vertices.
# Sample the actual triangle-edge intersections instead of treating sparse
# regions as holes. Omit the ends of each side where roof/rope overhangs.
faces=np.concatenate([xyz(o)[index(o).reshape((-1,3))] for o in objects])
faces=faces[:,:,[0,2,1]]*np.array([-1.,1.,-1.])
edges=faces[:,[0,1,1,2,2,0],:].reshape((-1,2,3))
edges=edges[np.min(edges[:,:,1],axis=1)<.45]
for label,perp,para,sign,half,across in [
        ("front",2,0,-1,mz,mx), ("back",2,0,1,mz,mx),
        ("left",0,2,-1,mx,mz), ("right",0,2,1,mx,mz)]:
    a=edges[:,0]
    b=edges[:,1]
    lowest=[]
    for t in np.linspace(-across*.81,across*.81,321):
        hit=(a[:,para]<=t)^(b[:,para]<=t)
        start=a[hit]
        span=b[hit]-start
        contact=start+span*((t-start[:,para])/span[:,para])[:,None]
        row=contact[contact[:,perp]*sign>.69*half,1]
        if len(row): lowest.append(float(row.min()))
    if lowest:
        print(label,"intersecting edge samples",len(lowest),"P0/P50/P95/P100",
              vec(np.quantile(lowest,[0.,.50,.95,1.])))

if item=="East_v01":
    # Open-front supply post. Its linen awning is supported by two narrow
    # posts out in front of the main body. They need to touch independently.
    for label,x0,x1,z0,z1 in (
            ("awning-inner",.4,1.75,-3.,-2.23),
            ("awning-outer",2.,3.3,-3.,-2.23),
            ("left-front",-3.5,-2.6,-2.2,-1.42),
            ("left-door",-1.42,-.68,-2.2,-1.42),
            ("right-door",.35,.84,-2.2,-1.42),
            ("right-front",2.75,3.25,-2.2,-1.42),
            ("interior",-.7,.3,-1.41,.9)):
        x,y,z=u.T
        near=u[(x>=x0)&(x<x1)&(z>=z0)&(z<z1)&(y<.45)]
        print(label,"lowest pre-burial XYZ",vec(near[near[:,1].argmin()]) if len(near) else "inspect")
    for level in (.020,.036,.065,.115):
        low=u[u[:,1]<level]
        mapped={(round(p[0]*10),round(p[2]*10)) for p in low}
        print("Ground level",level,flush=True)
        for j in range(-26,22):
            print("%+03d"%j,"".join("*" if (i,j) in mapped else " " for i in range(-33,34)))
