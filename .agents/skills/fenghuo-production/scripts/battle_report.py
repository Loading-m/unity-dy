"""Read existing game exercise logs, never launch or alter a match."""
import argparse
from collections import Counter
import hashlib
import json
import math
import re
import struct
import wave
from pathlib import Path

# The disposable recorder always starts the unmodified, fully joined fixture.
# Do not infer a country's side from the order of its gift events.
NATIONS = ('Qi','Chu','Yan','Zhao')
SIEGE = {'DuelSiege':((0,),(3,)), 'DualAlliance':((0,1),(2,3)),
         'ThreeSiegeOne':((0,1,2),(3,)), 'OneSiegeThree':((0,),(1,2,3))}
SEALS = ('FourSeals','DiplomacyWar')
MODES = tuple(SIEGE)+SEALS
ARCHIVE = ('DualAlliance','ThreeSiegeOne')+SEALS+('DragonEscort',)
AREAS = ('Qinglan','YunjinPass','Sanyin','Wangqi')
NUMBER = r'\d+(?:\.\d+)?(?:[Ee][+-]?\d+)?'
ART_LIMITS = {'Thrust':3,'Sweep':5,'Reverse':4}
COUNTER = re.compile(r'攻方兵力耗尽，45 秒内没有援军，防守方【(.+)】反击获胜！')

def require(ok, message):
    if not ok:
        raise ValueError(message)

def settlement(mode, result, current):
    def winners(text):
        names=text.split('、')
        require(all(re.fullmatch(r'[^\s【】、]+',n) for n in names)
                and len(names)==len(set(names))<=4,'Invalid or duplicate winners')
        return len(names)
    if mode in SIEGE:
        sides=re.fullmatch(r'进攻方【(.+)】攻破王旗台，大获全胜！',result)
        defenders=re.fullmatch(r'倒计时结束，王旗台屹立不倒！防守方【(.+)】守土告捷！',result)
        team=SIEGE[mode][0 if sides else 1]
        label=sides or defenders or COUNTER.fullmatch(result)
        require(label and winners(label[1])==len(team),'Unexpected siege settlement')
        if current:
            require(set(label[1].split('、'))=={'齐楚燕赵'[i]+'国' for i in team},
                    'Settlement includes an inactive or opposing nation')
        return 'attack' if sides else 'defence'
    if mode in SEALS:
        if not current and re.fullmatch(r'群雄逐鹿尘埃落定！【.+】以 \d+ 霸业分荣登榜首！',result):return
        end=re.fullmatch(r'三印台争夺结束！【(.+)】以 ([1-9]\d*) 霸业分(夺魁|并列第一)！',result)
    else:
        require(not current and mode=='DragonEscort','Unsupported current mode')
        if not current and re.fullmatch(r'(.+ 龙镖率先抵关夺魁！|龙镖竞渡终局！【.+】以 \d+ 里拔得头筹！)',result):return
        end=re.fullmatch(r'【(.+)】龙镖(率先抵关|同时抵关)，(夺魁|并列第一)！',result)
        if end:
            require((end[2]=='同时抵关')==(end[3]=='并列第一'),'Inconsistent escort finish')
        else:
            end=re.fullmatch(r'龙镖竞渡终局！【(.+)】以 ([1-9]\d{0,2}) 里(夺魁|并列第一)！',result)
    require(end and (winners(end[1])>1)==(end[3]=='并列第一'),'Wrong settlement or tie for '+mode)

def battlefield(s, out, current):
    """Historical logs may predate these counters. Parse all available evidence."""
    stats=out['combat']
    def rows(tag,fmt):
        lines=re.findall(r'^\['+tag+r'\](.*)$',s,re.M)
        result=[]
        for line in lines:
            match=re.fullmatch(' '+fmt,line)
            require(match,'Invalid '+tag+' event')
            result.append(match.groups())
        return result
    arch=rows('Archery',r'released=(\d+) average=(\d+\.\d+) minTarget=(\d+\.\d+) '
              r'minHostile=(\d+\.\d+) safety=(\d+\.\d+) retreatSteps=(\d+) drawAborts=(\d+)')
    if arch:
        require(len(arch)==1,'Ambiguous archery summary')
        released,avg,target,hostile,safety,retreats,aborts=arch[0]
        avg,target,hostile,safety=map(float,(avg,target,hostile,safety))
        require(int(released)==stats['shots'] and safety>0,'Shot count or bow safety mismatch')
        if stats['shots']:
            require(avg>=target>=safety and hostile>=safety,'Archers fired at unsafe distance')
        else:
            require(avg==target==hostile==0,'Distance without a shot')
        out['archery']=dict(released=int(released),average_m=avg,min_target_m=target,
                            min_hostile_m=hostile,safety_m=safety,retreat_steps=int(retreats),draw_aborts=int(aborts))
    duels=rows('MountedDuel',r'hits=(\d+) parries=(\d+) infantryHits=(\d+)')
    contacts=rows('MountedHit',r'tick=(\d+) from=([1-9]\d*) to=([1-9]\d*) gap=(\d+\.\d+)'
                  r'(?: part=(Horse|Person))? hp=(\d+\.\d+) guard=(\d+\.\d+)(?: horse=(\d+\.\d+))?')
    if duels or contacts:
        require(len(duels)==1,'Missing or ambiguous mounted duel summary')
        hits,parries,foot=map(int,duels[0])
        require(hits==len(contacts) and hits+foot<=stats['lanceHits'] and hits<=stats['mountedContacts']
                and parries<=stats['parries'],'Mounted contact totals disagree')
        parts=Counter()
        serials=set(re.findall(r'^\[MarshalBody\] .* serial=(\d+) ',s,re.M))
        guards=out.get('palace',{}).get('officers',{})
        serials.update(guards)
        prior=-1
        for tick,a,b,gap,part,hp,guard,horse in contacts:
            require(int(a)!=int(b) and 0<float(gap)<=9,'Invalid mounted pair or distance')
            require((part is None)==(horse is None) and (not current or part),'Missing mounted hit region or horse health')
            if current:
                require(int(tick)>=prior and a in serials and b in serials,
                        'Unknown rider or unordered duel')
                require(b not in guards or part=='Person' and float(horse)==0,'Horse hit on a foot guard')
                require(all(math.isfinite(float(x)) for x in (hp,guard,horse)), 'Invalid mounted health')
                prior=int(tick)
            if part: parts[part]+=1
        # The contacts counter counts hits on infantry. Lance hits on a rider
        # or horse live in mountedContacts; do not charge those to infantry too.
        # Marshal sweeps mark one lance contact per foot casualty, but do not
        # count as ordinary footLanceHits or mounted-vs-mounted contacts.
        art=out.get('melee_samples',{}).get('sweep_kills',0)
        require(foot+art+stats['arrowHits']+stats.get('cleanHits',0)<=stats['contacts'] and
                hits<=stats['lanceHits']-foot-art<=stats['mountedContacts'],'Invalid foot or rider contact totals')
        out['mounted_duel']=dict(hits=hits,parries=parries,infantry_hits=foot,regions=dict(parts))
    pursuit=rows('Pursuit',r'bladeHitsOnBow=(\d+) bladeKillsOnBow=(\d+) pikeKillsOnBow=(\d+) archerDeaths=(\d+)')
    if current or pursuit:
        require(len(pursuit)==1,'Missing or ambiguous pursuit summary')
        hits,kills,pikes,deaths=map(int,pursuit[0])
        require(kills<=hits<=stats['contacts'] and kills+pikes<=deaths<=stats['falls'],'Invalid archer pursuit totals')
        out['pursuit']=dict(blade_hits=hits,blade_kills=kills,pike_kills=pikes,archer_deaths=deaths)
    wards=rows('ArmourWard',r'target=(.*?) mask=(\d+) soldiers=(\d+) riders=(\d+) gift=(True|False) frame=(\d+)')
    out['armour_wards']=[]
    for target,mask,foot,horse,gift,frame in wards:
        require(1<=int(mask)<=15 and int(foot)<=1000,'Invalid ward faction or soldier count')
        if current and out['mode'] in SIEGE:
            require(any(int(mask)&sum(1<<n for n in army)==int(mask) for army in SIEGE[out['mode']]),
                    'Ward reached an inactive or opposing faction')
        out['armour_wards'].append(dict(target=target,mask=int(mask),soldiers=int(foot),
                                        riders=int(horse),gift=gift=='True',frame=int(frame)))

