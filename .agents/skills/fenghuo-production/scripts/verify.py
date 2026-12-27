"""Regression tests against the six current local drills. Never contact a server."""
import argparse
import json
import re
import shutil
import subprocess
import sys
import tempfile
from pathlib import Path

scripts = Path(__file__).resolve().parent
skill = scripts.parent
proof = Path('Build/Verification')
fingerprints=[]
rejected=0

def check(condition, detail):
    if not condition:
        raise SystemExit(f'FAILED {detail}')

def run(name, args, expect=0, reason=None):
    global rejected
    if name=='battle_report.py':
        if '--logs' not in args:args=[*args,'--logs',proof]
        args=[*args,*fingerprints]
    r = subprocess.run([sys.executable, '-B', scripts/name, *args], capture_output=True, text=True)
    check(r.returncode == expect, (name, args, r.stderr[-420:], r.stdout[:150]))
    if reason:
        check(reason in r.stderr, (reason,r.stderr[-200:]))
    if expect==2 and name=='battle_report.py':rejected+=1
    return r.stdout

def links():
    for p in skill.rglob('*.md'):
        for link in re.findall(r'\]\(([^)]+)\)', p.read_text()):
            if '://' not in link:
                check((p.parent/link).exists(), (p, link))
    table = (skill/'references/sources.md').read_text().splitlines()
    rows = [line for line in table if 'https://x.com/icebakbum/status/' in line]
    check(len(rows) == len({r.split('/status/')[1].split(')')[0] for r in rows}) == 10, 'source count')
    for row in rows:
        cells = row.strip('|').split('|')
        check(len(cells)==4 and all(c.strip() for c in cells) and '.md)' in cells[-1], 'missing decision or method')
    print('OK 10 distinct X posts with decisions and acceptance links, local paths exist')

def review(d):
    record, sample = d/'review.json', d/'front.png'
    shutil.copy(Path('AssetsSource/Views/Blade_v01/front.png'), sample)
    args = ['--root',d,'create',record,'--item','Blade-v01','--stage','concept','--reason','首审手型','--evidence',sample]
    run('review.py',args)
    run('review.py',args,1)
    verify = ['--root',d,'check',record]
    check('Decision: pending' in run('review.py',verify), 'improper autoapproval')
    sample.write_bytes(b'updated-test')
    check('STALE' in run('review.py',verify,2),'changed sample')
    sample.unlink()
    check('STALE' in run('review.py',verify,2),'missing sample')
    print('OK review rejects overwrite, flags changed/missing evidence, no autoapproval')

