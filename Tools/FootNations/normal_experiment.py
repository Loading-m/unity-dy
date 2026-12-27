import bpy, sys, math, numpy as np
from pathlib import Path
for b in ('Bow_Yan_v01',):
    u=b.split('_')[0]
    p=sorted(Path.cwd().glob('Build/Verification/FootNations/'+b+'/*/Build/Verification/'+u+'_v01'))[-1]
    f=p.parents[2]/'AssetsSource/Models/Characters'/(u+'_v01')/(u+'.blend')
    for k in (1,2,3,4):
        bpy.ops.wm.open_mainfile(filepath=str(f),load_ui=False,use_scripts=False)
        m,=[o.data for o in bpy.context.scene.objects if o.type=='MESH' and o.vertex_groups]
        zeros=[v.index for v in m.vertices if v.normal.length<.9]
        zc=[j for j,v in enumerate(m.corner_normals) if v.vector.length<.9]
        normals=[(*n.vector,) for n in m.corner_normals];source=np.array(normals)
        if k>1:
            for e in m.edges:
                if zeros[0] in e.vertices[:] and (k>2 or 8390 in e.vertices[:] or 8403 in e.vertices[:]):
                    e.use_edge_sharp=True
            m.update()
        if k==1 or k==4:
            for t in m.polygons:
                for i in t.loop_indices:
                    if i in zc:normals[i]=(*t.normal,)
        else:
            for i in zc:normals[i]=(0.,0.,1.)
        m.attributes.remove(m.attributes.get('custom_normal'))
        att=m.attributes.new('custom_normal','FLOAT_VECTOR','CORNER')
        att.data.foreach_set('vector',np.array(normals,dtype=np.float32).ravel())
        m.update()
        print('has custom',m.has_custom_normals)
        m.update()
        target=np.array([(*n.vector,) for n in m.corner_normals])
        delta=np.linalg.norm(target-source,axis=1); delta[zc]=0.
        print(k,len(zc),np.linalg.norm(target,axis=1).min(),np.sum(delta>0),np.sum(delta>.0002),delta.max(),target[zc].round(4).tolist())