def route(text, out):
    """Use the exercise interval only. The idle field may load before it."""
    siege=out['mode'] in SIEGE
    expected=[1,2,3,4] if siege else [3]
    areas,arrivals,retired=[],[],[]
    last_tick=-1
    latest=0
    for tag,line in re.findall(r'^\[(Field|FieldSpread|Advance|RetireField|Gate)\] (.*)$',text,re.M):
        if tag=='Field':
            m=re.fullmatch(r'area=([1-4]) name=(\w+)',line)
            require(m and m[2]==AREAS[int(m[1])-1],'Wrong or unavailable environment')
            latest=int(m[1])
            areas.append(latest)
        elif tag=='Advance':
            m=re.fullmatch(r'Arrived stage=([2-4]) forward=(-?\d+\.\d+) crossing=([1-9]\d*) time=(\d+\.\d+)',line)
            require(m and int(m[1])==latest and math.isfinite(float(m[2])) and
                    float(m[4])>(arrivals[-1]['time_s'] if arrivals else 0),'Invalid or unordered march arrival')
            arrivals.append(dict(stage=latest,crossing=int(m[3]),forward_m=float(m[2]),time_s=float(m[4])))
        elif tag=='Gate':
            after=line.startswith(('Final stroke','Crossbar split'))
            require(siege and latest==(3 if after else 2),'Gate outside the gate sequence')
        elif tag=='FieldSpread':
            m=re.fullmatch(r'stage=([1-4]) tick=(\d+) active=(\d+) centre10=(\d+) width=([\d.]+) peak3m=(\d+) defenders=(\d+)',line)
            require(m and int(m[1])==latest and int(m[2])>last_tick,'Field sample in the wrong scene or tick')
            last_tick=int(m[2])
        else:
            m=re.fullmatch(r'stage=([2-4]) removed=([1-9]\d*) retained=(\d+)',line)
            require(m and siege and int(m[1])==latest and (not retired or retired[-1]['stage']<latest),
                    'Removal outside a scene change')
            retired.append(dict(stage=latest,removed=int(m[2]),retained=int(m[3])))
    require(areas==expected,'Missing, repeated or skipped field: '+str(areas))
    require([a['stage'] for a in arrivals]==expected[1:],'Missing or skipped march arrival')
    require(set(out.get('field_samples',{}))==set(expected),'Missing active field samples')
    require(sum(r['removed'] for r in retired)==out['combat']['retiredField'],'Unaccounted retired casualties')
    require(all(r['retained']<=out['combat']['falls']+out['combat']['mountedFalls']-
                sum(x['removed'] for x in retired[:i+1]) for i,r in enumerate(retired)),
            'Impossible remaining body count at scene exit')
    out['route']=dict(fields=[AREAS[i-1] for i in areas],arrivals=arrivals,retirements=retired)

def final_evidence(row, result, decision):
    """The fixed recorder ticks at up to 0.08 seconds. A label alone proves no victory."""
    stand=re.fullmatch(
        rf' outcome=(attack|defence) alive=(\d+) defence=(\d+) waiting=(\d+) onFlag=(\d+) held=({NUMBER})'
        rf' inbound=(\d+) waitForAid=({NUMBER}) elapsed=({NUMBER}) engaged=([01])',row)
    require(stand,'Missing or malformed final force, aid or contact evidence')
    require(stand[1]==decision,'Final stand contradicts the declared winner')
    alive,defence,waiting,present=map(int,stand.groups()[1:5])
    held,inbound,aid,elapsed,engaged=float(stand[6]),int(stand[7]),float(stand[8]),float(stand[9]),stand[10]=='1'
    require(0<elapsed<=105.081 and held<=min(elapsed,7.081) and aid<=min(elapsed,45.081)
            and present<=alive and (held==0 or present>0 and defence==waiting==0),
            'Invalid force or final battle clock')
    wiped=alive==inbound==0 and defence>0 and engaged
    require(aid==0 or wiped,'Aid countdown without a real engagement and a surviving defender')
    claim=alive>0 and present>0 and defence==waiting==0 and held>=7
    require(claim==(decision=='attack'),'Invalid capture conditions or premature flag change')
    if COUNTER.fullmatch(result):
        require(wiped and aid>=45 and not claim,'Counterattack without 45 seconds of complete attacker loss')
        reason='counterattack'
    elif not claim:
        require(elapsed>=105 and aid<45,'Defensive timeout before 105 seconds or after a counterattack')
        reason='timeout'
    else:
        reason='capture'
    return dict(outcome=decision,reason=reason,alive=alive,defence=defence,waiting=waiting,on_flag=present,
                held_s=held,inbound=inbound,wait_for_aid_s=aid,elapsed_s=elapsed,engaged=engaged)

def palace(text, out, decision):
    """One automatic foot general per configured defending country, independent of population."""
    mode=out['mode']
    rows=list(re.finditer(r'^\[(Palace|LastStand|Standard)\](.*)$',text,re.M))
    if mode not in SIEGE:
        require(not rows,'Palace or royal flag outside siege')
        return
    attackers,defenders=SIEGE[mode]
    court=[m for m in rows if m[1]=='Palace']
    last=[m for m in rows if m[1]=='LastStand']
    flag=[m for m in rows if m[1]=='Standard']
    count=len(defenders)
    expected={1:{1},2:{0,2},3:{0,1,2}}[count]
    require(len(last)==1 and len(court)<=2+2*count,'Missing final stand or extra palace guard')
    stand=final_evidence(last[0][2],out['outcome'],decision)
    alive,waiting=stand['alive'],stand['waiting']
    require(text.index('[Exercise] mode=')<last[0].start()<text.index('[Exercise] '+out['outcome']) and
            text.rfind('[Field] area=4 name=Wangqi',0,last[0].start())>=0,
            'Final stand outside the royal battlefield')
    # A wiped attacking force can end the exercise before reaching the palace.
    # A promised or descending officer counts as pending, never as fielded.
    early=decision=='defence' and alive==0
    require(court or early,'Missing palace guard commitment')
    exits={}
    if court:
        require(text.index('[Exercise] mode=')<court[0].start() and
                text.rfind('[Advance] Arrived stage=3 ',0,court[0].start())>=0 and
                court[-1].start()<min(last[0].start(),text.index('[Combat]')),
                'Court outside the approach to the palace')
        teams=re.fullmatch(r' committed left=(-1|[0-3]) centre=(-1|[0-3]) right=(-1|[0-3]) teams=([1-3])',court[0][2])
        require(teams and int(teams[4])==count,'Configuration and palace team count differ')
        exits={i:int(k) for i,k in enumerate(teams.groups()[:3]) if k!='-1'}
        require(set(exits)==expected and set(exits.values())==set(defenders),
                'Wrong door, repeated nation or guard outside defending coalition')
    if len(court)>1:
        require(court[1][2]==' attacking vanguard reached the courtyard',
                'Palace screen before the attacking vanguard arrived')
    opened,officers={},{}
    seats=set(re.findall(r'^\[MarshalBody\].* serial=(\d+) ',text,re.M))
    for line in court[2:]:
        require(text.rfind('[Field] area=4 name=Wangqi',0,line.start())>=0,'Palace guard before arrival')
        screen=re.fullmatch(rf' screen=([012]) serial=([1-9]\d*) (\S+) · 殿前主将 hp=({NUMBER}) guard=({NUMBER})',line[2])
        fielded=re.fullmatch(rf' fielded door=([012]) serial=([1-9]\d*) at=\((-?{NUMBER}), ({NUMBER})\)',line[2])
        require(screen or fielded,'Invalid palace officer event')
        door,who=int((screen or fielded)[1]),(screen or fielded)[2]
        if screen:
            require(door in exits and door not in opened and who not in seats and
                    all(o['serial']!=who for o in opened.values()) and
                    screen[3]=='齐楚燕赵'[exits[door]] and
                    all(0<float(x)<math.inf for x in screen.groups()[3:]),
                    'Invalid, duplicate or misassigned palace general')
            opened[door]=dict(serial=who,hp=float(screen[4]),guard=float(screen[5]))
        else:
            require(door in opened and opened[door]['serial']==who and who not in officers,
                    'Missing, repeated or swapped palace exit')
            x,z=map(float,fielded.groups()[2:])
            require(abs(x-(-5.72,1.88,5.72)[door])<.02 and abs(z-94.32)<.02,
                    'Officer did not descend to the expected palace approach')
            officers[who]=dict(nation=exits[door],door=door,hp=opened[door]['hp'],
                               guard=opened[door]['guard'],at=(x,z))
    unfielded=count-len(officers)
    require(not unfielded or early and (not court or waiting>=unfielded),
            'A configured defender is missing its palace general or landing')
    out['palace']=dict(officers=officers,defenders=list(defenders),unfielded=unfielded,arrived=len(court)>1)
    out['last_stand']=stand
    if decision=='defence':
        require(not flag,'The defending flag must remain on a defensive victory')
        return
    require(len(flag)==2 and last[0].start()<flag[0].start()<text.index('[Exercise] '+out['outcome'])<flag[1].start()
            and flag[1][2]==' planted, salute complete','Missing, premature or repeated flag ceremony')
    ceremony=re.fullmatch(r' seized ([0-3]) -> ([0-3]), present (\d+)',flag[0][2])
    require(ceremony and int(ceremony[1]) in defenders and int(ceremony[2]) in attackers
            and int(ceremony[3])==sum(1<<i for i in attackers),'Incorrect victor, defeated flag or ally mask')
    out['standards']=dict(deposed=int(ceremony[1]),primary=int(ceremony[2]),raised=list(attackers))

