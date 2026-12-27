"""Offline-only staged FBX builder for nine first-edition uniforms. No uploads, generation or model synthesis."""
import argparse, datetime, hashlib, io, json, os, pathlib, re, runpy, shutil, struct, subprocess, sys, tempfile
from PIL import Image, ImageChops, ImageStat
Path = pathlib.Path
HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[2]
PIPE = ROOT/'Tools/Charpipe'
ASSETS = Path('AssetsSource/Models/Characters')
ROLES = ('Blade', 'Pike', 'Bow')
BATCHES = ('Blade_Qi_v01', 'Pike_Qi_v01', 'Bow_Chu_v01', 'Pike_Chu_v01',
           'Blade_Yan_v01', 'Bow_Yan_v01', 'Blade_Zhao_v01', 'Pike_Zhao_v01', 'Bow_Zhao_v01')
LEDGER = ROOT/'Build/Verification/FootNations'
OFFLINE = HERE/'blender-local.sh'
BASE = json.loads((HERE/'legacy.json').read_text())
AR = runpy.run_path(str(PIPE/'verify-roster.py'))
sha = AR['digest']
def fingerprint(path): return sha(path.read_bytes())
def require(check,msg):
    if not check: raise ValueError(msg)
def write(path, data):
    path.write_text(json.dumps(data, ensure_ascii=False, indent=2, allow_nan=False)+'\n')
def plain_file(f):
    require(f.is_file() and f.absolute()==f.resolve() and f.is_relative_to(ROOT), 'Missing file or external path: '+f.name)
    return f
