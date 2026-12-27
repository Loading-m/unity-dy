import bpy, sys, math
from pathlib import Path
for b in ('Blade_Zhao_v01','Bow_Yan_v01'):
    u=b.split('_')[0]
    p=sorted(Path.cwd().glob('Build/Verification/FootNations/'+b+'/*/Build/Verification/'+u+'_v01'))[-1]
    f=p.parents[2]/'AssetsSource/Models/Characters'/(u+'_v01')/(u+'.blend')
    bpy.ops.wm.open_mainfile(filepath=str(f),load_ui=False,use_scripts=False)
    m,=[o.data for o in bpy.context.scene.objects if o.type=='MESH' and o.vertex_groups]
    zeros=[v.index for v in m.vertices if v.normal.length<.9]
    zf=[t.index for t in m.polygons if t.normal.length<.9]
    zc=[k for k,v in enumerate(m.corner_normals) if v.vector.length<.9]
    print(b,'custom',m.has_custom_normals,'normal domain',m.normals_domain,'zero vertex',len(zeros),zeros[:15],'faces',len(zf),zf[:12],'corners',len(zc),zc[:10])
    relevant=set(zeros+[m.loops[i].vertex_index for i in zc])
    for v in list(relevant)[:8]:
        print('vertex',v,m.vertices[v].co, m.vertices[v].normal)
        for t in m.polygons:
            if v in t.vertices[:]:
                print(t.index,list(t.vertices),t.area,(*t.normal,),[(*m.corner_normals[x].vector,) for x in t.loop_indices])