def casualties(text, end, out):
    # A rider may survive a horse, get up, and die later while on foot.
    # Landing removes life directly. A separate fall entry proves when the
    # body actually enters the field list. A finishing pose can outlive Report.
    commanders=set(re.findall(r'^\[MarshalBody\] .* serial=(\d+) horse=\w+ commander=True$',text,re.M))
    guards=out.get('palace',{}).get('officers',{})
    commanders.update(guards)
    require(not out['deaths'],'Obsolete death evidence, record current dismounts')
    falls=set()
    incidents={}
    landed={}
    during=0
    foot=0
    contacts=set()
    transitions=list(re.finditer(r'^\[(Dismount|MarshalFall)\] serial=([1-9]\d*) (.*)$',text,re.M))
    require(len(transitions)==len(re.findall(r'^\[(?:Dismount|MarshalFall)\]',text,re.M)),
            'Malformed commander transition')
    for line in transitions:
        tag,who,data=line.groups()
        require(who in commanders and who not in falls,'Unknown or already fallen commander')
        if who in guards:
            require(text.rfind(f"[Palace] fielded door={guards[who]['door']} serial={who} ",0,line.start())>=0,
                    'Palace guard engaged before reaching the field')
        if tag=='MarshalFall':
            m=re.fullmatch(rf'hp=({NUMBER}) guard=({NUMBER}) loss=({NUMBER}) after=({NUMBER})s',data)
            require(m and who in landed,'Unconfirmed marshal fall')
            hp,guard,loss,age=map(float,m.groups())
            require(hp==0 and 0<age<math.inf and guard<math.inf and
                    landed[who][1]==0 and abs(landed[who][0]-loss)<=.00501,
                    'Marshal fell before life depletion or with inconsistent landing damage')
            require(guard==0 or (loss>0 and incidents[who][0]=='mount'),
                    'Guard present without a lethal landing')
            falls.add(who)
            if line.start()<end:during+=1
        elif data.startswith('cause='):
            m=re.fullmatch(rf'cause=(rider|reach|mount|foot-defeat) hp=({NUMBER}) mount=({NUMBER}) blocked=({NUMBER})s misses=(\d+)',data)
            require(m,'Invalid dismount cause')
            reason,hp,mount=m[1],float(m[2]),float(m[3])
            if who in guards:require(reason=='foot-defeat' and mount==0,'Foot guard treated as a rider')
            require((reason!='mount' or mount==0) and (reason not in ('rider','foot-defeat') or hp==0),
                    'Dismount before lethal contact')
            incidents[who]=(reason,hp)
            landed.pop(who,None)
        elif data.startswith('landed'):
            m=re.fullmatch(rf'landed loss=({NUMBER}) hp=({NUMBER})',data)
            require(m and who in incidents and who not in landed,'Unpaired or duplicate landing')
            loss,hp=map(float,m.groups())
            reason,before=incidents[who]
            require((loss==0 or reason=='mount') and abs(before-loss-hp)<.0151,
                    'Invalid fall damage')
            landed[who]=(loss,hp)
        elif data.startswith('fighting on foot'):
            m=re.fullmatch(rf'fighting on foot hp=({NUMBER})/({NUMBER}) guard=({NUMBER})',data)
            require(m and who in incidents and float(m[1])<=float(m[2]) and
                    (incidents[who][0]=='reach' or who in landed and landed[who][1]==float(m[1])),
                    'Unconfirmed return to foot combat')
            foot+=1
        else:
            require(re.fullmatch(rf'first foot contact hp={NUMBER}',data) and who not in contacts
                    and (who in incidents or who in guards),
                    'Unknown dismount evidence')
            contacts.add(who)
    require(during<=out['combat']['falls'],'Commander casualties exceed human deaths')
    # Direct defeat is unambiguous. A landing shown rounded to 0.00 HP can
    # still stand back up, so never infer an extra casualty from its rounding.
    require(all(who in falls for who,(reason,_) in incidents.items() if reason in ('rider','foot-defeat')),
            'Defeated commander missing from casualty list')
    if guards:
        out['palace']['fallen']=len(falls.intersection(guards))
        if 'standards' in out:
            require(all(0<=text.find(f'[MarshalFall] serial={who} ')<text.index('[LastStand]')
                        for who in guards),'Victory before all palace officers fell')
    out.update(deaths=len(falls),on_foot=foot,post_report_deaths=len(falls)-during,
               fallen_gift_commanders=len(falls.difference(guards)))

def single(value):
    """Unity logs the round-trip representation of System.Single."""
    try:
        result=struct.unpack('<f',struct.pack('<f',float(value)))[0]
    except (OverflowError,struct.error) as exc:
        raise ValueError('Officer measurement outside single precision') from exc
    require(math.isfinite(result) and (result or not re.search('[1-9]',re.split('[Ee]',str(value))[0])),
            'Invalid or underflowing officer measurement')
    return result

