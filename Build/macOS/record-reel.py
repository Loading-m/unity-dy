"""Run the signed game against a disposable local database. Never starts a live adapter."""
import argparse, math, wave, os, re, subprocess, sys, time, http.client, tempfile, socket, shutil, hashlib, json
from pathlib import Path

build = Path(__file__).resolve().parents[1]
app = build/'Fenghuo.app/Contents'
proof = build/'Verification'
# Full-route filming cast. The earlier 59279 draw can legitimately stop at
# the gate after a successful defence. Do not convert that into a later event.
seeds = dict(DuelSiege=81523, DualAlliance=61483, ThreeSiegeOne=43711,
             OneSiegeThree=65008, FourSeals=33691, DiplomacyWar=78246, close=61483)

def parse_tasks(argv=None):
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('tasks', nargs='*', help=', '.join(seeds))
    parser.add_argument('--seed', metavar='TASK=NUMBER', action='append', default=[],
                        help='Override a task seed. Can be given more than once.')
    options = parser.parse_args(argv)
    tasks = options.tasks or list(seeds)
    if len(set(tasks))!=len(tasks) or not set(tasks).issubset(seeds):
        parser.error('Choose each task only once from ' + ', '.join(seeds))
    for override in options.seed:
        task, _, number = override.partition('=')
        if task not in tasks or not re.fullmatch(r'[0-9]{1,10}', number) or int(number)>2147483647:
            parser.error('Expected --seed TASK=NUMBER for a selected task (0..2147483647)')
        seeds[task] = int(number)
    return tasks

host, port = '127.0.0.1', 17983
def check_port():
    # Darwin can reuse an unowned TIME_WAIT port. Never share a live listener,
    # including one bound on a wildcard interface, and never stop another app.
    lsof=shutil.which('lsof')
    if lsof:
        check=subprocess.run([lsof,'-nP','-t',f'-iTCP:{port}','-sTCP:LISTEN'],
                             capture_output=True,timeout=8)
        if check.stdout.strip() or check.returncode not in (0,1):
            raise RuntimeError(f'Port {port} is in use or cannot be checked')
    with socket.socket() as check:
        check.setsockopt(socket.SOL_SOCKET,socket.SO_REUSEADDR,1)
        check.bind((host,port))
        check.listen(1)

def assert_disposable(health, data):
    db=health.get('dbPath') if isinstance(health,dict) else None
    root=Path(data).resolve()
    month=health.get('periodId') if isinstance(health,dict) else None
    if (not isinstance(db,str) or not isinstance(month,str) or not re.fullmatch(r'[0-9]{4}-(?:0[1-9]|1[0-2])',month) or
        health.get('dataScope')!='drill' or health.get('status')!='ok' or not Path(db).is_absolute() or
        Path(db).resolve()!=root/f'fenghuo-{month}-drill.db' or not Path(db).is_file()):
        raise RuntimeError('Refusing to capture outside the disposable database')

def require_ready(service,data):
    # Talk directly to loopback. A proxy or a redirect is not this server.
    for _ in range(80):
        if service.poll() is not None:
            raise RuntimeError('Service exited before capture')
        client=http.client.HTTPConnection(host,port,timeout=1)
        try:
            client.request('GET','/api/health')
            response=client.getresponse()
            if response.status!=200:
                raise RuntimeError('Unexpected recording service health status')
            assert_disposable(json.loads(response.read()),data)
            if service.poll() is not None:
                raise RuntimeError('Service exited during the health check')
            return
        except (OSError,http.client.HTTPException):
            time.sleep(.2)
        finally:
            client.close()
    raise TimeoutError(f'No disposable service on {host}:{port}')