def identify(raw):
    # Reject external resources before asking Blender to resolve the material.
    doc = json.loads(raw[20:20+struct.unpack_from('<I',raw,12)[0]])
    require(not any('uri' in r for cat in ('buffers','images') for r in doc.get(cat,[])), 'GLB must be self-contained')
    require(not doc.get('animations'), 'No actions in body source')
    obj = AR['GLB'](raw)
    mesh, = [n['name'] for n in doc['nodes'] if 'mesh' in n]
    require('tripo_node' in mesh.lower() and len(obj.rig())==65, 'Expected one Tripo Mixamo rig with full fingers')
    require(0 < len(obj.indices)//3 <=22000, 'Out of range: do not simplify. Recheck the source.')
    require('NORMAL' in obj.attributes and 'TEXCOORD_0' in obj.attributes, 'Missing normals or primary UV')
    w,h = Image.open(io.BytesIO(obj.color)).size
    require(w==h and w>=2048, 'Albedo below 2K or non-square')
    require('metallicRoughnessTexture' not in obj.material.get('pbrMetallicRoughness', {}), 'Extra metallic map requires separate channel verification')
    return obj,dict(source=sha(raw),positions=sha(obj.positions.tobytes()),color=sha(obj.color),mesh=mesh)
def check_fresh(batch,keys):
    """A renamed legacy actor, albedo or body cannot qualify as an independent Tripo model."""
    def reject(old,which):
        for key,value in keys.items():
            require(old.get(key)!=value, f'Identity repeats {which} ({key}). Do not use as a new uniform.')
    for name,old in BASE.items(): reject(old,'previous '+name)
    for other in BATCHES:
        if other==batch: continue
        ref=ROOT/ASSETS/other/'foot-report.json'
        if ref.is_file(): reject(json.loads(plain_file(ref).read_text())['identity'],other)
def depend():
    return {f.name:fingerprint(f) for f in (HERE/'prepare.py',HERE/'measure.py',HERE/'corner_repair.py',HERE/'skirt_guard.py',HERE/'legacy.json',OFFLINE,HERE/'foot.sh',
        PIPE/'normalize-neutral.py',PIPE/'charpipe',PIPE/'marshal-fbx.py',PIPE/'marshal-front.py',PIPE/'refine-marshal.sh',PIPE/'verify-roster.py')}
def verify_export(raw,refined,geo,dest,unit):
    # Reuse the project's binary FBX verification, including binds, skin, winding, joints and every UV corner.
    ref=AR['GLB'](refined.read_bytes())
    require(len(raw.indices)==len(ref.indices)==3*geo['tris'] and geo['verts']==ref.count, 'Triangle/mesh count changed')
    require(ref.color==raw.color and raw.rig()<=ref.rig(), 'Source texture or rig loss')
    require(all(raw.uv[2*i:2*i+2]==ref.uv[2*k:2*k+2] for i,k in zip(raw.indices,ref.indices)), 'Corner UV changed')
    require(geo['image']==list(Image.open(io.BytesIO(raw.color)).size), 'Albedo dimensions changed')
    with Image.open(io.BytesIO(raw.color)) as gl, Image.open(dest/'Albedo.png') as png:
        require(png.format=='PNG' and AR['equal_pixels'](gl.convert('RGB'),png.convert('RGB')), 'Source color pixels changed')
    if 'normalTexture' in raw.material:
        # Never silently drop an unexpected material. A normal-bearing import needs a dedicated FBX readout.
        raise ValueError('Additional tangent texture: check orientation and FBX references before packaging')
    with (dest/(unit+'.fbx')).open('rb') as f: info=AR['inspect_fbx'](f.read(),unit,geo,ref)
    return dict(**info,sourceTriangles=len(raw.indices)//3,originalAlbedoPixels=True,sourceUVCorners=True)
def input_for(args):
    trial = args.action=='trial'
    if trial:
        require(args.name in ROLES, 'Use Blade, Pike or Bow for isolated trials')
        name=args.name+'_v01'
        src=ROOT/'Trial/Seed'/name/(args.name+'_Source.glb')
        expected=BASE[args.name]['source']
    else:
        name=args.name
        require(name in BATCHES,'Only approved nine batches are allowed')
        src=ROOT/ASSETS/name/(name.split('_')[0]+'_Source.glb')
        expected=args.sha256
        receipt=src.parent/'studio.json'
        if receipt.exists():
            signed=json.loads(plain_file(receipt).read_text())
            if 'source_sha256' in signed:
                if expected: require(expected.lower()==signed['source_sha256'].lower(),'Receipt fingerprint conflict')
                expected=signed['source_sha256']
        require(expected and re.fullmatch('[a-fA-F0-9]{64}',expected), 'Provide the source SHA256 from the Tripo handover or studio.json')
    source=plain_file(src)
    require(fingerprint(source)==expected.lower(), 'Source SHA256 mismatch')
    allowed={'Blade_Zhao_v01':[912,914],'Bow_Yan_v01':[7839]}
    require(not trial and name in allowed, 'Use V3 only for the two measured neutral exceptions')
    # Re-compute in memory and compare bytes. Never make or replace a Skin or an audit in this path.
    normalize=plain_file(PIPE/'normalize-neutral.py')
    require(json.loads(plain_file(src.parent/'studio.json').read_text())['source_sha256'].lower()==expected.lower(),
            'Missing or incorrect Studio source digest')
    subprocess.run([sys.executable,'-B',str(normalize),str(source),'--check'],check=True,timeout=30)
    skin=plain_file(src.with_name(name.split('_')[0]+'_Skin.glb'))
    evidence=plain_file(src.with_name('neutral-audit.json'))
    report=json.loads(evidence.read_text())
    original=AR['GLB'](source.read_bytes())
    raw,ident=identify(skin.read_bytes())
    require(report['source_sha256']==expected.lower() and report['skin_sha256']==ident['source']
            and report['normalizer_sha256']==fingerprint(normalize)
            and report['neutral_vertices']==len(allowed[name]) and report['changed_vertices']==allowed[name]
            and report['joints_before']==66 and report['joints_after']==65,
            'Invalid neutral receipt')
    require(raw.rig()|{'neutral_bone'}==original.rig() and original.positions==raw.positions
            and original.uv==raw.uv and original.indices==raw.indices and original.color==raw.color
            and sha(raw.color)==report['albedo_sha256'],'Unexpected mesh, rig or UV change')
    def bindings(g):
        return [g.values(g.attributes[k],'VEC4') for k in ('JOINTS_0','WEIGHTS_0')]
    orig,edited=bindings(original),bindings(raw)
    altered=[i for i in range(raw.count) if any(a[i*4:i*4+4]!=b[i*4:i*4+4] for a,b in zip(orig,edited))]
    require(altered==allowed[name], 'Rebinding occurred outside the approved points')
    ident.update(normalizedSkin=ident['source'],source=expected.lower(),neutralAudit=fingerprint(evidence))
    check_fresh(name,ident)
    return trial,name,source,raw,ident
def completed(where, name, identity, deps):
    receipt=where/'foot-report.json'
    if not receipt.exists(): return None
    signed=json.loads(plain_file(receipt).read_text())
    require(signed['identity']==identity and signed['batch']==name, 'Different batch already exported')
    require(signed['scripts']==deps,'Previous export used another script. Preserve it and audit revisions.')
    for f,h in signed['files'].items():
        require(fingerprint(plain_file(where/f))==h,'Changed output: '+f)
    for f,h in signed['checks'].items():
        require(fingerprint(plain_file(ROOT/signed['evidencePath']/f))==h,'Changed evidence: '+f)
    return signed
def execute(args):
    trial,name,src,raw,ident=input_for(args)
    unit=name.split('_')[0]
    deps=depend()
    if not trial:
        existing=completed(src.parent,name,ident,deps)
        if existing:
            print('Reused verified output:',name,existing['identity']['source']);return
        require(args.action!='verify','No delivery receipt for this batch')
        require(not any((src.parent/f).exists() for f in ('Albedo.png','geometry.json',unit+'.fbx',unit+'.blend','source-check.log','Normal.png','Metallic.png')), 'Existing output is not a signed delivery. Preserve before retry.')
    root=(ROOT/'Trial/Runs' if trial else LEDGER)/name
    root.mkdir(parents=True,exist_ok=True)
    work=Path(tempfile.mkdtemp(prefix=ident['source'][:12]+'-',dir=root))
    print('TRIAL: old fixture only' if trial else 'NEW SOURCE: Blender review pending',name,work,flush=True)
    write(work/'input.json',dict(batch=name,trial=trial,source=ident,scripts=deps))
    role=unit+'_v01'
    dest=work/ASSETS/role
    audit=work/'Build/Verification'/role
    dest.mkdir(parents=True)
    skin=src.with_name(unit+'_Skin.glb')
    neutral=src.with_name('neutral-audit.json')
    shutil.copyfile(skin,dest/src.name)
    shutil.copytree(PIPE,work/'Tools/Charpipe',ignore=shutil.ignore_patterns('__pycache__'))
    env=dict(os.environ,BLENDER=str(OFFLINE),UNIT=unit,TMPDIR=str(work/'tmp'),PYTHONDONTWRITEBYTECODE='1',
             BLENDER_USER_CONFIG=str(work/'tmp/config'), BLENDER_USER_SCRIPTS=str(work/'tmp/scripts'))
    for d in ('tmp','tmp/config','tmp/scripts'): (work/d).mkdir()
    if 'BLENDER_REAL' not in env and os.environ.get('BLENDER'):
        env['BLENDER_REAL']=os.environ['BLENDER']
    def run(command,log,timeout):
        with (work/log).open('wb') as stream:
            outcome=subprocess.run(command,env=env,cwd=work,stdout=stream,stderr=subprocess.STDOUT,timeout=timeout)
        require(not outcome.returncode,'Review '+str(work/log)+' and Build/Verification/'+role+'/refine.log')
    run(['Tools/Charpipe/refine-marshal.sh','--fbx'],'charpipe.log',230)
    scan=json.loads((audit/'raw.log').read_text())
    require(scan['pass'] and scan['sha256']==ident['normalizedSkin'],'Raw source failed Charpipe check')
    scan['file']=str(skin.relative_to(ROOT))
    scan.update(upstreamStudio=str(src.relative_to(ROOT)),upstream_sha256=ident['source'],neutral_audit_sha256=ident['neutralAudit'])
    write(dest/'source-check.log',scan)
    pre=json.loads((audit/'refine.json').read_text())
    require(pre['triangles']['before']==pre['triangles']['after']==scan['triangles'] and pre['weights']['unweighted_vertices']==0,
        'Source lost surface or weights')
    def normal_pass(phase):
        def read_corners():
            tree=AR['fbx']((dest/(unit+'.fbx')).read_bytes())
            mesh,=[n for n in tree.all(b'Geometry') if n.props[2]==b'Mesh']
            layer=mesh.one(b'LayerElementNormal')
            assert layer.value(b'MappingInformationType')==b'ByPolygonVertex'
            vals,keys=layer.value(b'Normals'),layer.value(b'NormalsIndex')
            return [tuple(vals[3*i:3*i+3]) for i in keys]
        initial=read_corners()
        run([OFFLINE,'-b','--factory-startup','--python-exit-code','1','-P',HERE/'corner_repair.py','--',dest,audit,unit,phase], 'normal-'+phase+'.log',120)
        final=read_corners()
        proof=json.loads((audit/('corner-audit-'+phase+'.json')).read_text())
        import math
        require(len(final)==len(initial) and all(.999<math.hypot(*n)<1.001 for n in final),'Invalid rendered normal')
        require([i for i,(a,b) in enumerate(zip(initial,final)) if a!=b]==proof['invalidRenderedCorners'],
                'A nonzero FBX corner changed')
        return proof
    corner=normal_pass('initial')
    geo=json.loads((dest/'geometry.json').read_text())
    binary=verify_export(raw,audit/'Refined.glb',geo,dest,unit)
    write(audit/'fbx-audit.json',binary)
    run([OFFLINE,'-b','--factory-startup','--python-exit-code','1','-P',HERE/'measure.py','--',dest,audit,unit], 'measurement.log',225)
    reference=audit/'Refined.glb'
    checkpoint=reference.read_bytes()
    corrected,repair=runpy.run_path(str(HERE/'skirt_guard.py'))['patch'](checkpoint,AR['GLB'](checkpoint),geo)
    if corrected!=checkpoint:
        # Keep the exact upstream .glb and A/B previews for every weight-only correction.
        previous=audit/'Before';previous.mkdir()
        for name0 in ('calibration.json','fbx-audit.json','Views','Refined.glb'):
            (audit/name0).rename(previous/name0)
        shutil.copyfile(dest/'geometry.json',previous/'geometry.json')
        shutil.copyfile(dest/(unit+'.fbx'),previous/(unit+'.fbx'))
        shutil.copyfile(dest/(unit+'.blend'),previous/(unit+'.blend'))
        ref0=json.loads((previous/'calibration.json').read_text())
        reference.write_bytes(corrected)
        run([OFFLINE,'-b','--factory-startup','--python-exit-code','1','-P',PIPE/'marshal-fbx.py','--',reference,dest], 'weight-export.log',120)
        corner=normal_pass('weight')
        newgeo=json.loads((dest/'geometry.json').read_text())
        require(newgeo==geo, 'Weight-only repair would change geometry, pose or material')
        binary=verify_export(raw,reference,geo,dest,unit)
        write(audit/'fbx-audit.json',binary)
        run([OFFLINE,'-b','--factory-startup','--python-exit-code','1','-P',HERE/'measure.py','--',dest,audit,unit], 'measurement-corrected.log',225)
        ref1=json.loads((audit/'calibration.json').read_text())
        repair.update(before=ref0['bendProbe'],after=ref1['bendProbe'])
        m0,m1=(v['bendProbe']['armMotionLowerBodyMax'] for v in (ref0,ref1))
        require(m0 is not None and m1 is not None and m1<=m0+.0002,'Repair worsened raised-arm distortion')
        # The exported vertex/UV data and diffuse pixels are checked exactly above.
        # Metal Workbench can round a few samples per frame differently even in
        # REST. Record and bound both the number of changed pixels and RMS error.
        stills=('Front','Back','SideL','SideR','Phone','Face','Quarter','Grip_Left','Grip_Right','Skirt')
        repair['poseViewDeltas']={}
        for tag in stills:
            with Image.open(previous/'Views'/(tag+'.png')) as v0, Image.open(audit/'Views'/(tag+'.png')) as v1:
                require(v0.mode==v1.mode and v0.size==v1.size,'Unmatched render layout')
                diff=ImageChops.difference(v0,v1)
                rms=max(ImageStat.Stat(diff).rms)
                rgb=diff.split()
                changed=ImageChops.lighter(rgb[0],ImageChops.lighter(rgb[1],rgb[2]))
                fraction=sum(changed.histogram()[1:])/(v0.width*v0.height)
                require(rms<.10 and fraction<.0005,'Check static-pose drift: '+tag)
            repair['poseViewDeltas'][tag]=dict(maxChannelRMS=rms,fraction=fraction)
    write(audit/'armor-weights.json',repair)
    cal=json.loads((audit/'calibration.json').read_text())
    if repair['unresolved']:cal['review'].append('Inspect possible central panel leakage; no auto-edits to ambiguous areas')
    require(not cal['failures'], 'Structural checks failed: '+', '.join(cal['failures']))
    geo.update(batch=name,fixture=trial,source_sha256=ident['source'],calibration=cal,weightCorrection=repair)
    geo.update(renderedNormals=corner,normalized_skin_sha256=ident['normalizedSkin'],neutral_audit_sha256=ident['neutralAudit'],
               neutralRepair=json.loads(neutral.read_text()))
    write(dest/'geometry.json',geo)
    names=['Albedo.png',unit+'.fbx',unit+'.blend','source-check.log','geometry.json']
    files={f:fingerprint(dest/f) for f in names}
    quality={str(f.relative_to(work)):fingerprint(f) for f in sorted(audit.rglob('*')) if f.is_file()}
    info=dict(batch=name,fixture=trial,identity=ident,sourceFile=src.name,files=files,scripts=deps,
              charpipe='31d424bb0bc494753d91d849c9e3ebe79ef2d50b',blender=cal['blender'],target_tris=0,
              fbx=binary,checks=quality,evidencePath=str(work.relative_to(ROOT)),needsReview=cal['review'],
              stage='fixture_only' if trial else 'offline_checked_pending_visual_and_unity',
              testedUtc=datetime.datetime.now(datetime.timezone.utc).isoformat())
    require(fingerprint(src)==ident['source'] and fingerprint(skin)==ident['normalizedSkin']
            and fingerprint(neutral)==ident['neutralAudit'] and deps==depend(),'Source or tooling changed during run')
    write(dest/'foot-report.json',info)
    if not trial:
        check_fresh(name,ident)
        # Publish only complete copies. The final receipt is the ready marker.
        published=[]
        try:
            for f in names+['foot-report.json']:
                temp=work/('publish-'+f)
                shutil.copy2(dest/f,temp)
                os.link(temp,src.parent/f)
                published.append((temp,src.parent/f))
            completed(src.parent,name,ident,deps)
        except Exception:
            for tmp,out in reversed(published):
                if out.exists() and out.samefile(tmp):out.unlink()
            raise
        finally:
            for tmp,_ in published: tmp.unlink(missing_ok=True)
    print('Checked',name,geo['tris'],'triangles',geo['image'],'review:',cal['review'])
    print('Evidence',audit)
    print('Outputs',dest if trial else src.parent)
def main():
    cli=argparse.ArgumentParser(description=__doc__)
    cli.add_argument('action',choices=['trial','refine','verify'])
    cli.add_argument('name',help='trial uses Blade/Pike/Bow, all other commands require Role_Country_v01')
    cli.add_argument('--sha256',help='Source fingerprint from independent receipt, required without studio.json')
    args=cli.parse_args()
    # Keep publication serial across all nine uniforms.
    import fcntl
    LEDGER.mkdir(parents=True,exist_ok=True)
    with (LEDGER/'local.lock').open('a') as lock:
        fcntl.flock(lock,fcntl.LOCK_EX)
        execute(args)
if __name__=='__main__':
    try: main()
    except Exception as exc:
        print('Stopped at first failed check:',exc,file=sys.stderr)
        raise
