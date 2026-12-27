from pathlib import Path
import sys,os,runpy,math
def examine(b):
    a=runpy.run_path('Tools/Charpipe/verify-roster.py')
    s=Path('AssetsSource/Models/Characters')/b;u=b.split('_')[0]
    p=sorted(Path('Build/Verification/FootNations').glob(b+'/*/Build/Verification/'+u+'_v01'))[-1]
    f=p.parents[2]/'AssetsSource/Models/Characters'/(u+'_v01')/(u+'.fbx')
    for stage in [s/(u+'_Source.glb'),s/(u+'_Skin.glb'),p/'Refined.glb',f]:
        if stage.suffix=='.glb':
            g=a['GLB'](stage.read_bytes())
            faces=g.indices;pos=g.positions;n=g.doc['accessors'][g.attributes['NORMAL']]
            if n['componentType']==5120:
                import struct
                v=g.doc['bufferViews'][n['bufferView']]; data=g.view(n['bufferView'])
                normals=[w/127 for j in range(n['count']) for w in struct.unpack_from('<bbb',data,n.get('byteOffset',0)+v.get('byteStride',3)*j)]
            else:normals=g.values(g.attributes['NORMAL'],'VEC3')
        else:
            tree=a['fbx'](stage.read_bytes()); geo,=[n for n in tree.all(b'Geometry') if n.props[2]==b'Mesh']
            faces=[i if i>=0 else -i-1 for i in geo.value(b'PolygonVertexIndex')];pos=geo.value(b'Vertices')
            normals=geo.one(b'LayerElementNormal').value(b'Normals')
        z=[i//3 for i in range(0,len(normals),3) if math.hypot(*normals[i:i+3])<.9]
        orphan=list(set(range(len(pos)//3))-set(faces))
        print(stage.name,'zero normals',len(z),z[:20],'unreferenced',len(orphan),orphan[:20])
        deg=[]
        for i in range(0,len(faces),3):
            A,B,C=[pos[k*3:k*3+3] for k in faces[i:i+3]]
            x,y=[tuple(w-v for w,v in zip(d,A)) for d in (B,C)]
            cp=[x[j]*y[k]-x[k]*y[j] for j,k in [(0,1),(1,2),(2,0)]]
            if math.hypot(*cp)<1.e-12: deg.append((i//3,list(faces[i:i+3]),list(A),list(B),list(C)))
        print('degenerate',len(deg),deg[:2])
if __name__=='__main__':
    for b in sys.argv[1:]:examine(b)