def marshal_arts(text, out, scheduled=False, *, current=False):
    """A wind-up can be interrupted. Only a matching, successful hit spends a charge."""
    mode=out['mode']
    stock=[0]*4
    ready=[0.]*4
    actors={}
    health={}
    bodies={}
    travelling=set()
    behind=set()
    ramming=False
    defeated={}
    contact=None
    arriving=None
    received=Counter()
    batches=Counter()
    spent=Counter()
    casts=[]
    pending=None
    attempts=0
    previous=0
    vector=rf'\((-?{NUMBER}), (-?{NUMBER}), (-?{NUMBER})\)'
    def active(who):
        return (who in actors and actors[who][1] is not None and who not in travelling
                and who not in behind and health.get(who,0)>0)
    def observed_hp(who,value):
        # Ordinary contacts and dismounts are printed to two places. A
        # displayed 0.00 does not prove depletion, but does bound the next hit.
        if current and who in health:
            require(value<=health[who]+.00501,'Commander health increased between contacts')
            health[who]=min(health[who],value+.00501)
    events=r'^\[(MarshalBody|Marshal|Palace|Dismount|MarshalFall|ArtStock|MarshalArt|OfficerContact|MountedHit|Sortie|Gate|Field)\](.*)$'
    for line in re.finditer(events,text,re.M):
        tag,data=line.groups()
        if contact is not None:
            require(tag=='MarshalArt' and data.startswith(' hit '),'Officer contact has no matching strike')
        if tag in ('Gate','Field'):
            if data.startswith(' Ram deployed'):ramming=True
            if data.startswith((' area=3 ',' Final stroke')):
                ramming=False
                behind.clear()
            if tag=='Field' and current:pending=None
            continue
        if tag=='Sortie':
            if not current:continue
            start=re.match(r' area=[1-4] nation=([0-3]) mounted=([1-9]\d*) ',data)
            clear=re.match(r' clear mounted=([1-9]\d*) ',data)
            if start:
                require(bodies.get(start[2])==int(start[1]) and start[2] not in travelling,
                        'Unknown or duplicated mounted departure')
                travelling.add(start[2])
            elif clear:
                require(clear[1] in travelling,'Mounted arrival without departure')
                travelling.remove(clear[1])
            else:require('mounted=' not in data,'Invalid mounted route')
            continue
        if tag=='MountedHit':
            sample=re.search(r' to=(\d+) .* hp=('+NUMBER+r') ',data)
            if sample:observed_hp(sample[1],float(sample[2]))
            continue
        if tag=='MarshalBody':
            seat=re.fullmatch(r' seated=(?:MarshalSeat|Rider) faction=([0-3]) serial=([1-9]\d*) horse=WarhorseSeat commander=(True|False)',data)
            if seat:
                require(seat[2] not in bodies and seat[2] not in actors,'Repeated rider serial')
                bodies[seat[2]]=int(seat[1])
                if seat[3]=='False':continue
                arriving=seat[2]
                actors[arriving]=(int(seat[1]),True)
                if current and ramming and mode in SIEGE and int(seat[1]) in SIEGE[mode][1]:
                    behind.add(arriving)
            continue
        if tag=='Marshal':
            # BindHorse logs the serial just before the officer entrance.
            hp=re.search(rf' hp=({NUMBER}) guard={NUMBER}$',data)
            if current or data.startswith(' serial='):
                tag_id=re.match(r' serial=([1-9]\d*) faction=([0-3]) gift=',data)
                require(tag_id and tag_id[1]==arriving and actors[arriving]==(int(tag_id[2]),True),
                        'Commander serial or faction disagrees with the saddle')
            if arriving and hp:
                health[arriving]=single(hp[1])
                arriving=None
            continue
        if tag=='Palace':
            field=re.match(r' fielded door=\d serial=(\d+) ',data)
            if field:
                require(field[1] not in bodies and field[1] not in actors,'Repeated palace serial')
                guard=out['palace']['officers'][field[1]]
                actors[field[1]]=(guard['nation'],False)
                health[field[1]]=guard['hp']
            continue
        if tag in ('Dismount','MarshalFall'):
            person=re.fullmatch(r' serial=(\d+) (.*)',data)
            require(person and person[1] in actors,'Unregistered commander in transition')
            who,action=person.groups()
            sample=re.search(r' hp=('+NUMBER+r')(?:/| |$)',action)
            if sample:observed_hp(who,float(sample[1]))
            if current and who in defeated and action.startswith('cause='):
                require(action.startswith('cause='+defeated[who]+' '),'Officer defeat posture disagrees with contact')
                del defeated[who]
            if action.startswith('cause=') or tag=='MarshalFall':
                actors[who]=(actors[who][0],None)
                if pending and pending[1]==who:pending=None
            elif action.startswith('fighting on foot'):
                actors[who]=(actors[who][0],False)
            continue
        require(text.index('[Exercise] mode=')<line.start()<text.index('[Combat]'),
                'Skill outside the scheduled exercise')
        if tag=='OfficerContact':
            match=re.fullmatch(r' serial=([1-9]\d*) victim=([1-9]\d*) faction=([0-3]) riding=(True|False) '
                               rf'before=({NUMBER}) after=({NUMBER}) y=({NUMBER})',data)
            require(match and pending,'Invalid or unprepared officer contact')
            nation,who,form,mounted=pending
            victim,team,riding=match[2],int(match[3]),match[4]=='True'
            require(match[1]==who and victim!=who and team!=nation and active(who) and active(victim)
                    and actors[victim]==(team,riding),'Wrong actor, victim, faction, posture or field status')
            if mode in SIEGE:
                attack,defence=SIEGE[mode]
                require(nation in attack and team in defence or nation in defence and team in attack,
                        'Officer contact across allied or inactive nations')
            before,after,y=map(single,match.groups()[4:])
            require(0<=after<before<=health[victim] and y>.63,'Invalid officer health or contact height')
            contact=dict(victim=int(victim),nation=NATIONS[team],riding=riding,before=before,after=after,y=y)
            continue
        if tag=='ArtStock':
            deposit=re.fullmatch(r' nation=(Qi|Chu|Yan|Zhao) accepted=([1-9]\d*) stored=([1-9]\d*)',data)
            require(deposit,'Missing or nonpositive marshal deposit')
            nation=NATIONS.index(deposit[1])
            added,total=map(int,deposit.groups()[1:])
            require(total==stock[nation]+added,'Incorrect marshal balance after a gift')
            received[nation]+=added
            batches[nation]+=1
            stock[nation]=total
            continue
        start=re.fullmatch(r' begin nation=(Qi|Chu|Yan|Zhao) serial=(\d+) form=(\w+) mounted=(True|False)',data)
        if start:
            nation,who,form,mounted=NATIONS.index(start[1]),start[2],start[3],start[4]=='True'
            require(form in ART_LIMITS and stock[nation]>0 and actors.get(who)==(nation,mounted)
                    and (not current or active(who)),
                    'Unfunded skill or incorrect commander, form or mount')
            pending=(nation,who,form,mounted)
            attempts+=1
            continue
        hit=re.fullmatch(rf' hit nation=([0-3]) serial=(\d+) form=(\w+) count=([1-5]) stored=(0|[1-9]\d*) '
                         rf'time=({NUMBER}) from={vector} point={vector}(?: officerLoss=({NUMBER}))?',data)
        require(hit and pending,'Unknown, repeated or unprepared marshal strike')
        nation,who,form,mounted=pending
        require((int(hit[1]),hit[2],hit[3])==pending[:3] and actors.get(who)==(nation,mounted),
                'Strike does not belong to the active commander')
        count,left,when=int(hit[4]),int(hit[5]),float(hit[6])
        require(count<=ART_LIMITS[form] and left==stock[nation]-1,'Invalid technique cap or stock spent')
        require(previous<=when<math.inf and when+.0001>=ready[nation],'Skill cooldown or clock violated')
        coords=list(map(float,hit.groups()[6:12]))
        require(0<math.dist(coords[:3],coords[3:])<16.1,'Invalid weapon endpoints')
        require(hit[13] is not None or not current,'Missing officerLoss on a current marshal strike')
        loss=single(hit[13] or 0)
        if contact is not None:
            require(count==1 and loss>0 and single(contact['before']-contact['after'])==loss,
                    'Officer receipt disagrees with affected count or actual loss')
            # World y follows the luminous edge. The endpoint log is rounded
            # to centimetres. The mounted upper bound uses the Inspector scale
            # limits; the exact calibrated scale is checked in current_capture.
            low=min(coords[1],coords[4])-.63
            high=max(coords[1],coords[4])
            up=.70*(1.15*.87/.89*1.04*3) if contact['riding'] else .32
            require(low-.0051<=contact['y']<=high+up+.0051,'Officer contact outside the weapon height')
            contact['edge_high']=high
            victim=str(contact['victim'])
            health[victim]=contact['after']
            if not health[victim]:defeated[victim]='rider' if contact['riding'] else 'foot-defeat'
        elif loss:
            # Pre-contact archives identify only the attacker and loss. They
            # remain readable, but can never certify a current recording.
            require(not current,'Missing officer contact for a positive loss')
            opponents=set(range(4))-{nation}
            if mode in SIEGE:
                attack,defence=SIEGE[mode]
                opponents=set(defence if nation in attack else attack)
            targets=[t for t,(team,seat) in actors.items() if team in opponents and seat is not None]
            require(count==1 and targets,'Officer challenge requires one opposing commander in play')
            if all(t in health for t in targets):
                require(any(loss<=health.get(t,0)+.0001 for t in targets),
                        'Officer loss exceeds the available commander health')
        previous=when
        ready[nation]=when+6
        stock[nation]=left
        spent[nation]+=1
        casts.append(dict(nation=NATIONS[nation],serial=int(who),mounted=mounted,form=form,
                          kills=0 if loss else count,officer_loss=loss,time_s=when))
        if contact is not None:casts[-1]['officer_contact']=contact
        contact=None
        pending=None
    require(contact is None,'Orphan officer contact')
    require(not current or not defeated,'Missing transition after an officer depleted all health')
    # Timeline checks apply only to the fixed reel. Its three scripted dispatches
    # count batches, never the number of charges in a combo or the stock limit.
    if scheduled and mode in SIEGE:
        attack,defence=SIEGE[mode]
        require(len(batches)==2 and all(sum(batches[n] for n in side)==3 for side in (attack,defence)),
                'Missing or repeated dispatch in the scripted siege')
    elif scheduled:
        require(all(batches[n]<=3 and any(team==n for team,_ in actors.values()) for n in batches),
                'Unexpected dispatch in a scripted seal match')
    require(all(stock[n]+spent[n]==received[n] for n in range(len(NATIONS))),
            'National skill deposits and successful casts do not reconcile')
    kills=sum(c['kills'] for c in casts)
    require(kills==out['melee_samples']['sweep_kills'],'Skill hits do not reconcile with ground casualties')
    officer_hits=sum(c['officer_loss']>0 for c in casts)
    if officer_hits and (current or 'combat' in out):
        # An officer challenge enters lanceHits and mountedContacts, never
        # sweepKills or MountedDuel.hits. Stray lances can add other contacts.
        duel=out.get('mounted_duel')
        require(duel and 'combat' in out,'Missing combat evidence for officer challenges')
        combined=duel['hits']+officer_hits
        require(combined<=out['combat']['mountedContacts'] and
                combined+duel['infantry_hits']+kills<=out['combat']['lanceHits'],
                'Officer challenges exceed reported lance contacts')
    out['marshal_arts']=dict(received={NATIONS[n]:v for n,v in received.items()},
                             batches={NATIONS[n]:v for n,v in batches.items()},
                             released={NATIONS[n]:spent[n] for n in received},
                             officer_hits=officer_hits,officer_loss=math.fsum(c['officer_loss'] for c in casts),
                             attempts=attempts,hits=casts,kills=kills,remaining=dict(zip(NATIONS,stock)))