def check_palace(report,mode):
    defenders={'DuelSiege':{3},'DualAlliance':{2,3},'ThreeSiegeOne':{3},'OneSiegeThree':{1,2,3}}.get(mode)
    rows=re.findall(r'^\[Palace\] (.*)$',report,re.M)
    if not defenders:
        if rows or '[Standard]' in report or '[LastStand]' in report:
            raise RuntimeError('Unexpected palace ceremony in seal contest')
        return
    verdicts=re.findall(r'^\[LastStand\] (.*)$',report,re.M)
    labels=re.findall(r'^\[Exercise\] (?!mode=)(.+)$',report,re.M)
    if len(verdicts)!=1 or len(labels)!=1:
        raise RuntimeError('Missing or repeated final stand or verdict')
    number=r'\d+(?:\.\d+)?(?:[Ee][+-]?\d+)?'
    match=re.fullmatch(
        rf'outcome=(attack|defence) alive=(\d+) defence=(\d+) waiting=(\d+) onFlag=(\d+) held=({number})'
        rf' inbound=(\d+) waitForAid=({number}) elapsed=({number}) engaged=([01])',verdicts[0])
    if not match:
        raise RuntimeError('Missing or malformed final force, aid or contact evidence')
    outcome,alive,defence,waiting,present,held,inbound,aid,elapsed,engaged=match.groups()
    alive,defence,waiting,present,inbound=map(int,(alive,defence,waiting,present,inbound))
    held,aid,elapsed=map(float,(held,aid,elapsed))
    wiped=alive==inbound==0 and defence>0 and engaged=='1'
    if not (0<elapsed<=105.081 and held<=min(elapsed,7.081) and aid<=min(elapsed,45.081)
            and present<=alive and (held==0 or present>0 and defence==waiting==0) and (aid==0 or wiped)):
        raise RuntimeError('Contradictory final forces, relief or elapsed time')
    won=outcome=='attack'
    if won!=(alive>0 and present>0 and defence==waiting==0 and held>=7):
        raise RuntimeError('Final flag claim does not match the field')
    if won:
        team={0} if mode=='DuelSiege' else set(range(4))-defenders
        label=re.fullmatch(r'进攻方【(.+)】攻破王旗台，大获全胜！',labels[0])
    else:
        team=defenders
        if aid>=45:
            label=re.fullmatch(r'攻方兵力耗尽，45 秒内没有援军，防守方【(.+)】反击获胜！',labels[0])
        elif elapsed>=105:
            label=re.fullmatch(r'倒计时结束，王旗台屹立不倒！防守方【(.+)】守土告捷！',labels[0])
        else:
            raise RuntimeError('Early defensive victory')
    if (not label or len(label[1].split('、'))!=len(team) or
        set(label[1].split('、'))!={'齐楚燕赵'[n]+'国' for n in team}):
        raise RuntimeError('Winner, counterattack or timeout differs from final battlefield evidence')
    early=not won and alive==0
    if report.count('[Standard] seized ')!=int(won) or report.count('[Standard] planted, salute complete')!=int(won):
        raise RuntimeError('Incomplete or unexpected capture ceremony')
    if not rows and early:return
    team=re.fullmatch(r'committed left=(-1|[0-3]) centre=(-1|[0-3]) right=(-1|[0-3]) teams=([1-3])',rows[0] if rows else '')
    if not team or int(team[4])!=len(defenders):
        raise RuntimeError('Missing or incorrect palace commitment')
    doors={i:int(t) for i,t in enumerate(team.groups()[:3]) if t!='-1'}
    if set(doors)!={1:{1},2:{0,2},3:{0,1,2}}[len(defenders)] or set(doors.values())!=defenders:
        raise RuntimeError('Each defending country needs its own assigned door')
    if len(rows)>1 and rows[1]!='attacking vanguard reached the courtyard':
        raise RuntimeError('Palace gate opened before the attacking vanguard arrived')
    opened,arrived={},set()
    for row in rows[2:]:
        screen=re.fullmatch(r'screen=([012]) serial=([1-9]\d*) (\S+) · 殿前主将 hp=\S+ guard=\S+',row)
        exit=re.fullmatch(r'fielded door=([012]) serial=([1-9]\d*) at=\(.+\)',row)
        if screen:
            door=int(screen[1])
            if door in doors and door not in opened and screen[2] not in opened.values() and screen[3]=='齐楚燕赵'[doors[door]]:
                opened[door]=screen[2]
                continue
        if exit and int(exit[1]) not in arrived and opened.get(int(exit[1]))==exit[2]:
            arrived.add(int(exit[1]))
            continue
        raise RuntimeError('Repeated or misassigned palace general')
    missing=len(defenders)-len(arrived)
    if missing and (not early or waiting<missing):
        raise RuntimeError('Incomplete palace encounter')

