"""Version a local evidence bundle and detect stale decisions. No automatic approval."""
import argparse
import datetime as dt
import hashlib
import json
import sys
from pathlib import Path

def digest(path):
    h = hashlib.sha256()
    with path.open('rb') as src:
        for block in iter(lambda: src.read(1048576), b''):
            h.update(block)
    return h.hexdigest()

def relative(path, root):
    path = path.resolve(strict=True)
    if not path.is_relative_to(root) or not path.is_file():
        raise ValueError(f'Expected a file in the evidence root: {path}')
    return path.relative_to(root).as_posix()

def snapshot(files, root):
    return {name:digest(root/name) for name in sorted({relative(p,root) for p in files})}

def run():
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument('--root', type=Path, default=Path.cwd(), help='Base folder for the files being reviewed')
    cmds = ap.add_subparsers(dest='action',required=True)
    new=cmds.add_parser('create',help='Record input hashes, pending technical and human reviews')
    new.add_argument('record',type=Path)
    for name in ('item','stage','reason'):
        new.add_argument('--'+name,required=True)
    new.add_argument('--evidence',nargs='+',type=Path,required=True)
    check=cmds.add_parser('check',help='Exit 2 if evidence changed. Fresh hashes never imply approval.')
    check.add_argument('record',type=Path)
    a=ap.parse_args()
    root=a.root.resolve()
    if a.action=='create':
        if not all(s.strip() for s in (a.item,a.stage,a.reason)):
            ap.error('Missing identity, stage or reason')
        data=dict(item=a.item,stage=a.stage,reason=a.reason,
            captured=dt.datetime.now(dt.timezone.utc).isoformat(),
            sha256=snapshot(a.evidence,root),tools={},parameters={},source_rights=[],
            tasks=[],cost={'estimate':None,'authorized_limit':None,'actual':None},
            technical={'status':'pending','results':[],'failed_attempts':[]},
            decision={'status':'pending','alternatives':[],'recommendation':'',
                      'owner':'','scope':'','basis':'','date':''},next_step='')
        with a.record.open('x',encoding='utf-8') as out:
            json.dump(data,out,ensure_ascii=False,indent=2)
            out.write('\n')
        print('Recorded',len(data['sha256']),'files. Review pending.')
        return 0
    d=json.loads(a.record.read_text(encoding='utf-8'))
    if not d['sha256'] or not d['reason'].strip(): raise ValueError('Missing review inputs')
    bad=[]
    for name, expected in d['sha256'].items():
        f=root/name
        if not f.is_file() or relative(f,root)!=name or digest(f)!=expected:
            bad.append(name)
    if bad:
        print('STALE. Reopen dependent decisions:',*bad,sep='\n')
        return 2
    print('Hashes match only. Technical:', d['technical']['status'], 'Decision:',d['decision']['status'])
    return 0

if __name__=='__main__':
    try:
        sys.exit(run())
    except (KeyError,ValueError,TypeError,OSError) as exc:
        sys.exit(f'Review error: {exc}')