def rules():
    """In-memory parser tests only. No match, capture, service or generated evidence."""
    import battle_report as report
    failures=0
    def deny(fn,*args):
        nonlocal failures
        try:fn(*args)
        except ValueError:
            failures+=1
            return
        raise SystemExit('FAILED parser accepted '+str(args)[:180])
    check(report.MODES==('DuelSiege','DualAlliance','ThreeSiegeOne','OneSiegeThree','FourSeals','DiplomacyWar'),
          'current modes or order')
    # These three-class logs were enough for the retired generic models.
    # Missing the published catalog must not select that validation path.
    retired=''.join(f'[FieldArmy] role={i} body={body} verts=6000 frames=34\n'
                    for i,body in enumerate(('Blade','Pike','Bow')))+'[Rally] inspiredActions=0\n'
    with tempfile.TemporaryDirectory() as empty:
        deny(report.active_roster,retired,'moraleRecovery: 0.4',
             {'mode':'FourSeals','entrances':0},Path(empty))
    deny(report.settlement,'DragonEscort','【齐国】龙镖率先抵关，夺魁！',True)
    for mode,(attack,defence) in report.SIEGE.items():
        names=lambda ids:'、'.join('齐楚燕赵'[i]+'国' for i in ids)
        win='进攻方【'+names(attack)+'】攻破王旗台，大获全胜！'
        hold='倒计时结束，王旗台屹立不倒！防守方【'+names(defence)+'】守土告捷！'
        counter='攻方兵力耗尽，45 秒内没有援军，防守方【'+names(defence)+'】反击获胜！'
        check(report.settlement(mode,win,True)=='attack' and report.settlement(mode,hold,True)=='defence',
              'winner or defending coalition')
        deny(report.settlement,mode,win.replace(names(attack),names(defence)),True)
        check(report.settlement(mode,counter,True)=='defence','counterattack label')
        deny(report.settlement,mode,counter.replace(names(defence),names(attack)),True)
        deny(report.settlement,mode,counter.replace('45 秒','44 秒'),True)
        doors={1:[1],2:[0,2],3:[0,1,2]}[len(defence)]
        posted=[-1]*3
        for door,nation in zip(doors,defence):posted[door]=nation
        approach='[Exercise] mode='+mode+'\n[Advance] Arrived stage=3 ...\n[Field] area=4 name=Wangqi\n'
        commit=f'[Palace] committed left={posted[0]} centre={posted[1]} right={posted[2]} teams={len(defence)}\n'
        arrival='[Palace] attacking vanguard reached the courtyard\n'
        front=approach+commit+arrival
        for door in doors:
            front+=f'[Palace] screen={door} serial={door+5} '+('齐楚燕赵'[posted[door]])+' · 殿前主将 hp=21.0 guard=7.2\n'
        for door in reversed(doors):
            x=(-5.72,1.88,5.72)[door]
            front+=f'[Palace] fielded door={door} serial={door+5} at=({x}, 94.32)\n'
        claim='[LastStand] outcome=attack alive=2 defence=0 waiting=0 onFlag=1 held=7.001 inbound=0 waitForAid=0 elapsed=28.25 engaged=1\n'
        delayed='[LastStand] outcome=defence alive=2 defence=0 waiting=1 onFlag=1 held=0 inbound=1 waitForAid=0 elapsed=105.02 engaged=0\n'
        routed='[LastStand] outcome=defence alive=0 defence=15 waiting=0 onFlag=0 held=0 inbound=0 waitForAid=45.01 elapsed=71.2 engaged=1\n'
        banner=f'[Standard] seized {defence[0]} -> {attack[0]}, present {sum(1<<n for n in attack)}\n'
        finale='[Combat] ...\n[Exercise] '
        proof=front+claim+banner+finale+win+'\n[Standard] planted, salute complete\n'
        result={'mode':mode,'outcome':win}
        report.palace(proof,result,'attack')
        check(tuple(result['standards']['raised'])==attack,'unexpected flag coalition')
        check({v['nation'] for v in result['palace']['officers'].values()}==set(defence) and
              len(result['palace']['officers'])==len(defence),'wrong count of actual palace officers')
        door=doors[0]
        errors=[('waiting=0','waiting=1'),('defence=0','defence=1'),('held=7.001','held=6.99999'),
                ('alive=2','alive=0'),('onFlag=1','onFlag=0'),('onFlag=1','onFlag=3'),
                (banner,''),(banner,banner+banner),(banner,banner.replace('present ','present 1')),
                ('94.32','106.32'),(f'fielded door={door}',f'fielded door={(door+1)%3}'),
                (f'screen={door} serial={door+5}',f'screen={door} serial=9'),
                ('planted, salute complete','planted'),('殿前主将','左卫将军'),
                (commit,''),(arrival,''),(arrival,arrival+arrival),(commit,commit+commit),(commit,commit.replace('teams=', 'teams=0')),
                (commit,commit+f'[Palace] screen={door} serial=8 赵 · 殿前主将 hp=21.0 guard=7.2\n'),
                (f'screen={door}',f'screen={(door+1)%3}')]
        if len(doors)>1:
            errors.append((commit,commit.replace('right='+str(defence[-1]),'right='+str(defence[0]))))
            errors.append(('screen=2 serial=7','screen=2 serial=5'))
        else:
            wrong=commit.replace('left=-1','left='+str(defence[0])).replace('centre='+str(defence[0]),'centre=-1')
            errors.append((commit,wrong))
        for old,new in errors:
            check(old in proof,('missing palace fixture',old))
            deny(report.palace,proof.replace(old,new),{'mode':mode,'outcome':win},'attack')
        report.palace(front+delayed+finale+hold,{'mode':mode,'outcome':hold},'defence')
        defence_result={'mode':mode,'outcome':counter}
        report.palace(front+routed+finale+counter,defence_result,'defence')
        check(defence_result['last_stand']['reason']=='counterattack','counterattack parsed as timeout')
        for before,after in [('alive=0','alive=1'),('defence=15','defence=0'),('inbound=0','inbound=1'),
                ('onFlag=0','onFlag=1'),('held=0','held=1'),('engaged=1','engaged=0'),
                ('45.01','44.999999'),('45.01','45.9'),('71.2','44'),('71.2','105.10'),
                ('71.2','7e400'),('inbound=0 ',''),(' engaged=1','')]:
            deny(report.palace,front+routed.replace(before,after)+finale+counter,defence_result,'defence')
        deny(report.palace,front+delayed+finale+counter,defence_result,'defence')
        deny(report.palace,front+delayed.replace('105.02','104.999')+finale+hold,{'mode':mode,'outcome':hold},'defence')
        deny(report.palace,front+routed.replace('71.2','105')+finale+hold,{'mode':mode,'outcome':hold},'defence')
        deny(report.palace,front+delayed+banner+finale+hold,{'mode':mode,'outcome':hold},'defence')
        deny(report.palace,approach+delayed+finale+hold,{'mode':mode,'outcome':hold},'defence')
        end=delayed.replace('alive=2','alive=0').replace('onFlag=1','onFlag=0')+finale+hold
        for prefix,pending in [(approach,len(doors)),(front.rsplit('[Palace] fielded',1)[0],1)]:
            result={'mode':mode,'outcome':hold}
            report.palace(prefix+end,result,'defence')
            check(result['palace']['unfielded']==pending and len(result['palace']['officers'])==len(doors)-pending,
                  'an unarrived officer was counted on the battlefield')
        deny(report.palace,approach+commit+end.replace('waiting=1','waiting=0'),{'mode':mode,'outcome':hold},'defence')
    # The first wind-up can miss. It cannot consume a charge or deal damage.
    def arts(lines,scheduled=True):
        record={'mode':'DuelSiege','melee_samples':{'sweep_kills':12}}
        report.marshal_arts(lines,record,scheduled=scheduled)
        return record['marshal_arts']
    moves=('[Exercise] mode=DuelSiege\n'
           '[MarshalBody] seated=MarshalSeat faction=0 serial=1 horse=WarhorseSeat commander=True\n')
    for n in ('Qi','Zhao'):
        for i in range(3):moves+=f'[ArtStock] nation={n} accepted=1 stored={i+1}\n'
    moves+='[MarshalArt] begin nation=Qi serial=1 form=Thrust mounted=True\n'
    for i,(form,cap) in enumerate((('Thrust',3),('Sweep',5),('Reverse',4))):
        moves+=(f'[MarshalArt] begin nation=Qi serial=1 form={form} mounted=True\n'
                f'[MarshalArt] hit nation=0 serial=1 form={form} count={cap} stored={2-i} time={1+6*i} '
                'from=(-0.01, 2.0, 1.0) point=(1.9, 1.7, 0.5)\n')
    moves+='[Combat] ...\n'
    valid=arts(moves)
    check(valid['attempts']==4 and len(valid['hits'])==3 and
          valid['remaining']['Zhao']==3 and valid['remaining']['Qi']==0 and not valid['officer_hits'],
          'wind-up deducted a charge or legacy hits were treated as challenges')
    # Original hand-written logs predate anonymous serials and target receipts.
    # Keep testing that archive independently of the current recording gate.
    def challenges(lines,ground=7,lance=13,mounted=3,mode='DuelSiege',current=False):
        record={'mode':mode,'melee_samples':{'sweep_kills':ground},
                'mounted_duel':{'hits':2,'infantry_hits':3},
                'combat':{'mountedContacts':mounted,'lanceHits':lance},
                'palace':{'officers':{'9':{'nation':3,'hp':9.5}}}}
        report.marshal_arts(lines,record,scheduled=True,current=current)
        return record['marshal_arts']
    enemy=('[MarshalBody] seated=MarshalSeat faction=3 serial=2 horse=WarhorseSeat commander=True\n'
           '[Marshal] 赵守 · 乙 gift=骑将 hp=16 guard=3.2\n')
    updated=moves.replace('0.5)\n','0.5) officerLoss=0\n')
    mixed=updated.replace('count=5','count=1').replace('officerLoss=0\n[MarshalArt] begin nation=Qi serial=1 form=Reverse',
          'officerLoss=2.375\n[MarshalArt] begin nation=Qi serial=1 form=Reverse')
    duel=mixed.replace('[ArtStock]',enemy+'[ArtStock]',1)
    result=challenges(duel)
    check(result['officer_hits']==1 and result['officer_loss']==2.375 and result['kills']==7
          and result['hits'][1]['kills']==0 and result['remaining']['Qi']==0
          and result['released']['Qi']==3,'officer hit counted as a ground loss or multiple charges')
    guard='[Palace] fielded door=1 serial=9 at=(1.88, 94.32)\n'
    palace=duel.replace(enemy,guard)
    check(challenges(palace)['officer_hits']==1,'palace guard not eligible after arrival')
    waiting='[Palace] screen=1 serial=9 赵 · 殿前主将 hp=9.5 guard=3.2\n'
    deny(challenges,duel.replace(enemy,waiting))
    crossing=('[Field] area=3 name=Sanyin\n[Advance] Arrived stage=3 forward=32.11 crossing=4 time=1.25\n'
              '[Field] area=4 name=Wangqi\n[Advance] Arrived stage=4 forward=86.73 crossing=2 time=5.12\n')
    check(challenges(duel.replace(enemy,enemy.replace('赵守 · 乙','赵守')+crossing))['officer_hits']==1,
          'unnamed commander lost across areas')
    check(challenges(duel.replace('faction=3','faction=1'),7,13,3,'OneSiegeThree')['officer_hits']==1,
          'another member of the defending coalition was treated as an ally')
    deny(challenges,duel.replace('serial=2 horse=WarhorseSeat commander=True','serial=2 horse=WarhorseSeat commander=False'))
    check(challenges(updated,12,17,2)['officer_loss']==0,'ground strike changed officer health')
    check(challenges(duel.replace('2.375','1.1920929E-07'))['officer_hits']==1,'small finishing blow lost')
    transition='[Dismount] serial=2 cause=reach hp=16.00 mount=2.60 blocked=3.21s misses=2\n'
    foot='[Dismount] serial=2 fighting on foot hp=16.00/16.00 guard=3.20\n'
    check(challenges(duel.replace(enemy,enemy+transition+foot))['officer_hits']==1,'enemy on foot not eligible')
    deny(challenges,duel.replace(enemy,enemy+'[MarshalFall] serial=2 hp=0 guard=0 loss=0 after=4s\n'))
    check(challenges(moves,12,17,2)['kills']==12,'pre-officer archive rejected')
    deny(challenges,moves,12,17,2,'DuelSiege',True)
    deny(challenges,mixed)
    deny(challenges,duel.replace(enemy,enemy+transition))
    deny(challenges,duel.replace('faction=3','faction=0'))
    deny(challenges,duel.replace('faction=3','faction=1'),7,13,3,'ThreeSiegeOne')
    deny(challenges,palace.replace('2.375','10'))
    deny(challenges,duel,8)
    deny(challenges,duel,7,12)
    deny(challenges,duel,7,13,2)
    deny(challenges,duel.replace('count=1','count=2'))
    deny(challenges,duel.replace(' officerLoss=2.375',''))
    for value in ('-1','NaN','Infinity','1e999','17','0','2.375 officerLoss=0'):
        deny(challenges,duel.replace('2.375',value))
    def paired(lines,ground=7,lance=13,mounted=3,mode='DuelSiege'):
        return challenges(lines,ground,lance,mounted,mode,True)
    giver='[Marshal] serial=1 faction=0 gift=将军令 hp=16 guard=6\n'
    target=enemy.replace('赵守 · 乙','serial=2 faction=3')
    receipt='[OfficerContact] serial=1 victim=2 faction=3 riding=True before=16 after=13.625 y=2.30\n'
    strike='[MarshalArt] hit nation=0 serial=1 form=Sweep'
    current=duel.replace(enemy,giver+target).replace(strike,receipt+strike)
    resolved=paired(current)
    proof=resolved['hits'][1]['officer_contact']
    check((proof['victim'],proof['nation'],proof['riding'],proof['before'],proof['after'])==
          (2,'Zhao',True,16,13.625) and resolved['kills']==7,'wrong victim or health proof')
    # Round-trip Single values do not necessarily subtract exactly as decimals.
    exact=current.replace('13.625','14.1975').replace('2.375','1.80249977')
    check(paired(exact)['officer_hits']==1,'Unity Single subtraction')
    deny(paired,exact.replace('1.80249977','1.802501'))
    foot_case=current.replace(target,target+transition+foot).replace('riding=True','riding=False').replace('y=2.30','y=1.65')
    palace_case=current.replace(target,guard).replace('victim=2','victim=9').replace('riding=True','riding=False')
    palace_case=palace_case.replace('before=16 after=13.625 y=2.30','before=9.5 after=7.125 y=1.65')
    check(not paired(foot_case)['hits'][1]['officer_contact']['riding'],'return to foot combat ignored')
    check(paired(palace_case)['hits'][1]['officer_contact']['victim']==9,'fielded guard lost')
    deny(paired,palace_case.replace(guard,waiting))
    deny(paired,foot_case.replace(foot,''))
    deny(paired,foot_case.replace('riding=False','riding=True'))
    sortie=('[Sortie] area=1 nation=3 mounted=2 lane=1 side=defend start=(11.00, 20.72) '
            'mouth=(11.00, 14.10) clear=(11.00, 9.17) saddle=False\n')
    clear='[Sortie] clear mounted=2 position=(11.00, 9.17) after=2.47\n'
    check(paired(current.replace(target,target+sortie+clear))['officer_hits']==1,'arrival ignored')
    deny(paired,current.replace(target,target+sortie))
    gate='[Gate] Ram deployed, remaining=0 time=96.3\n'
    deny(paired,current.replace(target,gate+target))
    check(paired(current.replace(target,gate+target+crossing))['officer_hits']==1,'guard retained behind gate')
    deny(paired,current.replace('faction=3','faction=1'),7,13,3,'ThreeSiegeOne')
    deny(paired,current.replace(target,target+'[MarshalFall] serial=2 hp=0 guard=0 loss=0 after=4s\n'))
    deny(paired,current.replace(target,target+'[MountedHit] tick=2 from=1 to=2 gap=1.1 part=Person hp=6.00 guard=0 horse=1\n'))
    for old,new in [(receipt,''),(receipt,receipt+receipt),(receipt,receipt+'[ArtStock] nation=Qi accepted=1 stored=3\n'),
                    ('victim=2','victim=1'),('victim=2','victim=3'),('victim=2 faction=3','victim=2 faction=0'),
                    ('Contact] serial=1','Contact] serial=2'),('riding=True','riding=False'),
                    ('count=1 stored=1','count=2 stored=1'),('officerLoss=2.375','officerLoss=0'),
                    ('before=16','before=17'),('after=13.625','after=13.5'),('after=13.625','after=16'),
                    ('before=16','before=NaN'),('before=16','before=1e999'),('after=13.625','after=-1'),
                    ('y=2.30','y=0.61'),('y=2.30','y=6'),('y=2.30','y=2.30 extra=1'),
                    ('serial=2 faction=3 gift','serial=7 faction=3 gift'),('officerLoss=0',''),
                    ('commander=True','commander=False')]:
        mutated=current.replace(old,new,1)
        check(mutated!=current,('stale contact fixture',old))
        deny(paired,mutated)
    deny(paired,current.replace(receipt,'').replace('[Combat]',receipt+'[Combat]'))
    # A second receipt for the same serial cannot restore health in between.
    repeated=current.replace('form=Reverse count=4','form=Reverse count=1').replace(
        '[MarshalArt] hit nation=0 serial=1 form=Reverse',receipt.replace('before=16 after=13.625','before=13.625 after=11.25')+
        '[MarshalArt] hit nation=0 serial=1 form=Reverse').replace('officerLoss=0\n[Combat]','officerLoss=2.375\n[Combat]')
    check(paired(repeated,3,10,4)['officer_hits']==2,'second officer hit missing')
    deny(paired,repeated.replace('before=13.625 after=11.25','before=14 after=11.625'),3,10,4)
    lethal=current.replace('before=16 after=13.625','before=2.375 after=0')
    deny(paired,lethal)
    collapse='[Dismount] serial=2 cause=rider hp=0.00 mount=3.80 blocked=0.00s misses=0\n'
    check(paired(lethal.replace('[Combat]',collapse+'[Combat]'))['officer_hits']==1,'confirmed defeat lost')
    deny(paired,lethal.replace('[Combat]',collapse.replace('cause=rider','cause=foot-defeat')+'[Combat]'))
    scales='soldierScale: 0.89\nriderTrim: 1\n'
    for sample in (current,foot_case,palace_case):
        report.officer_heights(paired(sample),scales,'cavalryScale: 1')
    deny(report.officer_heights,paired(current.replace('y=2.30','y=2.70')),scales,'cavalryScale: 1')
    # The three dispatches of a fixed exercise are not a gameplay cap. The
    # ledger remains exact for large combos, a fourth deposit and a missed attack.
    burst=moves.replace('nation=Qi accepted=1 stored=3','nation=Qi accepted=52 stored=54')
    for n in range(3):burst=burst.replace(f'stored={n} time=',f'stored={n+51} time=')
    combo=arts(burst)
    check(combo['received']['Qi']==54 and combo['batches']['Qi']==3 and combo['released']['Qi']==3
          and combo['remaining']['Qi']==51,'combo truncated or charged per target')
    more=burst.replace('[Combat]', '[ArtStock] nation=Qi accepted=2147483647 stored=2147483698\n'
                        '[ArtStock] nation=Qi accepted=2147483647 stored=4294967345\n[Combat]')
    check(arts(more,False)['remaining']['Qi']==4294967345,'32-bit overflow or per-match cap')
    deny(arts,more)  # additional dispatches are outside the fixed recorder's schedule
    for old,new in [('accepted=52','accepted=0'),('accepted=52','accepted=-1'),('stored=54','stored=3'),
                    ('stored=53','stored=54'),('stored=53','stored=52'),('stored=51','stored=-1')]:
        deny(arts,burst.replace(old,new))
    for old,new in [('time=7 ','time=6.999 '),('accepted=1 stored=1','accepted=2 stored=2'),
                    ('stored=3','stored=4'),('count=3','count=4'),('count=5','count=6'),('count=4','count=5'),
                    ('count=3','count=2'),('commander=True','commander=False'),('hit nation=0','hit nation=3'),
                    ('hit nation=0 serial=1','hit nation=0 serial=2'),('stored=0 time','stored=2 time'),
                    ('mounted=True','mounted=False'),('point=(1.9','point=(1000')]:
        deny(arts,moves.replace(old,new,1))
    # Only the full reel has a compulsory ending. Short camera checks and
    # archival files are not evidence of a complete 30 FPS soundtrack.
    beds=['0\tRiverMarch\t0.2','50\tBedStop\t0','50\tSiegeDrums\t0.2',
          '84\tBedStop\t0','84\tLastBanner\t0.2','121\tBedStop\t0']
    for terminal,other,n in [('StandFast','Seize',174),('Seize','StandFast',207)]:
        def mix(rows,tail=n,minimum=None):
            result={'standards':{}} if terminal=='Seize' else {}
            report.soundtrack(rows,121+tail,result,minimum)
            return result['soundtrack']
        track=beds+['121\t'+terminal+'\t0.68']
        check(mix(track)['finale']==terminal and mix(track)['finale_frames']==n,'wrong finale')
        deny(mix,beds)
        deny(mix,track,n-1)
        deny(mix,track,n,n+1)
        deny(mix,track+['122\tImpact\t0.3'])
        deny(mix,track+[track[-1]])
        deny(mix,beds+['121\t'+other+'\t0.68'],207)
        deny(mix,beds+['121\t'+terminal+'\t0'])
        deny(mix,beds[:-1]+[track[-1]])
        deny(mix,beds+['123\t'+terminal+'\t0.68'],n+2)
        deny(mix,['0\tBattle\t0.2']+track[1:])
    print(f'OK offline parser tests, all three siege outcomes and {failures} malformed samples rejected')

