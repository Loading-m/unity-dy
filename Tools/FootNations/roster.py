"""Offline ledger of the nine inspected bodies. Do not modify a source, mesh or render."""
from pathlib import Path
import hashlib,runpy,json,math
if not __debug__:raise SystemExit('Run with assertions enabled')
HERE=Path(__file__).resolve().parent
ROOT=HERE.parents[1]
BODIES=ROOT/'AssetsSource/Models/Characters'
OUT=ROOT/'Build/Verification/FootNations'
# Eye centres measured from 840 x 840 Workbench views in index order, left to right of frame.
CASES=[
 ('齐刀盾','Blade_Qi_v01','V2',(419,417),'左臂样本 11509 是袖子，双手抬起后甲裙不再上撕。'),
 ('齐长枪','Pike_Qi_v01','',(400,400),'腰上 5 个点残留不超过 0.9% 手部影响，抬臂检查未见下摆牵连。'),
 ('楚弓手','Bow_Chu_v01','',(403,404),'背带在大步压力动作中有轻微翘边，实机复核拉弓。'),
 ('楚长枪','Pike_Chu_v01','',(414,414),'左臂样本 16189 是袖子。暗侧眼线为估计，另有面部受光复验件。'),
 ('燕刀盾','Blade_Yan_v01','V2',(400,400),'左手腕至握点较右手短约 30 毫米，实机复核盾柄。'),
 ('燕弓手','Bow_Yan_v01','V3d',(410,409),'原绑定 7839 号点归左腿。修正一处相对面法线抵消，6 个角按所属面处理。'),
 ('赵刀盾','Blade_Zhao_v01','V3',(401,402),'原绑定 912 和 914 归右腿，原共线面 862 保留三点和有效角法线。另有面部受光复验件。'),
 ('赵长枪','Pike_Zhao_v01','V2',(333,334),'盔冠与双手正常，实机复查提枪。'),
 ('赵弓手','Bow_Zhao_v01','V2',(395,396),'11413、11415 为袖子。极端抬腿有前襟交叠，实机复核弓步。')]