def inspect(path, mode, require_retirement=False):
    s=path.read_text(errors='replace')
    require(not re.search(r'Exception:|Shader error|^ERROR:|^\[Field\] Missing |^\[Warhorse\] Failed ',s,re.M),'Runtime error')
    require(re.findall(r'^\[Portrait\] Frame (.*)$',s,re.M)==['1080x1440'],'No portrait evidence')
    start=re.findall(rf'^\[Exercise\] mode=(\w+) seed=(\d+) gifts=(\d+) seconds=({NUMBER})$',s,re.M)
    require(len(start)==1 and start[0][0]==mode,'Wrong mode or ambiguous run')
    _,seed,gifts,seconds=start[0]
    require(0<float(seconds)<math.inf and int(gifts)>0, 'Empty or zero-duration gift fixture')
    ends=re.findall(r'^\[Exercise\] (?!mode=)(.+)$',s,re.M)
    combat=re.findall(r'^\[Combat\] (.+)$',s,re.M)
    require(len(ends)==len(combat)==1 and s.index('[Combat]')<s.index('[Exercise] '+ends[0]),'No complete settlement')
    lo=s.index('[Exercise] mode=')
    hi=s.index('[Combat]')
    require(lo<hi and all(lo<m.start()<hi for m in re.finditer(
            r'^\[(?:Gate|Marshal|Archery|MountedDuel|MountedHit|ArmourWard)\]',s,re.M)),
            'Battle events out of order')
    result=ends[0]
    values=re.findall(r'(?:^| )(\w+)=(\d+)(?= |$)',combat[0])
    stats={k:int(v) for k,v in values}
    require(len(values)==len(stats)==len(combat[0].split()),'Malformed or duplicate combat counters')
    if require_retirement:
        required='swings contacts parries shots arrowHits lanceHits falls mountedContacts mountedFalls retained retiredField cleanHits'
        missing=sorted(set(required.split())-set(stats))
        require(not missing,'Outdated or incomplete [Combat] summary. Re-record, missing '+', '.join(missing))
        require(stats['cleanHits']<=stats['falls'] and stats['cleanHits']<=stats['swings'],'Invalid decisive hit count')
    decision=settlement(mode,result,require_retirement)
    if require_retirement or 'retiredField' in stats:
        require(stats['retained'] + stats['retiredField'] == stats['falls'] + stats['mountedFalls'],
                'A fallen unit is neither in the field nor retired after leaving it')
    require(stats['arrowHits']<=stats['shots'],'An arrow counted more than one hit')
    require(stats['arrowHits']+stats['lanceHits']+stats.get('cleanHits',0)<=stats['contacts']+stats['mountedContacts'],
            'Unexpected contact counters')
    appearances=re.findall(r'^\[Marshal\] (?!Down )(.+)$',s,re.M)
    for a in appearances:
        m=re.fullmatch(rf'.+ gift=\S.* hp=({NUMBER}) guard=({NUMBER})',a)
        require(m and 0<float(m[1])<math.inf and float(m[2])<math.inf,'Invalid marshal entrance or missing gift')
    deaths=re.findall(r'^\[Marshal\] Down (.+)$',s,re.M)
    require(all(re.fullmatch(r'.+ hp=0 guard=0 after=\d+(\.\d+)?s',line) for line in deaths),'Marshal death before depletion')
    out=dict(mode=mode,seed=int(seed),simulated_gifts=int(gifts),timeline_seconds=float(seconds),
             entrances=len(appearances),deaths=len(deaths),combat=stats,outcome=ends[0])
    # New clients identify a marshal by the bound rider, never by nickname.
    # Only older recordings carry the previous nation-and-title format.
    typed = require_retirement or any(a.startswith('serial=') for a in appearances)
    if typed:
        bodies=re.findall(r'^\[MarshalBody\] seated=MarshalSeat faction=([0-3]) serial=([1-9]\d*) horse=WarhorseSeat commander=True$',s,re.M)
        require(len(bodies)==len(appearances) and len({serial for nation,serial in bodies})==len(bodies),
                'A gifted commander is missing or duplicated')
        nations=set()
        for (nation,serial),entry in zip(bodies,appearances):
            require(entry.startswith(f'serial={serial} faction={nation} gift='),
                    'Commander must match the preceding mounted body and faction')
            nations.add(int(nation))
        out['gift_nations']=[NATIONS[i] for i in sorted(nations)]
    if mode in SIEGE:
        if typed:
            attack,defend=map(set,SIEGE[mode])
            require(nations.issubset(attack|defend) and nations&attack and nations&defend,
                    'Need both gift factions in this drill')
        else:
            require(all(any(side+' · ' in a for a in appearances) for side in ('攻','守')),'Need both gift factions in this drill')
        gate=re.findall(r'^\[Gate\] (.+)$',s,re.M)
        deploy=[i for i,g in enumerate(gate) if g.startswith('Ram deployed')]
        require(len(deploy)==1,'Need exactly one deployment in this siege fixture')
        i=deploy[0]
        require(i>0 and all(g.startswith('Last outside defender down') for g in gate[:i]),'Premature ram or missing clearance')
        def clock(g):
            m=re.search(r'remaining=0 time=(\d+(?:\.\d+)?)$',g)
            require(m is not None,'Defenders remained or timestamp missing')
            return float(m[1])
        cleared,ram=clock(gate[i-1]),clock(gate[i])
        require(ram-cleared>=1.04,'Clearance shorter than SiegeGate 1.15s hold, allowing for timestamp rounding')
        hits=gate[i+1:-2]
        require(len(hits)>=2 and all(h.startswith('Ram hit') for h in hits)
                and gate[-2].startswith('Final stroke') and gate[-1].startswith('Crossbar split'),
                'Missing repeated impacts or final crossbar sequence')
        last=-1
        for hit in hits+[gate[-1]]:
            event=re.fullmatch(r'(Ram hit|Crossbar split) t=(\d+\.?\d*) HP=(\d+\.?\d*)( shared=true)?',hit)
            require(event and 0<=float(event[3])<=1,'Bad impact sequence or gate health')
            elapsed=float(event[2])-last
            if event[4]:
                require(event[1]=='Crossbar split' and 0<=elapsed<=.760001 and float(event[3])==0,
                        'Shared crossbar break lacks its final impact')
            else:require(elapsed>0,'Gate impacts out of order')
            last=float(event[2])
        out['gate']={'cleared_s':cleared,'ram_s':ram,'hits_before_final':len(hits)}
    if '[Engagements]' in s:
        summary=re.findall(r'^\[Engagements\] (.*)$',s,re.M)
        require(len(summary)==1,'Ambiguous engagement summary')
        values=dict(re.findall(r'(\w+)=([\d.]+)m?(?=\s|$)',summary[0]))
        peak=int(values['peak'])
        one,two=int(values['singleSamples']),int(values['doubleSamples'])
        require(1<=peak<=2 and one+two>0 and (not two or peak==2),'More than two melee assignments or no samples')
        if require_retirement:
            require(len(values)==len(summary[0].split()),'Malformed or duplicate engagement counters')
            marshal,triple,kills=map(int,(values['peakMarshal'],values['triple'],values['sweepKills']))
            require(0<=marshal<=3 and (marshal==3)==(triple>0),'More than three on a marshal or incorrect triple samples')
            require(kills+stats['cleanHits']<=stats['falls'],'More lethal strikes than fallen soldiers')
            gap,cap=float(values['nearestUnrelatedCapped']),float(values['spacingCap'])
            require(0<=gap<=cap<math.inf and cap>0,'Impossible measured spacing')
        out['melee_samples']=dict(peak=peak,single=one,double=two,
                single_pct=round(100*one/(one+two),1),
                avoid_foot=int(values['footAvoids']),avoid_horse=int(values['horseAvoids']))
        if require_retirement:
            out['melee_samples'].update(nearest_unrelated_capped_m=gap,spacing_cap_m=cap,
                                        peak_marshal=marshal,triple=triple,sweep_kills=kills)
        elif 'sweepKills' in values:out['melee_samples']['sweep_kills']=int(values['sweepKills'])
        stages={}
        for row in re.findall(r'^\[FieldSpread\] (.*)$',s[lo:hi] if require_retirement else s,re.M):
            v=dict(re.findall(r'(\w+)=([\d.]+)(?=\s|$)',row))
            st=int(v['stage'])
            active,centre,near=map(int,(v['active'],v['centre10'],v['peak3m']))
            width=float(v['width'])
            require(st in (1,2,3,4) and 0<=centre<=active and 1<=near<=active and
                    0<=width<=(30.01 if st<3 else 52.01),'Invalid width or crowd sample')
            group=stages.setdefault(st,dict(samples=0,width_max_m=0,peak_near_3m=0,centres=0,live=0))
            group['samples']+=1
            group['width_max_m']=max(width,group['width_max_m'])
            group['peak_near_3m']=max(near,group['peak_near_3m'])
            group['centres']+=centre
            group['live']+=active
        for group in stages.values():
            group['centre_10m_pct']=round(100*group.pop('centres')/group.pop('live'),1)
        out['field_samples']=stages
    if require_retirement:
        require('melee_samples' in out,'Missing [Engagements] measurements')
        palace(s,out,decision)
    elif mode in SIEGE and (COUNTER.fullmatch(result) or re.search(r'^\[LastStand\].* inbound=',s,re.M)):
        # Old summaries remain readable, but no archive may claim a new
        # counterattack without its same-field contact and timer evidence.
        palace(s,out,decision)
    battlefield(s,out,require_retirement)
    if require_retirement:
        route(s[lo:hi],out)
        casualties(s,hi,out)
        marshal_arts(s,out,scheduled=True,current=True)
    return out