def check_finale(rows, length, expected, clip):
    # Reject a partial take before writing its proof or launching an encoder.
    # The final source and preceding BedStop must share the settlement frame.
    cues=[line.split() for line in rows]
    if (len(cues)<2 or any(len(c)!=3 for c in cues) or
        [key for _,key,_ in cues if key in ('Seize','StandFast')]!=[expected] or
        cues[-1][1]!=expected or cues[-2][1]!='BedStop' or
        cues[-2][0]!=cues[-1][0] or float(cues[-2][2])!=0 or
        not math.isfinite(float(cues[-1][2])) or float(cues[-1][2])<=0):
        raise RuntimeError('Missing or interrupted finale '+expected)
    with wave.open(str(clip),'rb') as wav:
        count,rate=wav.getnframes(),wav.getframerate()
    needed=max(207 if expected=='Seize' else 174,(count*30+rate-1)//rate)
    available=length-int(cues[-1][0])
    if not count or available<needed:
        raise RuntimeError(f'Truncated {expected}: {available} of {needed} frames')

POLL_SECONDS = 20
STALL_SECONDS = 120
MAX_SECONDS = 12 * 60

def log_stamp(path):
    try:
        item=path.stat()
        return item.st_ino,item.st_size,item.st_mtime_ns
    except FileNotFoundError:
        return None

def frame_count(frames):
    # Unity's D4 and ffmpeg's %04d specify a minimum width. A long take
    # legitimately has 9999.jpg followed by 10000.jpg.
    length=sum(1 for f in frames.glob('*.jpg') if f.stem.isascii() and f.stem.isdigit())
    if not length or not all((frames/f'{i:04d}.jpg').is_file() for i in range(length)):
        raise ValueError('Missing capture frames')
    return length

class CaptureWatch:
    """Watch one Unity child. A previous run's log cannot supply progress."""
    def __init__(self,task,log,boot):
        self.task,self.log,self.boot=task,log,boot
        self.stamps=(log_stamp(log),log_stamp(boot))
        self.original_log=self.stamps[0]
        self.started=self.progress=time.monotonic()
        self.frames=self.latest_frame=None
        self.count=0

    def poll(self):
        now=time.monotonic()
        if now-self.started>=MAX_SECONDS:
            raise TimeoutError(f'{self.task} reached the {MAX_SECONDS}s capture limit. Check {self.log}')
        stamps=(log_stamp(self.log),log_stamp(self.boot))
        if stamps!=self.stamps:
            self.progress=now
            if self.frames is None and stamps[0] is not None and stamps[0]!=self.stamps[0]:
                # The frame folder is created once by this capture. Treat a
                # partial log line as incomplete until it names a real folder.
                found=re.search(r'^\[Reel\] (.+)$',self.log.read_text(errors='replace'),re.M)
                if found:
                    folder=Path(found[1].strip())
                    if folder.is_absolute() and folder.is_dir():
                        self.frames=folder
                        self.latest_frame=now
            self.stamps=stamps
        if self.frames is not None:
            try:
                with os.scandir(self.frames) as entries:
                    count=sum(1 for e in entries if e.name.endswith('.jpg') and e.name[:-4].isdigit()
                              and e.is_file(follow_symlinks=False))
            except FileNotFoundError:
                count=0
            if count>self.count:
                self.count=count
                self.latest_frame=self.progress=now
        print(f'{self.task} {now-self.started:.0f}s, {self.count} frames, '
              f'last progress {now-self.progress:.0f}s ago',flush=True)
        if now-self.progress>=STALL_SECONDS:
            raise TimeoutError(f'{self.task} no new frames or logs for {STALL_SECONDS}s. Check {self.log}')
        if self.latest_frame is not None and now-self.latest_frame>=STALL_SECONDS:
            raise TimeoutError(f'{self.task} frame count stuck at {self.count} for {STALL_SECONDS}s. Check {self.log}')

def stop_child(child):
    # Only use a Popen handle returned by this run.
    if child.poll() is not None:return
    child.terminate()
    try:
        child.wait(timeout=5)
    except subprocess.TimeoutExpired:
        if child.poll() is None:child.kill()
        child.wait(timeout=5)

def capture(task,args,log,stream):
    watch=CaptureWatch(task,log,Path(stream.name))
    child=subprocess.Popen(args,stdout=stream,stderr=subprocess.STDOUT)
    try:
        while True:
            remaining=MAX_SECONDS-(time.monotonic()-watch.started)
            if remaining<=0:
                raise TimeoutError(f'{task} reached the {MAX_SECONDS}s capture limit. Check {log}')
            try:
                status=child.wait(timeout=min(POLL_SECONDS,remaining))
            except subprocess.TimeoutExpired:
                watch.poll()
                continue
            if status:raise subprocess.CalledProcessError(status,args)
            if log_stamp(log) in (None,watch.original_log):
                raise RuntimeError(f'{task} exited without a new game log. Check {log}')
            return
    finally:
        stop_child(child)

def record(task):
    close = task == 'close'
    mode = 'DualAlliance' if close else task
    log = proof/(task+'.log')
    args = [app/'MacOS/Fenghuo', '-siege-test', '-screen-width','1080', '-screen-height','1440',
            '-screen-fullscreen','0', '-exercise', str(seeds[task]), '-drill-mode',mode,
            '-siege-reel', '-logFile', log]
    if close:
        args.append('-combat-detail')
    with (proof/(task+'-boot.log')).open('wb') as stream:
        capture(task,args,log,stream)
    report = log.read_text(errors='replace')
    if re.search(r'Exception:|Shader error|^ERROR:', report, re.M):
        raise RuntimeError(f'Check {log}')
    frames = Path(re.search(r'^\[Reel\] (.*)$',report,re.M)[1].strip())
    if close and not (frames/'0959.jpg').is_file():
        raise RuntimeError('Incomplete close-up capture')
    if not re.search(rf'^\[Exercise\] mode={mode} seed={seeds[task]} ',report,re.M):
        raise RuntimeError(f'Unexpected exercise name or seed in {log}')
    if not close and (report.count('[Combat]') != 1 or report.count('[Exercise]') != 2):
        raise RuntimeError(f'Incomplete battle in {log}')
    if not close:check_palace(report,mode)
    cues = frames/'cues.tsv'
    settings = build.parent/'Game/Assets/Resources/BattleSettings.asset'
    count = frame_count(frames)
    if not close:
        expected='Seize' if '[Standard] seized ' in report else 'StandFast'
        check_finale(cues.read_text().splitlines(),count,expected,settings.parent/'Audio'/(expected+'.wav'))
    shutil.copyfile(cues,proof/(task+'-cues.tsv'))
    binary = app/'Resources/Data/Managed/Assembly-CSharp.dll'
    info = dict(mode=mode,seed=seeds[task],speed=1 if close else 2,
                captured_frames=count,
                settings_source_sha256=hashlib.sha256(settings.read_bytes()).hexdigest(),
                assembly_sha256=hashlib.sha256(binary.read_bytes()).hexdigest(),
                cues_sha256=hashlib.sha256(cues.read_bytes()).hexdigest())
    (proof/(task+'-record.json')).write_text(json.dumps(info,indent=2)+'\n')
    for line in report.splitlines():
        if line.startswith(('[Exercise]', '[Combat]', '[Gate]', '[Marshal]', '[Reel]',
                            '[Palace]', '[Engagements]', '[ArtStock]', '[MarshalArt]', '[OfficerContact]', '[LastStand]', '[Standard]')):
            print(line,flush=True)
    output = build/'Fenghuo-Combat.mp4' if close else build/'Demos'/(task+'.mp4')
    job=subprocess.Popen([sys.executable, build/'macOS/encode-reel.py', frames, output])
    job.encoder_deadline=time.monotonic()+MAX_SECONDS
    return job

def finish_children(service, jobs, first_error):
    # Only the Popen handles returned by this invocation own these children.
    # Never signal by name, PID lookup, process group or the port owner.
    problems=[]
    try:
        if service.poll() is None:
            service.terminate()
            try:
                service.wait(timeout=10)
            except subprocess.TimeoutExpired:
                if service.poll() is None:
                    print('Temporary recorder service did not stop, ending its child process.',file=sys.stderr)
                    service.kill()
                service.wait(timeout=5)
    except (OSError,subprocess.SubprocessError) as exc:
        problems.append(f'Service cleanup: {exc}')
    for job in jobs:
        try:
            # Encoders run in parallel with later takes. Never wait indefinitely
            # for a failed encoder after the temporary service has stopped.
            left=max(0,getattr(job,'encoder_deadline',time.monotonic()+MAX_SECONDS)-time.monotonic())
            try:
                code=job.wait(timeout=left)
            except subprocess.TimeoutExpired:
                stop_child(job)
                problems.append('Encoder exceeded its time limit')
                continue
            if code:problems.append(f'Encoder exited with status {code}')
        except (OSError,subprocess.SubprocessError) as exc:
            problems.append(f'Encoder cleanup: {exc}')
    if not problems:return
    message='; '.join(problems)
    if first_error is None:
        raise RuntimeError(message)
    if hasattr(first_error,'add_note'):
        first_error.add_note(message)
    else:
        print(message,file=sys.stderr)

def main(argv=None):
    tasks=parse_tasks(argv)
    proof.mkdir(exist_ok=True)
    (build/'Demos').mkdir(exist_ok=True)
    check_port()
    with tempfile.TemporaryDirectory(prefix='Fenghuo-') as data, (proof/'drill-service.log').open('wb') as log:
        env = dict(os.environ, FENGHUO_DATA_DIR=data, FENGHUO_PORT=str(port))
        for key in ('FENGHUO_ROOM_ID','DYHUB_WS_URL'): env.pop(key,None)
        service = subprocess.Popen([app/'Helpers/Services/Fenghuo.Server'], env=env, stdout=log, stderr=subprocess.STDOUT)
        jobs = []
        try:
            for task in tasks:
                require_ready(service,data)
                print('Recording', task, flush=True)
                jobs.append(record(task))
        finally:
            finish_children(service,jobs,sys.exc_info()[1])

if __name__=='__main__':
    main()
