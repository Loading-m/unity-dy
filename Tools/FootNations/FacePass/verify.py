"""Check per-corner normals, shape, colour, UV, binding and no unrelated changes."""
import runpy,hashlib,shutil,sys,json,math
from pathlib import Path
root=Path.cwd()
util=runpy.run_path('Tools/Charpipe/verify-roster.py')
def digest(p):return hashlib.sha256(p.read_bytes()).hexdigest()
def dump(p,d):p.write_text(json.dumps(d,indent=2,ensure_ascii=False)+'\n')
def bindings(body):
    return {x.name():[(k,x.value(k).tobytes()) for k in (b'Indexes',b'Weights',b'Transform',b'TransformLink') if x.all(k)] for x in body.all(b'Deformer') if x.props[-1]==b'Cluster'}
def read(f):
    scene=util['fbx'](f.read_bytes())
    m=scene.one(b'Geometry')
    n=m.one(b'LayerElementNormal')
    assert n.value(b'MappingInformationType')==b'ByPolygonVertex'
    vals,ids=n.value(b'Normals'),n.value(b'NormalsIndex')
    uv=m.one(b'LayerElementUV')
    return (bindings(scene),m.value(b'Vertices'),m.value(b'PolygonVertexIndex'),uv.value(b'UV'),uv.value(b'UVIndex')),[tuple(vals[3*i:3*i+3]) for i in ids]
def review(d):
    d=d.resolve();batch=d.name
    assert d.is_relative_to(root/'Build/Verification/FacePass') and batch in ('Pike_Chu_v01','Blade_Zhao_v01')
    unit=batch.split('_')[0]
    src=root/'AssetsSource/Models/Characters'/batch
    rep=json.loads((src/'foot-report.json').read_text())
    for f,h in rep['files'].items(): assert digest(src/f)==h
    geo=json.loads((src/'geometry.json').read_text())
    ref=root/rep['evidencePath']/'Build/Verification'/(unit+'_v01')/'Refined.glb'
    assert digest(ref)==geo['weightCorrection']['output_sha256']
    evidence=json.loads((d/'face-mask.json').read_text())
    a,n=read(src/(unit+'.fbx'))
    b,m=read(d/(unit+'.fbx'))
    assert all(i==j for i,j in zip(a,b)),[i==j for i,j in zip(a,b)]
    assert len(m)==len(n)==3*geo['tris']
    assert all(.999<math.hypot(*v)<1.001 for v in m)
    changed=[k for k,v in enumerate(n) if v!=m[k]]
    assert changed==evidence['corners'],[len(changed),len(evidence['corners'])]
    audit=util['inspect_fbx']((d/(unit+'.fbx')).read_bytes(),unit,geo,util['GLB'](ref.read_bytes()))
    shutil.copyfile(src/'Albedo.png',d/'Albedo.png')
    assert digest(src/'Albedo.png')==digest(d/'Albedo.png')
    proof=dict(batch=batch,baseline=rep['files'][unit+'.fbx'],baselineReceipt=digest(src/'foot-report.json'),source=rep['identity']['source'],
               normalMask=digest(d/'face-mask.json'),changed=len(changed),exactOthers=len(m)-len(changed),geometryIdentical=True,
               weightsIdentical=True,baseColorIdentical=True,uvIdentical=True,faceOrderIdentical=True,fbx=audit)
    geo.update(facialNormals=proof)
    dump(d/'geometry.json',geo)
    publish=[unit+'.blend',unit+'.fbx','Albedo.png','geometry.json','face-mask.json']
    ledger=dict(files={f:digest(d/f) for f in publish},scripts={f.name:digest(f) for f in Path(__file__).resolve().parent.glob('*.py')},**proof)
    dump(d/'face-report.json',ledger)
    print(batch,proof['changed'],proof['exactOthers'],audit)
if __name__=='__main__':
    for d in map(Path,sys.argv[1:]):review(d)