def national_lineup(text,record,resources,events,seats):
    """Catalogue assignment and first actual draw are different facts.
    Only check the stock exercises here. A live game need not field all roles."""
    directory=resources/'Siege'/'FieldArmy'
    require((directory/'Roster.txt').read_text().strip()=='FourArmies-v1','Unknown army format')
    mode=record['mode']
    active=set(sum(SIEGE[mode],())) if mode in SIEGE else set(range(4))
    expected_mask=sum(1<<n for n in active)
    def batch(n,r):
        profession=('Blade','Pike','Bow','Marshal')[r]
        suffix='' if n==(1,2,0,3)[r] else '_'+NATIONS[n]
        return profession+suffix+'_v01'
    # Verify the source fingerprint against the FBX in the same Unity project,
    # not against a name copied out of the captured log.
    kits={}
    seen_sources={}
    orders=events('UniformSlot',r'nation=([0-3]) role=([0-2]) body=(\w+) verts=(\d+) frames=(\d+) source=([0-9a-f]{64})')
    roster=events('FieldArmy',r'nations=(\d+) entered=(\d+) removed=(\d+) readyMs=('+NUMBER+r')')
    require(orders and roster,'No active national roster')
    slots=[]
    previous=0
    for row in roster:
        mask,incoming,retired=map(int,row.groups()[:3])
        require(0<=mask<16 and incoming==mask&~previous and retired==previous&~mask
                and math.isfinite(float(row[4])),'Invalid change of uniforms')
        slots.extend((n,r) for n in range(4) if incoming&(1<<n) for r in range(3))
        previous=mask
    require(len(orders)==len(slots) and any(int(row[1])==expected_mask for row in roster),
            'Missing active countries or unexpected roster size')
    for row,slot in zip(orders,slots):
        n,r=slot
        require((int(row[1]),int(row[2]))==slot and row[3]==batch(n,r) and int(row[4])>=1000 and int(row[5])==34,
                'Infantry body disagrees with country or role')
        key=NATIONS[n]+'_'+('Blade','Pike','Bow')[r]
        if slot not in kits:
            deployed=resources.parent/'Art'/'NationalArmy'/key
            model=deployed/(('Blade','Pike','Bow')[r]+'.fbx')
            sha=hashlib.sha256(model.read_bytes()).hexdigest()
            props=(directory/(key+'.asset')).read_text().splitlines()
            require(sha not in seen_sources and '  bodyHash: '+sha in props and '  batch: '+row[3] in props and
                    '  nation: '+str(n) in props and '  role: '+str(r) in props,'Wrong project infantry identity')
            kits[slot]=sha
            seen_sources[sha]=slot
        require(kits[slot]==row[6],'Stale infantry FBX')
    foot=events('InfantryDraw',r'nation=([0-3]) role=([0-2]) body=(\w+) actors=([1-9]\d*)')
    visible={}
    for m in foot:
        n,r=int(m[1]),int(m[2])
        require(n in active and (n,r) in kits and batch(n,r)==m[3],'Drawn soldier does not belong to that nation')
        visible.setdefault(NATIONS[n],set()).add(m[3])
    require(set(visible)=={NATIONS[n] for n in active},'An active army never reached the field')
    # A gifted commander binds once before the entrance event. After dismount
    # the same serial can appear on foot. Palace officers never occupy saddles.
    officers=record.get('palace',{}).get('officers',{})
    mounted={s[2]:(int(s[1]),s[3]=='True') for s in seats}
    for s in seats:
        require(s.string.startswith('seated='+('MarshalSeat' if s[3]=='True' else 'Rider')+' '),'Incorrect mounted class')
    samples=events('RiderDraw',r'seated=(\w+) faction=([0-3]) serial=([1-9]\d*) horse=(\w+) commander=(True|False) nation=(\w+) role=(cavalry|escort|marshal|palace) body=(\w+) mesh=(.+) vertexCount=([1-9]\d*) pose=(mounted|foot)')
    observed=set()
    for row in samples:
        rig,num,serial,horse,command,country,role,outfit,mesh,vertices,pose=row.groups()
        n=int(num)
        general=role in ('marshal','palace')
        require(n in active and country==NATIONS[n] and (command=='True')==general and
                rig==('MarshalSeat' if general else 'Rider') and int(vertices)>1000 and
                outfit==('MarshalSeat' if general and n==3 else batch(n,3 if general else 1)),
                'Wrong national costume at draw time')
        if role=='palace':
            require(horse=='none' and pose=='foot' and serial in officers and int(officers[serial]['nation'])==n,
                    'Incorrect palace costume, country or pose')
        else:
            require(mounted.get(serial)==(n,general) and (pose=='foot' or horse=='WarhorseSeat'),
                    'Visible rider was never bound')
        require((n,role,pose) not in observed,'Repeated rider sample')
        observed.add((n,role,pose))
    if seats:
        require(any(r!='palace' for _,r,_ in observed),'No visible riders')
    if officers:
        require({int(o['nation']) for o in officers.values()}=={n for n,r,_ in observed if r=='palace'},
                'Missing palace model evidence')
    record['appearance']={'infantry_drawn':{n:sorted(r) for n,r in visible.items()},
                         'riders_drawn':[dict(nation=NATIONS[n],role=r,pose=p) for n,r,p in sorted(observed)],
                         'load_ms':[float(r[4]) for r in roster]}
    return {n:sorted(r) for n,r in visible.items()}


