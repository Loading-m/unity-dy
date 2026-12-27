"""Offline recorder regression. No process, socket, sound, game or evidence is created."""
import argparse
import importlib.util
import io
import subprocess
from contextlib import redirect_stdout, nullcontext
from pathlib import Path
from types import SimpleNamespace
from unittest.mock import patch

import battle_report as report


def require(ok, reason):
    if not ok:
        raise AssertionError(reason)


def reject(fn, expected):
    try:
        fn()
    except expected:
        return
    raise AssertionError('Expected rejection by '+str(fn))


def recorder(path):
    spec=importlib.util.spec_from_file_location('record_reel',path)
    module=importlib.util.module_from_spec(spec)
    with patch('subprocess.Popen',side_effect=AssertionError('unexpected child')), \
            patch('socket.socket',side_effect=AssertionError('unexpected socket')):
        spec.loader.exec_module(module)
    return module


def decisions(r):
    invalid=0
    for mode,(attack,defence) in report.SIEGE.items():
        names=lambda team:'、'.join('齐楚燕赵'[n]+'国' for n in team)
        routed='攻方兵力耗尽，45 秒内没有援军，防守方【'+names(defence)+'】反击获胜！'
        hold='倒计时结束，王旗台屹立不倒！防守方【'+names(defence)+'】守土告捷！'
        win='进攻方【'+names(attack)+'】攻破王旗台，大获全胜！'
        doors={1:[1],2:[0,2],3:[0,1,2]}[len(defence)]
        nation=dict(zip(doors,defence))
        front=('[Exercise] mode='+mode+'\n[Advance] Arrived stage=3 ...\n[Field] area=4 name=Wangqi\n'
               f'[Palace] committed left={nation.get(0,-1)} centre={nation.get(1,-1)} right={nation.get(2,-1)} teams={len(defence)}\n'
               '[Palace] attacking vanguard reached the courtyard\n')
        for d in doors:
            front+=(f'[Palace] screen={d} serial={d+1} '+('齐楚燕赵'[nation[d]])+' · 殿前主将 hp=32.0 guard=9.0\n'
                    f'[Palace] fielded door={d} serial={d+1} at=({(-5.72,1.88,5.72)[d]}, 94.32)\n')
        counter='outcome=defence alive=0 defence=1 waiting=0 onFlag=0 held=0 inbound=0 waitForAid=45.065 elapsed=64.1 engaged=1'
        timeout='outcome=defence alive=3 defence=2 waiting=0 onFlag=1 held=0 inbound=0 waitForAid=0 elapsed=105.033 engaged=1'
        claim='outcome=attack alive=3 defence=0 waiting=0 onFlag=2 held=7.03 inbound=0 waitForAid=0 elapsed=12.31 engaged=0'

        def check(line,label,accepted):
            nonlocal invalid
            banner=f'[Standard] seized {defence[0]} -> {attack[0]}, present {sum(1<<n for n in attack)}\n'
            ending='[Standard] planted, salute complete\n'
            text=(front+'[LastStand] '+line+'\n'+(banner if label==win else '')+
                  '[Combat] ...\n[Exercise] '+label+'\n'+(ending if label==win else ''))
            def parse():
                outcome=report.settlement(mode,label,True)
                evidence={'mode':mode,'outcome':label}
                report.palace(text,evidence,outcome)
                return evidence['last_stand']['reason']
            if accepted:
                r.check_palace(text,mode)
                require(parse()==accepted,'verdict differs between recorder and report')
            else:
                reject(lambda:r.check_palace(text,mode),RuntimeError)
                reject(parse,ValueError)
                invalid+=1

        check(claim,win,'capture')
        check(timeout,hold,'timeout')
        check(counter,routed,'counterattack')
        # A late wipe with less than 45 seconds of continuous absence is a timeout.
        check(counter.replace('45.065','24').replace('64.1','105'),hold,'timeout')
        for before,after in [('alive=0','alive=2'),('defence=1','defence=0'),('inbound=0','inbound=1'),
                ('engaged=1','engaged=0'),('45.065','44.9999'),('45.065','45.9'),('64.1','40'),
                ('64.1','106'),('onFlag=0','onFlag=1'),('held=0','held=1'),(' engaged=1','')]:
            check(counter.replace(before,after),routed,None)
        check(counter,hold,None)
        check(timeout,routed,None)
        check(timeout.replace('105.033','104.99'),hold,None)
        check(claim.replace('7.03','6.99'),win,None)
        check(claim.replace('waiting=0','waiting=1'),win,None)
        check(counter,routed.replace(names(defence),names(attack)),None)
    print(f'OK recorder and report, four siege coalitions, three outcomes, {invalid} contradictory results rejected')


