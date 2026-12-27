#!/usr/bin/env python3
"""Read verified local evidence. Report eye height from explicitly selected iris rows, or compare only the old fixtures."""
import argparse
import json
import math
from pathlib import Path
import runpy
from types import SimpleNamespace
from PIL import Image

P = runpy.run_path(str(Path(__file__).with_name("prepare.py")))
ROOT = P["ROOT"]
ROLES, BATCHES, BASE = (P[k] for k in ("ROLES", "BATCHES", "BASE"))
check, plain = P["require"], P["plain_file"]

def load(receipt):
    # Never open another project's archives or import any receipt-supplied code.
    path = Path(receipt).expanduser().resolve()
    check(path.name == "foot-report.json", "Select the export receipt")
    stub = json.loads(plain(path).read_text())
    trial, batch = stub["fixture"], stub["batch"]
    role = batch.split('_')[0]
    if trial:
        check(role in ROLES and batch == role + "_v01", "Unrecognized trial")
        check(path.is_relative_to(ROOT/"Trial/Runs"/batch), "Trial receipt outside Trial/Runs")
    else:
        check(batch in BATCHES and path.parent == ROOT/P["ASSETS"]/batch,"Unrecognized production path")
    original = SimpleNamespace(name=role if trial else batch,action="trial" if trial else "verify",sha256=None)
    _, _, src, _, identity = P["input_for"](original)
    record = P["completed"](path.parent,batch,identity,P["depend"]())
    evidence = ROOT/record["evidencePath"]
    check(evidence.name.startswith(identity['source'][:12] + "-"), "Source and evidence mismatch")
    expected = (ROOT/"Trial/Runs" if trial else P["LEDGER"])/batch
    check(evidence.parent == expected, "Wrong evidence folder")
    check((not trial) or (path.parent == evidence/P['ASSETS']/batch), "Wrong trial export")
    audit = evidence/"Build/Verification"/(role+"_v01")
    cal = json.loads(plain(audit/"calibration.json").read_text())
    check(not cal["failures"],"Structural checks did not pass")
    return record, cal, audit

def eye(cal, audit, rows):
    info = cal["faceView"]
    image = plain(audit/"Views/Face.png")
    check(info["image"] == 'Views/Face.png' and P['fingerprint'](image) == info['sha256'], "Wrong portrait")
    size = info["pixels"]
    with Image.open(image) as picture:
        check(picture.size == (size,size), "Select pixel rows on the original portrait")
    check(len(rows)==2 and all(math.isfinite(r) and 0 <= r < size for r in rows),"Invalid pupil row")
    height = info["row0TopAboveSole"] - (.5+sum(rows)/2)*info["verticalMetres"]/size
    check(cal['projection']['groundToChinJoint'] < height < cal['projection']['heightWithCrest'],"Pupils outside head")
    return dict(face_sha256=info['sha256'],imageRowsFromTop=rows,groundToEyeLine=round(height,5),
                method="manual iris-centre rows, image left then right, original pixels, metres above the sole",
                millimetresPerPixel=round(1000*info["verticalMetres"]/size,5))

def old_hem(cal,audit):
    """Match VictoryCrowdPose.RepairBladeHem selection, not the skinning algorithm or Unity import."""
    gl=P['AR']['GLB'](plain(audit/"Before/Refined.glb").read_bytes())
    check(gl.count==12822, "This control is only for the old sword unit")
    names=[gl.doc['nodes'][i]['name'].split(':')[-1] for i in gl.doc['skins'][0]['joints']]
    indices=gl.values(gl.primitive['attributes']['JOINTS_0'],'VEC4')
    weights=gl.values(gl.primitive['attributes']['WEIGHTS_0'],'VEC4')
    frame=cal['projection']
    picked=0
    for i in range(gl.count):
        p=(gl.positions[3*i],-gl.positions[3*i+2],gl.positions[3*i+1])
        def coord(axis):
            return sum((a-b)*c for a,b,c in zip(p,frame['rawHips'],frame['rawBlenderAxes'][axis]))*frame['factor']
        if abs(coord('right'))>.245 or not -.34 <= coord('up') <= .045: continue
        # Threshold from the old Blade.fbx.meta. Filter the source slots before summing.
        entries=[(weights[k],names[indices[k]]) for k in range(4*i,4*i+4) if weights[k] >= .001]
        hand=sum(w for w,b in entries if 'Hand' in b)
        lower=sum(w for w,b in entries if b in ('Hips','Spine','LeftUpLeg','RightUpLeg'))
        if hand>0 and abs((hand+lower)/sum(w for w,b in entries)-1)<=.0001: picked+=1
    check(picked==763,"Legacy weight mask was not reproduced")
    return picked

def reject_legacy():
    checks=0
    def reject(call,reason):
        try: call()
        except ValueError as exc:
            check(reason in str(exc),'Unexpected error instead of '+reason)
            return 1
        raise AssertionError("Accepted invalid case: "+reason)
    for actor, fields in BASE.items():
        for key,value in fields.items():
            identity={field:'test-different-'+field for field in fields}
            identity[key]=value
            checks+=reject(lambda:P['check_fresh']('Blade_Qi_v01',identity),f'previous {actor} ({key})')
    for action,name in (('refine','Blade_v01'),('refine','Pike_Unknown_v01'),('verify','../Bow_v01'),('trial','Blade_Qi_v01')):
        checks+=reject(lambda:P['input_for'](SimpleNamespace(action=action,name=name,sha256=None)), 
            'Use Blade, Pike or Bow' if action=='trial' else 'approved nine batches')
    return checks

def main():
    cli=argparse.ArgumentParser(description=__doc__)
    mode=cli.add_subparsers(dest='mode',required=True)
    select=mode.add_parser("eyes")
    select.add_argument("receipt")
    select.add_argument("rows",type=float,nargs=2,metavar="ROW")
    test=mode.add_parser("trial-check")
    test.add_argument("receipts",nargs=3)
    args=cli.parse_args()
    if args.mode=='eyes':
        record,cal,audit=load(args.receipt)
        out=dict(batch=record['batch'],fixture=record['fixture'],eye=eye(cal,audit,args.rows))
    else:
        out={"rejectedCases":reject_legacy(),"fixtures":{}}
        for path in args.receipts:
            record,cal,audit=load(path)
            batch=record['batch']
            check(record['fixture'] and record['stage']=='fixture_only' and batch not in out['fixtures'],'Supply three distinct trials')
            info=out['fixtures'][batch]=dict(path=str(audit.relative_to(ROOT)),fbx=record['fbx'],notes=record['needsReview'],
                        shoulder=cal['projection']['groundToShoulders'],soleDiff=cal['soleDifference'],bend=cal['bendProbe'])
            if batch=='Blade_v01':info['legacyUnityMask']=old_hem(cal,audit)
    print(json.dumps(out,indent=2,ensure_ascii=False,allow_nan=False))
if __name__=="__main__": main()