def active_roster(text,settings,record,resources):
    """Check the six scripted drills, including the nation receiving each rally."""
    def events(name,fmt):
        lines=re.findall(r'^\['+name+r'\] (.*)$',text,re.M)
        result=[re.fullmatch(fmt,l) for l in lines]
        require(all(result),'Malformed '+name+' log')
        return result
    seats=events('MarshalBody',r'seated=(?:MarshalSeat|Rider) faction=([0-3]) serial=([1-9]\d*) horse=WarhorseSeat commander=(True|False)')
    require((resources/'Siege/FieldArmy/Roster.txt').is_file(),'Current capture requires the four-nation roster')
    bodies=national_lineup(text,record,resources,events,seats)
    require(len(set(r[2] for r in seats))==len(seats),'Duplicate rider')
    if record['mode'] in SIEGE:
        attack,defence=SIEGE[record['mode']]
        require(all(int(r[1]) in attack+defence for r in seats),'Inactive rider in a siege exercise')
    commanders=Counter(NATIONS[int(r[1])] for r in seats if r[3]=='True')
    require(sum(commanders.values())==record['entrances'],'Incorrect number of seated commanders')
    rallies=events('Morale',r'nation=(\w+) before=([\d.]+) now=([\d.]+) recovery=([\d.]+)')
    require(Counter(r[1] for r in rallies)==commanders,'Rallies and commanders differ by faction')
    bonus=re.search(r'^\s*moraleRecovery:\s*([\d.]+)\s*$',settings,re.M)
    require(bonus and float(bonus[1])>=0,'Missing moraleRecovery setting')
    for r in rallies:
        before,now,speed=map(float,r.groups()[1:])
        require(0<=before<now<=100,'Invalid morale increase')
        require(abs(1+now/100*float(bonus[1])-speed)<.00051,'Incorrect recovery rate')
    recap=events('Rally',r'inspiredActions=(\d+)')
    require(len(recap)==1 and (not commanders or int(recap[0][1])>0),'Missing rally actions')
    record['roster']={'infantry':bodies,'commanders_by_nation':dict(commanders),
                      'escorts':len(seats)-record['entrances'],'inspired_actions':int(recap[0][1])}

def finale_frames(clip):
    # WAV lengths are measured in samples. Always round up for 30 FPS output.
    try:
        with wave.open(str(clip),'rb') as wav:
            samples,rate=wav.getnframes(),wav.getframerate()
            require(samples>0 and rate>0,'Empty finale '+clip.name)
            return (samples*30+rate-1)//rate
    except (wave.Error,EOFError) as exc:
        raise ValueError('Invalid finale '+clip.name) from exc

def soundtrack(lines,length,record,minimum=None):
    """Validate the recorder's three continuous scene beds and two-channel handover."""
    order=('RiverMarch','SiegeDrums','LastBanner')
    beds=[]
    stops=[]
    last=-1
    ending='Seize' if 'standards' in record else 'StandFast'
    # Current sources last 6.820 and 5.780 s. Flag choreography needs 6.9 s.
    needed=max(minimum or 0,207 if ending=='Seize' else 174)
    finale=None
    active=False
    for cue in lines:
        m=re.fullmatch(rf'(\d+)\t([A-Za-z][A-Za-z0-9_]*)\t({NUMBER})',cue)
        require(m and last<=int(m[1])<length and math.isfinite(float(m[3])),
                'Invalid or unsynchronised audio cue')
        last,key,gain=int(m[1]),m[2],float(m[3])
        require(finale is None,'Another sound interrupted the final cue')
        if key=='BedStop':
            require(gain==0 and active and last>beds[-1]['start'],'Invalid background stop marker')
            beds[-1]['end']=last
            stops.append(last)
            active=False
        elif key in order:
            require(gain>0 and len(beds)<len(order) and key==order[len(beds)],
                    'Out of order, repeated or silent stage bed')
            if active:
                require(last>beds[-1]['start'],'Empty stage bed')
                beds[-1]['end']=last
            else:
                # Full reels have no interactive pauses. Allow a short handoff
                # or startup delay, without prescribing any scene's duration.
                require(last-(stops[-1] if stops else 0)<=10,'Gap before scene bed')
            beds.append(dict(key=key,start=last,gain=gain))
            active=True
        elif key=='Battle':
            raise ValueError('Legacy one-shot bed in current recording')
        elif key in ('Seize','StandFast'):
            require(key==ending and not active and stops and stops[-1]==last and gain>0,
                    'Unexpected, muted or unsynchronised ending, expected '+ending)
            require(length-last>=needed,f'Truncated {ending}, need {needed} frames')
            finale=last
    require(len(beds)==len(order) and not active and stops,'Missing scene bed or final BedStop')
    # The longest outro is the 6.9 s capture plus 3 s of settlement. Leave
    # generous margin, but reject a token third bed cut off mid-battle.
    require(length-stops[-1]<=12*30,'Background stopped long before settlement')
    require(finale is not None,'Missing final cue '+ending)
    if 'standards' in record:
        record['standards']['cue_frame']=finale
    record['soundtrack']=dict(beds=beds,stop_frames=stops,finale=ending,
                              finale_frame=finale,finale_frames=length-finale)

def officer_heights(arts,settings,catalog):
    """Check measured heights against the body and luminous edge in MarshalSweep."""
    def scalar(text,name):
        m=re.search(rf'^\s*{name}:\s*({NUMBER})\s*$',text,re.M)
        require(m and 0<float(m[1])<math.inf,'Invalid scale '+name)
        return float(m[1])
    scale=(scalar(settings,'soldierScale')*(.87/.89)*min(1.04,max(.96,scalar(settings,'riderTrim')))
           *max(.2,scalar(catalog,'cavalryScale')))
    for cast in arts['hits']:
        target=cast.get('officer_contact')
        if not target:continue
        y=target['y']
        if target['riding']:
            require(y<=target['edge_high']+.70*scale+.0051,'Strike too high above the mounted target')
        else:
            require(.63+.15*scale-.0001<=y<=.63+1.90*scale+.0001,
                    'Strike outside the dismounted body')

def occupied_posts(text,record):
    """Check real field holds and each ram contact, independent of the authored exercise."""
    mode=record["mode"]
    require('[ExerciseStop]' not in text, 'Short defensive episode is not a full route')
    rows=list(re.finditer(r'^\[(ExerciseHold|RamTeam)\] (.*)$',text,re.M))
    if mode not in SIEGE:
        require(not rows,"Competitive camp points cannot count as a breach")
        return
    subjects,forces={},[]
    countries={NATIONS[id] for id in SIEGE[mode][0]}
    start=text.index('[Exercise] mode=')
    gate=text.index('[Field] area=2 ',start)
    crew=text.index('[Gate] Ram deployed, remaining=0 ',gate)
    court=text.index('[Field] area=3 ',crew)
    march=text.index('[Advance] Arrived stage=3 ',court)
    final=text.index('[Field] area=4 ',march)
    first=text.index('[Field] area=1 ',start)
    for row in rows:
        if row[1]=='ExerciseHold':
            h=re.fullmatch(rf'stage=([13]) lane=([123]) held=({NUMBER}) attack=([1-9]\d*) defence=0 owner=(\w+)',row[2])
            require(h and 4<=float(h[3])<math.inf and h[5] in countries,'Unheld, contested or wrong-side capture')
            stage,lane=int(h[1]),int(h[2])
            bounds=(first,gate) if stage==1 else (march,final)
            require(bounds[0]<row.start()<bounds[1],"Out-of-order occupied post")
            require((stage,lane) not in subjects,'Same camp occupied twice')
            subjects[(stage,lane)]={'stage':stage,'lane':lane,'attack':int(h[4]),'owner':h[5],'held':float(h[3])}
        else:
            m=re.fullmatch(r'crew=([0-3]) present=([0-3]) outside=0',row[2])
            require(m and m[1]==m[2] and NATIONS[int(m[1])] in countries,'Ram contact without a living allied crew')
            require(crew<row.start()<court and text[row.end():].startswith('\n[Gate] Ram hit '),'Ram evidence detached from contact')
            forces.append(NATIONS[int(m[1])])
    require(set(subjects)=={(1,1),(3,1),(3,2),(3,3)},'Missing the ferry or a camp before the next march')
    require(len(forces)==record['gate']['hits_before_final']>=2,'Not every ram impact was staffed')
    record['gate']['carriers']=forces
    record['route']['occupied_posts']=list(subjects.values())