def battles(d):
    result = json.loads(run('battle_report.py',['--current']))
    reports = result['runs']
    check([r['mode'] for r in reports]==['DuelSiege','DualAlliance','ThreeSiegeOne','OneSiegeThree','FourSeals','DiplomacyWar'], 'drill count and order')
    totals=result['six_mode_totals']
    check(totals['shots'] and totals['mounted_hits'] and totals['clean_hits'] and
          totals['mounted_hits']==totals['horse_hits']+totals['rider_hits'] and
          totals['fallen_gift_commanders'] and totals['marshal_strikes']
          and totals['marshal_kills']==sum(r['melee_samples']['sweep_kills'] for r in reports)
          and totals['marshal_strikes']==totals['marshal_officer_hits']+sum(
              c['kills']>0 for r in reports for c in r['marshal_arts']['hits'])
          and (totals['marshal_officer_loss']>0)==(totals['marshal_officer_hits']>0)
          and totals['palace_officers']>0 and totals['palace_officers']+totals['palace_unfielded']==7 and
          totals['human_falls']+totals['horse_falls']==totals['bodies_retained']+totals['bodies_retired'] and
          totals['soldier_flashes']+totals['rider_flashes']>0,'missing battle evidence')
    mode = 'ThreeSiegeOne'
    log = d/(mode+'.log')
    text = (proof/log.name).read_text()
    gate = ''.join(re.findall(r'^\[Gate\].*\n', text, re.M))
    corruptions = [
        ('Ram deployed, remaining=0','Ram deployed, remaining=1'),
        ('Crossbar split','Other'),
        (r'(\[Combat\].* retained=)\d+',r'\g<1>10000000'),('Frame 1080x1440','Frame 1920x1080'),
        (r' retiredField=\d+',''),(r' cleanHits=\d+',''),(r'cleanHits=\d+','cleanHits=9999999'),
        (r'(\[Field\] area=3 name=)Sanyin',r'\g<1>Qinglan'),
        (r'\[Field\] area=4 name=Wangqi\n',''),
        (r'(\[Advance\].* crossing=)\d+',r'\g<1>0'),
        (r'(\[Pursuit\].* archerDeaths=)\d+',r'\g<1>9999999'),
        ('Last outside defender down','Clearing'),('gift=','unknown='),
        ('1080x1440','1080x14400'),(r'seconds=[\d.]+','seconds=0'),
        (r' hp=[1-9]\d*',' hp=-3'),(r'gift=.+? hp=','gift= hp='),
        (r'\[Exercise\] (?!mode=).*','[Exercise] 错误结算'),
        (r'peak=\d+','peak=3'), (r'width=[\d.]+','width=100'),
        (r'peakMarshal=\d+','peakMarshal=4'),(r' peakMarshal=\d+',''),
        (r'sweepKills=\d+','sweepKills=9999999'),(r' triple=\d+',''),
        (r'\[LastStand\] .*\n',''),(r'(\[LastStand\] .* onFlag=)\d+',r'\g<1>9999999'),
        (r'\[ArtStock\] .*\n',''),
    ]
    args=['--mode',mode,'--logs',d,'--current']
    for suffix in ('-cues.tsv','-record.json'):
        shutil.copy(proof/(mode+suffix),d)
    log.write_text(text)
    run('battle_report.py',args)
    for pattern, replacement in corruptions:
        bad = re.sub(pattern,replacement,text,count=1)
        check(bad!=text, ('missing fixture',pattern))
        log.write_text(bad)
        run('battle_report.py',args,2)
    log.write_text(re.sub(r'^\[Gate\].*\n','',text,flags=re.M)+gate)
    run('battle_report.py',args,2)
    log.write_text(text)
    run('battle_report.py',args)
    (d/(mode+'-cues.tsv')).write_text('0 Ram 1')
    check(len(run('battle_report.py',args,2,'Stale cues'))==0, 'stale audio accepted')
    # Work on local copies only. The gift schedule need not produce the same
    # cavalry and ward events in every mode, so choose a real example of each.
    for report in reports:
        for suffix in ('.log','-cues.tsv','-record.json'):
            shutil.copy(proof/(report['mode']+suffix),d)
    def corrupt(predicate, pattern, replacement):
        source=next((r for r in reports if predicate(r)), None)
        check(source,('missing event for regression',pattern))
        name=source['mode']
        path=d/(name+'.log')
        original=path.read_text()
        bad=re.sub(pattern,replacement,original,count=1,flags=re.M)
        check(bad!=original,('corruption failed',pattern))
        path.write_text(bad)
        run('battle_report.py',['--current','--mode',name,'--logs',d],2)
        path.write_text(original)
    arrival=lambda r:r.get('gift_nations')
    corrupt(arrival,r'(\[Marshal\] serial=)\d+',r'\g<1>9999999')
    corrupt(arrival,r'(\[Marshal\] serial=\d+ faction=)\d+',r'\g<1>7')
    corrupt(arrival,r'^\[Marshal\] serial=.*\n','')
    corrupt(arrival,r'^\[Marshal\] serial=\d+ faction=\d+',r'[Marshal] 齐攻 · 甲')
    shot=lambda r:r['archery']['released']
    duel=lambda r:r['mounted_duel']['hits']
    ward=lambda r:r['armour_wards']
    dead=lambda r:r['deaths']
    retired=lambda r:r['combat']['retiredField']
    court=lambda r:r.get('palace',{}).get('officers')
    corrupt(court,r'^\[Palace\] committed .*\n','')
    corrupt(court,r'(\[Palace\] fielded door=)\d',r'\g<1>4')
    corrupt(court,r'(^\[Palace\] fielded .*\n)',r'\g<1>\g<1>')
    corrupt(dead,r'(\[MarshalFall\] serial=\d+ hp=)[^ ]+',r'\g<1>1')
    corrupt(dead,r'(\[MarshalFall\].* guard=)[^ ]+',r'\g<1>-1')
    corrupt(dead,r'(\[MarshalFall\].* loss=)[^ ]+',r'\g<1>99999')
    corrupt(dead,r'(\[MarshalFall\] serial=)\d+',r'\g<1>999999')
    corrupt(retired,r'^\[RetireField\].*\n','')
    corrupt(retired,r'(\[RetireField\] stage=)\d+',r'\g<1>1')
    corrupt(lambda r:r['mode']=='ThreeSiegeOne',r'^\[Advance\] Arrived stage=3 .*\n','')
    corrupt(lambda r:r['mode']=='FourSeals',r'^\[Exercise\] (?!mode=).*','[Exercise] 三印台争夺结束！【甲】以 12 霸业分并列第一！')
    corrupt(lambda r:r['mode']=='OneSiegeThree',r'^\[Exercise\] (?!mode=).*','[Exercise] 进攻方【齐国、楚国、燕国】攻破王旗台，大获全胜！')
    corrupt(lambda r:r['mode']=='DuelSiege',r'^\[Exercise\] (?!mode=).*','[Exercise] 进攻方【燕国】攻破王旗台，大获全胜！')
    corrupt(lambda r:r['mode']=='FourSeals',r'^\[Combat\]',r'[Standard] seized 3 -> 0, present 1\n[Combat]')
    skill=lambda r:r['marshal_arts']['hits']
    corrupt(skill,r'(\[MarshalArt\] hit .* count=)\d+',r'\g<1>6')
    corrupt(skill,r'(\[MarshalArt\] hit .* form=)\w+',r'\g<1>Unknown')
    corrupt(skill,r'(\[MarshalArt\] hit .*) officerLoss=\S+$',r'\g<1>')
    corrupt(skill,r'(\[MarshalArt\] hit .* officerLoss=)\S+$',r'\g<1>-1')
    corrupt(skill,r'^\[MarshalArt\] hit .*\n','')
    if totals['marshal_officer_hits']:
        challenge=lambda r:r['marshal_arts']['officer_hits']
        corrupt(challenge,r'^\[OfficerContact\] .*\n','')
        corrupt(challenge,r'^(\[OfficerContact\] .*\n)',r'\g<1>\g<1>')
        corrupt(challenge,r'(\[OfficerContact\] serial=)\d+',r'\g<1>0')
        corrupt(challenge,r'(\[OfficerContact\] serial=(\d+) victim=)\d+',r'\g<1>\g<2>')
        corrupt(challenge,r'(\[OfficerContact\].* faction=)([0-3])',
                lambda m:m[1]+str((int(m[2])+1)%4))
        corrupt(challenge,r'(\[OfficerContact\].* riding=)(True|False)',
                lambda m:m[1]+('False' if m[2]=='True' else 'True'))
        corrupt(challenge,r'(\[OfficerContact\].* before=)\S+',r'\g<1>0')
        corrupt(challenge,r'(\[OfficerContact\].* after=)\S+',r'\g<1>999')
        corrupt(challenge,r'(\[OfficerContact\].* y=)\S+',r'\g<1>999')
        corrupt(challenge,r'(\[MarshalArt\] hit .* officerLoss=)(?!0$)\S+$',r'\g<1>0')
    if totals['captures']:
        captured=lambda r:'standards' in r
        corrupt(captured,r'(\[LastStand\].* waiting=)0',r'\g<1>1')
        corrupt(captured,r'(\[LastStand\].* defence=)0',r'\g<1>1')
        corrupt(captured,r'(\[LastStand\].* held=).*',r'\g<1>6.99')
        corrupt(captured,r'(\[Standard\].* present )\d+',r'\g<1>0')
        corrupt(captured,r'^\[Standard\] planted.*\n','')
    with_general=lambda r:r['entrances']>0
    if any('appearance' in report for report in reports):
        path=lambda r:r.get('route',{}).get('occupied_posts')
        corrupt(path,r'^\[ExerciseHold\] stage=3 lane=2 .*\n','')
        corrupt(path,r'(\[ExerciseHold\].*? held=)[\d.]+',r'\g<1>3.99')
        corrupt(path,r'(\[ExerciseHold\].*? defence=)0',r'\g<1>1')
        corrupt(path,r'(\[ExerciseHold\].*? owner=)\w+',r'\g<1>Unknown')
        corrupt(path,r'\[RamTeam\] crew=\d','[RamTeam] crew=-1')
        corrupt(path,r'(\[RamTeam\].*? outside=)0',r'\g<1>1')
        corrupt(path,r'^\[RamTeam\].*\n','')
        shown=lambda r:r.get('appearance',{}).get('infantry_drawn')
        viewed=lambda r:r.get('appearance',{}).get('riders_drawn')
        corrupt(shown,r'(\[UniformSlot\] .* source=)\w+',r'\g<1>'+('0'*64))
        corrupt(shown,r'\[UniformSlot\] nation=\d','[UniformSlot] nation=4')
        corrupt(shown,r'(\[InfantryDraw\] .* body=)\w+',r'\g<1>Blade_Imaginary')
        corrupt(shown,r'\[FieldArmy\] nations=\d+','[FieldArmy] nations=0')
        corrupt(viewed,r'(\[RiderDraw\] .* body=)\w+',r'\g<1>Marshal_Ghost_v01')
        corrupt(viewed,r'(\[RiderDraw\] .* nation=)\w+',r'\g<1>Unknown')
    else:
        corrupt(with_general,'body=Blade','body=Dummy')
    corrupt(with_general,'horse=WarhorseSeat','horse=Unknown')
    corrupt(with_general,'commander=True','commander=False')
    corrupt(with_general,r'\[Morale\] nation=\w+','[Morale] nation=Unknown')
    corrupt(with_general,r'\[Morale\](.*) now=[\d.]+',r'[Morale]\1 now=101.0')
    corrupt(with_general,r'recovery=[\d.]+','recovery=9.000')
    corrupt(with_general,r'inspiredActions=\d+','inspiredActions=0')
    corrupt(shot,r'minTarget=[\d.]+','minTarget=1.00')
    corrupt(shot,r'minHostile=[\d.]+','minHostile=1.00')
    corrupt(shot,r'safety=[\d.]+','safety=0.50')
    corrupt(shot,r'released=\d+','released=0')
    corrupt(shot,r'^\[Archery\].*\n','')
    corrupt(duel,r'^\[MountedHit\].*\n','')
    corrupt(duel,r'(\[MountedHit\].* part=)\w+',r'\g<1>Unknown')
    corrupt(duel,r'(\[MountedHit\].* horse=)\S+',r'\g<1>-1')
    corrupt(duel,r'(\[MountedHit\].*) horse=\S+',r'\g<1>')
    corrupt(duel,r'(\[MountedHit\] tick=\d+ from=(\d+) to=)\d+',r'\g<1>\g<2>')
    corrupt(ward,r'(\[ArmourWard\].* mask=)\d+',r'\g<1>0')
    corrupt(ward,r'(\[ArmourWard\].* frame=)\d+',r'\g<1>9999999')
    # Require evidence across the set, not in every recording.
    all_logs=['--logs',d,'--current']
    run('battle_report.py',all_logs)
    for reason,substitutions in [
        ('No mounted duel hits',[(r'^\[MountedHit\].*\n',''),(r'\[MountedDuel\] hits=\d+','[MountedDuel] hits=0')]),
        ('No armour flashes',[(r'soldiers=\d+ riders=\d+','soldiers=0 riders=0')]),
        ('No measured decisive hits',[(r'cleanHits=\d+','cleanHits=0')]),
    ]:
        for report in reports:
            path=d/(report['mode']+'.log')
            bad=(proof/path.name).read_text()
            for pattern,replacement in substitutions:
                bad=re.sub(pattern,replacement,bad,flags=re.M)
            path.write_text(bad)
        run('battle_report.py',all_logs,2,reason)
    print(f'OK six current recordings and {rejected} negative fixtures including palace officers, skills, field order, deaths, decisive hits, archery, mounted hits, armour flashes and stale audio')

if __name__=='__main__':
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument('--current',action='store_true',help='Current evidence is always mandatory.')
    p.add_argument('--logs',type=Path,default=proof)
    p.add_argument('--skill-root',type=Path,default=skill,help='Skill documentation for an isolated copy of these scripts')
    p.add_argument('--settings',type=Path)
    p.add_argument('--assembly',type=Path)
    options=p.parse_args()
    skill=options.skill_root.resolve()
    proof=options.logs.resolve()
    for key in ('settings','assembly'):
        path=getattr(options,key)
        if path:fingerprints.extend(['--'+key,path.resolve()])
    links()
    rules()
    with tempfile.TemporaryDirectory() as temp:
        review(Path(temp))
        battles(Path(temp))
