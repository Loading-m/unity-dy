"""Discover the live Studio tool schemas through the user's authorized Codex CLI.
Read-only: no generation, file transfer, billing calls, credential export or agent turn.
"""
import argparse
import json
import signal
import subprocess
from pathlib import Path

def catalog():
    proc = subprocess.Popen(['codex','app-server'], stdin=subprocess.PIPE, stdout=subprocess.PIPE,
                            stderr=subprocess.DEVNULL, text=True)
    def call(method, params, n=None):
        msg = dict(method=method,params=params)
        if n is not None:
            msg['id'] = n
        print(json.dumps(msg),file=proc.stdin,flush=True)
        if n is None:
            return
        for line in proc.stdout:
            data = json.loads(line)
            if data.get('id') != n or 'method' in data:
                continue
            if 'error' in data:
                raise RuntimeError('Codex failed MCP discovery. Verify the CLI version and tripo authorization.')
            return data['result']
        raise RuntimeError("Codex app-server exited during discovery")
    def timeout(*_):
        raise TimeoutError("Tripo discovery timed out")
    signal.signal(signal.SIGALRM, timeout)
    signal.alarm(45)
    try:
        call('initialize',dict(clientInfo=dict(name='fenghuo-preflight',version='1.0'),
                               capabilities=dict(experimentalApi=True)),1)
        call('initialized',{})
        data = call('mcpServerStatus/list',{'serverName':'tripo','detail':'toolsAndAuthOnly'},2)
        return next((v for v in data['data'] if v['name']=='tripo'),{})
    finally:
        signal.alarm(0)
        proc.stdin.close()
        try: proc.wait(timeout=3)
        except subprocess.TimeoutExpired:
            proc.terminate()
            proc.wait(timeout=5)

if __name__=='__main__':
    ap=argparse.ArgumentParser(description=__doc__)
    ap.add_argument('--schema-dir',type=Path,help='Write only public tool schemas into this folder')
    args=ap.parse_args()
    status=catalog()
    tools=status.get('tools',{})
    print('Tripo auth',status.get('authStatus','unavailable'),'tools',len(tools))
    if str(status.get("authStatus","")).lower()!="oauth":
        raise SystemExit('Tripo OAuth is unverified. Run codex mcp login tripo and retry.')
    print(' '.join(sorted(tools)))
    if args.schema_dir:
        args.schema_dir.mkdir(exist_ok=True,parents=True)
        for name,tool in tools.items():
            if name.isidentifier() and name.startswith('tripo_'):
                (args.schema_dir/(name+'.json')).write_text(json.dumps(tool,ensure_ascii=False,indent=2)+'\n')
    need={'tripo_create_image_upload_grant','tripo_get_model_task_by_idempotency_key','tripo_multiview_to_model','tripo_rig_model','tripo_get_model_task','tripo_export_model','tripo_get_model_export'}
    if need-set(tools):
        raise SystemExit('Missing '+str(sorted(need-set(tools)))+'. Check codex mcp list and codex mcp login tripo.')
    def check(name, values):
        schema=tools['tripo_'+name]['inputSchema']
        if set(schema.get('required',[]))-values.keys():
            raise SystemExit('Unknown required fields: '+name)
        for key,value in values.items():
            spec=schema.get('properties',{}).get(key)
            if spec and type(value) in (int,float) and not spec.get('minimum',value)<=value<=spec.get('maximum',value):
                raise SystemExit('Outside supported range: '+name+'.'+key)
            if not spec or ('enum' in spec and value not in spec['enum']):
                raise SystemExit('Check live schema: '+name+'.'+key)
    check('multiview_to_model',dict(front=None,left=None,back=None,right=None,quad=False,texture=True,
         family='smart_mesh',texture_quality='detailed',model_version='Nexus-v2.0-20260801',face_limit=20000,
         idempotency_key=None))
    check('rig_model',dict(spec='mixamo',topology='biped',source_model_id=None,idempotency_key=None))
    check('export_model',dict(format='glb',source_model_id=None,idempotency_key=None))
    print('Expected Studio tool fields found. Check current version, quota and cost before submission.')