def current_capture(args,mode,record):
    """Require the same Unity assembly, Inspector asset and cue sheet as the latest run."""
    def digest(path):
        return hashlib.sha256(path.read_bytes()).hexdigest()
    d=json.loads((args.logs/(mode+'-record.json')).read_text())
    settings=args.settings.read_text()
    run=(args.logs/(mode+'.log')).read_text()
    active_roster(run,settings,record,args.settings.parent)
    occupied_posts(run,record)
    if record['marshal_arts']['officer_hits']:
        catalog=args.settings.parent/'Siege'/'ExternalModelCatalog.asset'
        officer_heights(record['marshal_arts'],settings,catalog.read_text())
    require(d['mode']==mode and d['seed']==record['seed'] and d['speed']==2 and
            type(d['captured_frames'])==int and d['captured_frames']>=round(record['timeline_seconds']*15),
            'Short, mislabelled or wrong-speed recording')
    require(record.get('field_samples') and record.get('melee_samples'),'Missing field data')
    require('archery' in record and 'mounted_duel' in record,'Missing archery or mounted duel measurements')
    match=re.search(r'^\s*bowSafety:\s*(\d+(?:\.\d+)?)\s*$',args.settings.read_text(),re.M)
    require(match and 3<=float(match[1])<=6 and abs(float(match[1])-record['archery']['safety_m'])<=.005001,
            'Shot safety differs from Inspector bowSafety')
    spacing=re.search(r'^\s*duelSpacing:\s*(\d+(?:\.\d+)?)\s*$',args.settings.read_text(),re.M)
    require(spacing and abs(float(spacing[1])-record['melee_samples']['spacing_cap_m'])<=.005001,
            'Spacing differs from Inspector duelSpacing')
    require(all(w['frame']<d['captured_frames'] for w in record['armour_wards']),'Ward outside captured frames')
    for key,path in [('settings_source',args.settings),('assembly',args.assembly),
                     ('cues',args.logs/(mode+'-cues.tsv'))]:
        require(d[key+'_sha256']==digest(path),'Stale '+key)
    ending='Seize' if 'standards' in record else 'StandFast'
    clip=args.settings.parent/'Audio'/(ending+'.wav')
    soundtrack((args.logs/(mode+'-cues.tsv')).read_text().splitlines(),d['captured_frames'],record,finale_frames(clip))
    record['frames']=d['captured_frames']

def main():
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument('--logs',type=Path,default=Path('Build/Verification'))
    p.add_argument('--settings',type=Path,default=Path('Game/Assets/Resources/BattleSettings.asset'))
    p.add_argument('--mode',choices=MODES+('DragonEscort',),action='append',
                   help='Select one or more drills. DragonEscort is read-only archival evidence.')
    p.add_argument('--current',action='store_true',help='Check recordings, fingerprints, route, roster, officer skills, final stand and casualties. All six current drills are required for combined totals.')
    p.add_argument('--assembly',type=Path,default=Path('Build/Fenghuo.app/Contents/Resources/Data/Managed/Assembly-CSharp.dll'))
    args=p.parse_args()
    reports=[]
    if args.current and 'DragonEscort' in (args.mode or []):p.error('DragonEscort is archival only')
    archived=not args.current and (args.logs/'DragonEscort.log').is_file() and not any(
        (args.logs/(name+'.log')).exists() for name in ('DuelSiege','OneSiegeThree'))
    for m in dict.fromkeys(args.mode or (ARCHIVE if archived else MODES)):
        try:
            record=inspect(args.logs/(m+'.log'),m,args.current)
            if args.current: current_capture(args,m,record)
            reports.append(record)
        except (KeyError,OSError,ValueError,TypeError,OverflowError) as exc: p.error(f'{m}: {exc}')
    result={'scope':('current recorded short fixtures only; not proof of live balance or FPS'
                     if args.current else 'historical logs only; not proof of the current build'),
            'body_retention':'matched to field exits and final roster' if args.current else 'historical sample; current retention not certified','runs':reports}
    if args.current and len(reports)==len(MODES):
        wards=[w for r in reports for w in r['armour_wards']]
        # Samples are draws at each effect's trigger frame, not unique recipients.
        totals=dict(shots=sum(r['archery']['released'] for r in reports),
                    commanders=sum(r['entrances'] for r in reports),
                    commander_deaths=sum(r['deaths'] for r in reports),
                    fallen_gift_commanders=sum(r['fallen_gift_commanders'] for r in reports),
                    palace_officers=sum(len(r.get('palace',{}).get('officers',{})) for r in reports),
                    palace_unfielded=sum(r.get('palace',{}).get('unfielded',0) for r in reports),
                    captures=sum('standards' in r for r in reports),
                    counterattacks=sum(r.get('last_stand',{}).get('reason')=='counterattack' for r in reports),
                    defensive_timeouts=sum(r.get('last_stand',{}).get('reason')=='timeout' for r in reports),
                    marshal_strikes=sum(len(r['marshal_arts']['hits']) for r in reports),
                    marshal_kills=sum(r['marshal_arts']['kills'] for r in reports),
                    marshal_officer_hits=sum(r['marshal_arts']['officer_hits'] for r in reports),
                    marshal_officer_loss=math.fsum(r['marshal_arts']['officer_loss'] for r in reports),
                    clean_hits=sum(r['combat']['cleanHits'] for r in reports),
                    human_falls=sum(r['combat']['falls'] for r in reports),
                    horse_falls=sum(r['combat']['mountedFalls'] for r in reports),
                    bodies_retained=sum(r['combat']['retained'] for r in reports),
                    bodies_retired=sum(r['combat']['retiredField'] for r in reports),
                    archer_deaths=sum(r['pursuit']['archer_deaths'] for r in reports),
                    inspired_actions=sum(r['roster']['inspired_actions'] for r in reports),
                    mounted_hits=sum(r['mounted_duel']['hits'] for r in reports),
                    horse_hits=sum(r['mounted_duel']['regions'].get('Horse',0) for r in reports),
                    rider_hits=sum(r['mounted_duel']['regions'].get('Person',0) for r in reports),
                    ward_events=len(wards),soldier_flashes=sum(w['soldiers'] for w in wards),
                    rider_flashes=sum(w['riders'] for w in wards))
        if not totals['shots']: p.error('No measured arrow releases in six modes')
        if not totals['clean_hits']: p.error('No measured decisive hits in six modes')
        if not totals['fallen_gift_commanders']: p.error('No confirmed fallen gift commanders in six modes')
        if not totals['mounted_hits']: p.error('No mounted duel hits in six modes')
        if totals['mounted_hits']!=totals['horse_hits']+totals['rider_hits']:p.error('Unattributed mounted duel hits')
        if not totals['soldier_flashes']+totals['rider_flashes']: p.error('No armour flashes in six modes')
        if not totals['marshal_strikes']:p.error('No confirmed marshal strikes in six modes')
        if not totals['palace_officers'] or totals['palace_officers']+totals['palace_unfielded']!=sum(len(d) for _,d in SIEGE.values()):
            p.error('Missing or surplus palace officers')
        result['six_mode_totals']=totals
    print(json.dumps(result,ensure_ascii=False,indent=2))

if __name__=='__main__':
    main()