def watchdog(r):
    class Child:
        def __init__(self,work,exit_at,code=0,ignore=False):
            self.seconds=0
            self.work,self.exit_at,self.code,self.ignore=work,exit_at,code,ignore
            self.status=None
            self.stops=[]
            self.timeouts=[]
        def poll(self):
            return self.status
        def wait(self,timeout):
            if self.status is not None:
                return self.status
            self.timeouts.append(timeout)
            self.seconds+=timeout
            if self.seconds>=self.exit_at:
                self.status=self.code
                return self.code
            raise subprocess.TimeoutExpired(['synthetic-only'],timeout)
        def terminate(self):
            self.stops.append('term')
            if not self.ignore:self.status=-15
        def kill(self):
            self.stops.append('kill')
            self.status=-9

    def run(work,exit_at=999,code=0,ignore=False,error=None):
        child=Child(work,exit_at,code,ignore)
        log=Path('fixture.log')
        stream=SimpleNamespace(name='fixture-boot.log')
        def stamp(path):
            t=child.seconds
            if path!=log or work=='silent' or t==0:return (1,1,1)
            return (1,t,t) if work in ('chatty','startup') else (1,2,2)
        def entries(_):
            n=1 if work=='chatty' else int(child.seconds//20)
            return nullcontext([SimpleNamespace(name=f'{i:04d}.jpg',is_file=lambda **kw:True) for i in range(n)])
        row='[Reel] /synthetic-only\n' if work!='startup' else 'Loading resources\n'
        with patch.object(r,'time',SimpleNamespace(monotonic=lambda:child.seconds)), \
                patch.object(r,'log_stamp',side_effect=stamp),patch.object(r.os,'scandir',side_effect=entries), \
                patch.object(Path,'read_text',return_value=row),patch.object(Path,'is_dir',return_value=True), \
                patch.object(r.subprocess,'Popen',return_value=child),redirect_stdout(io.StringIO()):
            fn=lambda:r.capture('fixture',['synthetic-only'],log,stream)
            if error:reject(fn,error)
            else:fn()
        return child

    require((r.POLL_SECONDS,r.STALL_SECONDS,r.MAX_SECONDS)==(20,120,720),'unexpected recorder limits')
    long=run('frames',480)
    require(long.status==0 and not long.stops and long.timeouts==[20]*24,'a progressing 8-minute take was interrupted')
    stalled=run('silent',error=TimeoutError)
    require(stalled.seconds==120 and stalled.stops==['term'],'silent child or stale game log')
    stuck=run('chatty',ignore=True,error=TimeoutError)
    require(stuck.seconds==145 and stuck.stops==['term','kill'],'logging loop hid a stuck frame writer')
    for work in ('frames','startup'):
        absolute=run(work,error=TimeoutError)
        require(absolute.seconds==720 and absolute.stops==['term'],'absolute limit')
    require(not run('silent',20,error=RuntimeError).stops,'stale completed take accepted')
    require(not run('frames',20,code=5,error=subprocess.CalledProcessError).stops,'failed capture accepted')
    service=Child('silent',0)
    service.status=0
    encoder=Child('silent',999,ignore=True)
    encoder.encoder_deadline=0
    reject(lambda:r.finish_children(service,[encoder],None),RuntimeError)
    require(not service.stops and encoder.stops==['term','kill'],'only the hung encoder must be stopped')
    print('OK simulated capture clock, progress past 360s, idle, log churn, 720s limit, failed child, bounded encoder')


def old_pilot(r,path):
    data=report.inspect(path,'DuelSiege',False)
    require('守土告捷' in data['outcome'],'expected a historical defensive timeout')
    reject(lambda:r.check_palace(path.read_text(),'DuelSiege'),RuntimeError)
    try:report.inspect(path,'DuelSiege',True)
    except ValueError as exc:
        require('final force, aid or contact evidence' in str(exc),'unexpected rejection: '+str(exc))
    else:raise AssertionError('earlier fixture cannot certify a current final battle')
    print('OK old pilot is readable but cannot certify a timed counterattack or a current recording')


def numbered_frames(r,encoder):
    class Folder:
        def __init__(self):
            self.names={f'{n:04d}.jpg' for n in range(10005)}
            self.names.update({'poster.jpg','frame.jpg','０１.jpg'})
        def glob(self,pattern):
            require(pattern=='*.jpg','the scanner may not assume a four-character limit')
            return (SimpleNamespace(stem=name[:-4]) for name in self.names)
        def __truediv__(self,name):
            return SimpleNamespace(is_file=lambda:name in self.names)
    for module in (r,encoder):
        frames=Folder()
        require(module.frame_count(frames)==10005,'long capture was truncated')
        frames.names.remove('10002.jpg')
        reject(lambda:module.frame_count(frames),ValueError)
        frames.names.clear()
        reject(lambda:module.frame_count(frames),ValueError)
    print('OK recorder and encoder agree on 10,005 frames and reject a gap beyond frame 9,999')


if __name__=='__main__':
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--recorder',type=Path,default=Path('Build/macOS/record-reel.py'))
    parser.add_argument('--old-pilot',type=Path)
    args=parser.parse_args()
    candidate=recorder(args.recorder)
    decisions(candidate)
    watchdog(candidate)
    numbered_frames(candidate,recorder(args.recorder.with_name('encode-reel.py')))
    if args.old_pilot:old_pilot(candidate,args.old_pilot)