def sha(f):return hashlib.sha256(f.read_bytes()).hexdigest()
def js(f):return json.loads(f.read_text())
def check_normals(raw):
    m=raw.one(b'Geometry');l=m.one(b'LayerElementNormal')
    assert l.value(b'MappingInformationType')==b'ByPolygonVertex'
    direct=l.value(b'Normals')
    if l.all(b'NormalsIndex'):idx=l.value(b'NormalsIndex')
    else:idx=range(len(direct)//3)
    assert len(idx)==len(m.value(b'PolygonVertexIndex')) and min(idx)>=0 and max(idx)<len(direct)//3
    assert all(.999<math.hypot(*direct[3*i:3*i+3])<1.001 for i in idx)
    return len(idx)
def check(zh,b,version,eyes,note):
    impl=HERE/version
    review=runpy.run_path(str(impl/'review.py'));lib=review['P']['AR']
    d=BODIES/b;role=b.split('_')[0]
    r,c,a=review['load'](d/'foot-report.json')
    source=d/(role+'_Source.glb')
    assert not r['fixture'] and not c['failures'] and sha(source)==js(d/'studio.json')['source_sha256']==r['identity']['source']
    assert r['target_tris']==0 and r['fbx']['hand_sockets']==2 and r['fbx']['originalAlbedoPixels'] and r['fbx']['sourceUVCorners']
    g=js(d/'geometry.json')
    assert g['tris']==r['fbx']['sourceTriangles'] and g['image']==[4096,4096] and g['bones']==71
    raw=lib['GLB']((d/(role+'_Skin.glb') if 'neutralAudit' in r['identity'] else source).read_bytes())
    assert len(raw.rig())==65
    assert sha(a/'Refined.glb')==g['weightCorrection']['output_sha256']
    check_normals(lib['fbx']((d/(role+'.fbx')).read_bytes()))
    assert review['P']['verify_export'](raw,a/'Refined.glb',g,d,role)==r['fbx']
    head=js(a.parents[1]/'head-armor-review.json')
    assert head['source']==sha(source) and head['refined']==sha(a/'Refined.glb') and head['crestMinHeadWeight']>.99999
    assert not c['bendProbe']['armMotionLowerBodyMax'] and not c['bendProbe']['maxSeamMotion']
    grip=js(a.parents[1]/'finger-check.json')
    assert not grip or (b=='Pike_Qi_v01' and len(grip)==5 and max(q[2] for q in grip)<=.0091)
    cal=review['eye'](c,a,eyes)
    art=dict(label=zh,batch=b,version=version or 'V1',source=sha(source),reviewed=sha(d/'foot-report.json'),fbx=sha(d/(role+'.fbx')),
            albedo=sha(d/'Albedo.png'),sourceTris=g['tris'],uvCorners=r['fbx']['uv_corners_compared'],rigCount=len(raw.rig()),attachments=g['bones']-len(raw.rig()),
            rawVertices=g['verts'],shoulders=c['projection']['groundToShoulders'],eye=cal,soleDifference=c['soleDifference'],
            grips={k:v['hand']['grip'] for k,v in c['sides'].items()},crestSamples=head['crestSamples'],poseProbe=c['bendProbe'],
            weightChanges=sum(v['changed'] for v in g['weightCorrection']['armLeakRepaired']),neutral=g.get('neutralRepair',{}).get('changed_vertices',[]),
            notes=note,views=str((a/'Views').relative_to(ROOT)),reportedManualFlags=r['needsReview'])
    test=ROOT/'Build/Verification/FacePass/Test1'/b
    if test.is_dir():
        f=js(test/'face-report.json')
        assert all(sha(test/k)==v for k,v in f['files'].items()) and all(sha(HERE/'FacePass'/k)==v for k,v in f['scripts'].items())
        if 'faceApproval' in r:
            proof=r['faceApproval']
            arch=ROOT/proof['prePassBaseline']
            assert arch==ROOT/'Build/Verification/BeforeFace/AssetsSource/Models/Characters'/b
            assert f['baseline']==sha(arch/(role+'.fbx')) and f['baselineReceipt']==sha(arch/'foot-report.json')
            assert proof['receipt']==sha(test/'face-report.json')==sha(d/'face-report.json')
            assert proof['adoptedBy']==sha(HERE/'adopt_face.py')
            assert proof['acceptedFbx']==f['files'][role+'.fbx']==art['fbx']
            assert sha(d/(role+'.blend'))==f['files'][role+'.blend']
            assert proof['mask']==sha(test/'face-mask.json')==sha(d/'face-mask.json')
            art['acceptedFace']=True
        else:
            assert f['baseline']==art['fbx'] and f['baselineReceipt']==art['reviewed']
        assert check_normals(lib['fbx']((test/(role+'.fbx')).read_bytes()))==art['uvCorners']
        assert not js(test/'Review/calibration.json')['failures']
        art['faceTrial']=dict(path=str(test.relative_to(ROOT)),receipt=sha(test/'face-report.json'),fbx=f['files'][role+'.fbx'],changed=f['changed'],unchanged=f['exactOthers'])
    return art
def main():
    records=[check(*row) for row in CASES]
    for key in ('source','fbx','albedo'):assert len(set(item[key] for item in records))==9
    stats=dict(count=len(records),triangles=sum(item['sourceTris'] for item in records),corners=sum(item['uvCorners'] for item in records),
               weights=sum(item['weightChanges'] for item in records),crestSamples=sum(item['crestSamples'] for item in records))
    lines=['# 九款步兵原件与 Blender 精修复查','','范围为九个独立批次。游戏里各国已有的一款原兵未参与此表。此处仅报告离线结果，武器独立挂接及实机画面由 Unity 复核。','','|角色|批次|流程|原件与成品三角面|肩高 m|估计目线 m|甲裙调权点|头顶抽查点|','|---|---|---|---:|---:|---:|---:|---:|']
    for r in records:
        lines.append(f"|{r['label']}|{r['batch']}|{r['version']}|{r['sourceTris']}|{r['shoulders']:.3f}|{r['eye']['groundToEyeLine']:.3f}|{r['weightChanges']}|{r['crestSamples']}|")
    lines += ['',f"共 {stats['triangles']:,} 个三角面，{stats['corners']:,} 个 UV 角逐项比对。九张 4096×4096 底图按原始像素校验。每件均为 65 根 Mixamo 骨和 6 个附加节点，双手挂点齐全。角点法线均为有限单位向量。", '', f"按腿链均长 0.812 米作静态标定。目线取脸部 840 像素原图人工读数。{stats['weights']:,} 个甲裙点的蒙皮权重按实测调整，另有 3 个无归属顶点纠正。抬臂测试中，全部九件的下身采样带位移与迈步缝线错位在记录精度下均为零。此结果仅涉及指定姿势和采样区。", '', '## 逐件复核', '']
    lines.extend('- '+r['label']+'  '+r['notes'] for r in records)
    lines+=['','## 面部复验','','两款复验 FBX 在 Build/Verification/FacePass/Test1/<批次>/。只换受光法线，几何、面序、UV、蒙皮与底色逐值相同。','']
    lines.extend('- '+r['label']+f"  改动 {r['faceTrial']['changed']} 个面部角点法线，另外 {r['faceTrial']['unchanged']} 个逐值不变。" for r in records if 'faceTrial' in r)
    lines+=['','各批次指纹、握点、头顶、脚底、取景与复核件目录见同级 InfantryLedger.json。从隔离目录运行 Tools/FootNations/batch.sh roster 复核。']
    (OUT/'InfantryLedger.json').write_text(json.dumps(dict(stats=stats,checks=records),ensure_ascii=False,indent=2)+'\n')
    (OUT/'九款原件离线验收.md').write_text('\n'.join(lines)+'\n')
    print(stats)
if __name__=='__main__':main()

