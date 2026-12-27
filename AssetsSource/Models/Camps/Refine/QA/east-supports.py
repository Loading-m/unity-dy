"""Measure original East front furniture support without changing a single vertex."""
import sys
from pathlib import Path
import json
import bpy
import numpy as np

sys.dont_write_bytecode=True
sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from source_review import HOME,check,digest
from geometry import xyz,index,vec

base=HOME/"Deliver"/"East_v01"
file=base/"CampRight.blend"
check(json.loads((base/"manifest.json").read_text())["files"][file.name]==digest(file),"Unverified master")
bpy.ops.wm.open_mainfile(filepath=str(file),load_ui=False,use_scripts=False)
for obj in bpy.context.scene.objects:
    if obj.type!="MESH":continue
    v=xyz(obj)[:,[0,2,1]]*np.array([-1.,1.,-1.])
    # Analyze shared positions in a scratch graph to recover each support,
    # retaining the original UV splits in Blender and its export.
    p,idx=np.unique(np.round(v,5),axis=0,return_inverse=True)
    ids=idx.ravel()[index(obj).reshape((-1,3))]
    partition=np.arange(len(p))
    def root(i):
        while partition[i]!=i:
            partition[i]=partition[partition[i]]
            i=partition[i]
        return i
    for a,b,c in ids:
        A=root(a)
        partition[root(b)]=A
        partition[root(c)]=A
    island=np.array([root(i) for i in range(len(p))])
    for g in np.unique(island):
        group=p[island==g]
        low=group.min(axis=0)
        hi=group.max(axis=0)
        if hi[0]<-1.25 or low[0]>.8 or hi[2]<-2.8 or len(group)<4:continue
        print("Support",g,len(group),"XYZ min",vec(low),"max",vec(hi))
    x,y,z=p.T
    for a,b in [(-.79,-.56),(-.56,-.29),(-.29,.0),(.0,.27),(.27,.40)]:
        group=p[(x>a)&(x<b)&(z<-0.15)&(z>-1.85)&(y<.45)]
        if len(group):
            print("Door",a,b,"minimum",vec(group[group[:,1].argmin()]))
