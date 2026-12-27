"""Accept only a previously verified copy, preserving its pre-pass input and original evidence.
Both base and Test1 are immutable in the archive. No source or rig edits are allowed here."""
from pathlib import Path
import sys,shutil,json,runpy,os,hashlib,datetime,fcntl
if not __debug__:raise SystemExit("Enable assertions")
HERE=Path(__file__).resolve().parent
ROOT=HERE.parents[1]
sys.path.insert(0,str(HERE))
from roster import check,sha,js,CASES
v=ROOT/'Build/Verification'
hold=v/'BeforeFace'
assets=Path('AssetsSource/Models/Characters')
approved={
'Pike_Chu_v01':'724d38e11d91e31f14f672444db6d704b21f7c3a7c1b8893b2928789565deb24',
'Blade_Zhao_v01':'25ae71a74917def48a5a0a058edbe5a3726fbeab192c85f4a3836c25d88ee277'}
def put(f,x):f.write_text(json.dumps(x,indent=2,ensure_ascii=False,allow_nan=False)+'\n')
def safe_copy(src,dst):
    dst.parent.mkdir(parents=True,exist_ok=True)
    if dst.exists():assert sha(src)==sha(dst)
    else:shutil.copyfile(src,dst)
def adopt(batch):
    assert batch in approved
    role=batch.split('_')[0]
    key=role+'.fbx'
    d=ROOT/assets/batch
    previous=hold/assets/batch
    trial=v/'FacePass/Test1'/batch
    cases,=[row for row in CASES if row[1]==batch]
    record=check(*cases)
    original=js(d/'foot-report.json')
    if original.get('faceApproval'):
        assert sha(d/key)==approved[batch]
        print(batch,'existing accepted',sha(d/key))
        return
    report=js(trial/'face-report.json')
    assert sha(trial/key)==approved[batch] and sha(d/'foot-report.json')==report['baselineReceipt']
    work=ROOT/original['evidencePath']
    sub=Path('Build/Verification')/(role+'_v01')
    assert not previous.exists()
    # Make a self-contained, read-only input directory for the identical Blender workfile.
    for name in list(original['files'])+['foot-report.json']:
        safe_copy(d/name,previous/name)
    refined=Path(original['evidencePath'])/sub/'Refined.glb'
    safe_copy(ROOT/refined,hold/refined)
    vf=Path('Tools/Charpipe/verify-roster.py')
    safe_copy(ROOT/vf,hold/vf)
    new=work.with_name(work.name+'-FaceTest1')
    assert not new.exists()
    audit=new/sub
    shutil.copytree(work/sub,audit,ignore=lambda path,names:('Views','calibration.json') if Path(path)==work/sub else ())
    for name in ('head-armor-review.json','finger-check.json'):
        safe_copy(work/'Build'/name,new/'Build'/name)
    shutil.copytree(trial/'Review/Views',audit/'Views')
    for name in ('face-mask.json','face-report.json'):
        safe_copy(trial/name,audit/name)
    safe_copy(trial/'Review/calibration.json',audit/'calibration.json')
    fresh=js(trial/'Review/calibration.json')
    old=js(work/sub/'calibration.json')
    assert all(fresh[k]==old[k] for k in old if k not in ('faceView','review'))
    assert not fresh['failures']
    proof=dict(group='Test1',prePassReceipt=sha(previous/'foot-report.json'),prePassVerification=original['evidencePath'],
        prePassBaseline=str(previous.relative_to(ROOT)),acceptedFbx=sha(trial/key),sourceFbx=sha(previous/key),
        changedCorners=report['changed'],exactOtherCorners=report['exactOthers'],scriptHashes=report['scripts'],
        receipt=sha(trial/'face-report.json'),mask=sha(trial/'face-mask.json'),
        adoptedBy=sha(Path(__file__)),adoptedUtc=datetime.datetime.now(datetime.timezone.utc).isoformat())
    put(audit/'approved-face.json',proof)
    next_dir=new/'Published'
    next_dir.mkdir()
    for file in (key,role+'.blend','face-report.json','face-mask.json'):
        safe_copy(trial/file,next_dir/file)
    # The adoption ledger must use the final face preview, not its predecessor.
    metadata=js(trial/'geometry.json')
    metadata.update(calibration=fresh,faceApproval=proof)
    put(next_dir/'geometry.json',metadata)
    receipt=dict(original)
    receipt['files']=dict(original['files'])
    receipt['faceApproval']=proof
    receipt['stage']='offline_checked_face_pass_accepted'
    receipt['evidencePath']=str(new.relative_to(ROOT))
    receipt['checks']={str(f.relative_to(new)):sha(f) for f in sorted(audit.rglob('*')) if f.is_file()}
    for f in sorted(next_dir.iterdir()):receipt['files'][f.name]=sha(f)
    put(next_dir/'foot-report.json',receipt)
    assert all(sha(d/file)==h for file,h in original['files'].items())
    changed=[key,role+'.blend','geometry.json','face-report.json','face-mask.json','foot-report.json']
    assert not any((d/f).exists() for f in ('face-report.json','face-mask.json'))
    published=[]
    try:
        for name in changed:
            tmp=new/('pending-'+name)
            shutil.copyfile(next_dir/name,tmp)
            os.replace(tmp,d/name)
            published.append(name)
        check(*cases)
    except BaseException:
        for name in reversed(published):
            if (previous/name).exists():
                tmp=new/('undo-'+name)
                shutil.copyfile(previous/name,tmp)
                os.replace(tmp,d/name)
            else:
                assert sha(d/name)==sha(next_dir/name)
                (d/name).unlink()
        raise
    print(batch,'adopted exact Test1 FBX',sha(d/key))
if __name__=='__main__':
    assert len(sys.argv)==2
    with (v/'FootNations/local.lock').open('a') as lock:
        fcntl.flock(lock,fcntl.LOCK_EX)
        adopt(sys.argv[1])

