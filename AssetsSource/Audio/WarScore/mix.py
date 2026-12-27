"""Render the two-channel battle mix sources from private, unmodified Sound WAVs.
Run with Python 3.11, numpy, scipy, soundfile, pyloudnorm. Input DAT files are private.
The player never loads the source folder. The recipe creates no synthesised notes.
"""
from pathlib import Path
import argparse, json, math, os, re, uuid
import numpy as np, soundfile as sf, pyloudnorm as pyln
from scipy import signal
base=Path(__file__).resolve().parent
parser=argparse.ArgumentParser()
parser.add_argument('--dest',type=Path,default=base.parents[2]/'Game/Assets/Resources/Audio')
parser.add_argument('--mode',default='all',choices=['bed','event','all'])
args=parser.parse_args()
target=args.dest
rate=48000
def at(t):return int(round(t*rate))
def db(v):return 10**(v/20)
def dbfs(x):return 20*np.log10(max(x,1e-9))
def peak(x):return np.max(np.abs(x))
def loud(x):
    if len(x)<rate*.401:x=np.pad(x,((0,at(.41)-len(x)),(0,0)))
    return pyln.Meter(rate).integrated_loudness(x)
def load(name):
    p=base/(name+'.wav')
    if not p.exists():p=target/p.name
    x,sr=sf.read(p,always_2d=True)
    assert sr==rate and x.shape[1]==2
    return x
def band(x,lo,hi):
    return signal.sosfilt(signal.butter(2,[lo,hi],btype='bandpass',fs=rate,output='sos'),x,axis=0)
def fade(x,t_in=.005,t_out=.06):
    left,right=min(len(x),at(t_in)),min(len(x),at(t_out))
    if left:x[:left]*=np.linspace(0.,1.,left)[:,None]
    if right:x[-right:]*=np.linspace(1.,0.,right)[:,None]
    return x
def newclip(name,x,mix,dbpeak=-2.1,loop=False):
    # All masters 16-bit PCM. Use the measured true peak including reconstruction overshoot.
    x=x*db(mix-loud(x))
    tp=max(peak(signal.resample_poly(x[i:i+rate],4,1,axis=0)) for i in range(0,len(x),rate))
    x*=min(1,db(dbpeak)/max(tp,.0001))
    file=target/(name+'.wav')
    sf.write(file,x,rate,subtype='PCM_16')
    meta=file.with_suffix('.wav.meta')
    if not meta.exists():
        data=(target/'Battle.wav.meta').read_text()
        data=re.sub(r'guid: [a-f0-9]{32}', 'guid: '+uuid.uuid4().hex,data)
        # CompressedInMemory Vorbis for music, PCM for short action cues.
        data=data.replace('loadType: 0','loadType: '+('1' if loop else '0'))
        data=data.replace('compressionFormat: 1','compressionFormat: '+('1' if loop else '0'))
        data=data.replace('  3D: 1','  3D: 0').replace('quality: 1','quality: 0.83')
        meta.write_text(data)
    print('%-16s %7.3fs %5.1f LUFS  %5.1f dBFS'%(name,len(x)/rate,loud(x),dbfs(peak(x))),flush=True)
def seam(x,pre,period,cross):
    # The last part of this loop blends the original lead-in with the last bar.
    # The last sample before the wrap is exactly the source sample before frame 0.
    a,p,c=at(pre),at(period),at(cross)
    assert a>=c and a+p<len(x) and c<p
    out=x[a:a+p].copy()
    f=np.linspace(0,1,c)[:,None]
    out[-c:]=np.cos(.5*np.pi*f)*out[-c:]+np.sin(.5*np.pi*f)*x[a-c:a]
    return out
# The first scored candidates have been rejected. Keep them in private source
# only. The runtime gets location sound with military signals, never a song.
def beds():
    river=seam(band(load('RiverOutpost'),83,4500),15,42,3.35)
    air=seam(band(load('RiverOutpost'),105,4150),9.4,50,3.6)
    horizon=seam(band(load('DustAndRanks'),99,2800),15,54,4)
    move=seam(band(load('FarRanks'),94,2450),18,35,2.76)
    battle=band(load('BronzeFront'),112,3280)
    # Leave isolated yells out. A distant wash of shields and footfalls.
    # Use different passes and offsets so repeated calls don't form a pulse.
    bodies=seam(battle,5.48,11.33,2.43)
    tail=seam(band(battle,120,1250),23.23,16.85,2.72)
    hoof=band(load('Gallop'),64,2090)
    command=band(load('CommandDrum'),40,2100)
    signals=band(load('FieldSignals'),145,3100)
    def layer(a,off,seconds,goal,speed=1,flip=False):
        start=at(off)%len(a)
        tiled=np.tile(a,(math.ceil((seconds*rate*speed+start+24)/len(a))+1,1))
        x=tiled[start:start+int(round(seconds*rate*speed))]
        if speed!=1:x=signal.resample_poly(x,100,round(100*speed),axis=0)
        x=x[:at(seconds)]
        if flip:x=x[:,::-1]
        x=x*db(goal-loud(x))
        # A single nearby twig, harness or shield clack must not occupy
        # the peak headroom of the entire distant crowd.
        ceiling=db(goal+10.5)
        return ceiling*np.tanh(x/ceiling)
    def spot(mix,a,x0,x1,offset,gain,speed=1,pan=0,f=.12):
        x=a[at(x0):at(x1)].copy()
        if speed!=1:x=signal.resample_poly(x,100,round(speed*100),axis=0)
        x=fade(x,f,min(len(x)/rate*.32,.68))
        weight=np.array([min(1,1-pan),min(1,1+pan)])
        x=x*(db(gain)/max(peak(x),1e-5))*weight
        pos=at(offset)
        assert pos+len(x)<=len(mix)
        mix[pos:pos+len(x)]+=x
    # The quiet outpost is genuinely empty; even far-off fighting starts only
    # once the battle is underway. A short, soft leather creak breaks the wind.
    room=layer(river,7,71,-24)+layer(air,10,71,-28,1.04,True)
    spot(room,load('RiverOutpost'),3.61,6.45,21.4,-28,.78,.36)
    spot(room,load('HorseBreath'),.29,1.63,47.1,-25,.79,-.41)
    newclip('WaitingCamp',seam(room,5,65,4),-24.3,-6.5,True)
    for n,(name,period) in enumerate([('RiverMarch',89),('SiegeDrums',86),('LastBanner',81)]):
        length=period+6
        bed=layer(horizon,[3,27,51][n],length,-26,[.97,.91,.87][n])
        bed+=layer(air if n else river,[8,4,17][n],length,[-23,-28,-30][n],1.0,n==2)
        bed+=layer(move,[12,26,20][n],length,-28,.87,True)
        # Roll the upper-mid clatter in a few broad, non-synchronous waves.
        # Diffuse the individual shouts into overlapping, decorrelated crowds.
        timeline=np.arange(at(length))/rate
        swell=np.interp(timeline,np.linspace(0,length,10),[
              [-10,-5,0,-7,-2,-4,-4,-9,-2,-10],
              [-2,-5,-10,0,-5,0,-6,-4,-2,-2],
              [-3,-2,-8,-4,-1,0,-10,-2,-3,-3]][n])
        for j,(part,speed) in enumerate([(bodies,.86),(tail,.81),(bodies,1.03),(tail,.95)]):
            x=layer(part,n*5.2+j*3.06,length,-30+n*1.3,speed,j%2)
            # The original shield strike is a foreground recording. Recede
            # isolated strikes before mixing; otherwise one hit sets the gain
            # of an entire minute on the battlements.
            x=.093*np.tanh(x/.093)
            x*=np.array([.64,1] if j%2 else [1,.68])
            bed+=x*db((swell if j<2 else np.roll(swell,at(5+n)))[:,None])
        # Discrete distant drum signals and wheeling horses are deliberately
        # sparse. The close, decisive impacts remain in the live foreground.
        for j,when in enumerate([[18.6,53.3],[16.8,43,72.5],[9.6,31.4,63.2]][n]):
            moment=[(.06,2.39),(5.18,7.64),(9.79,12.24),(14.39,16.97)][(n+j)%4]
            spot(bed,command,*moment,when,-15.3+j*.44,.71+j*.04,-.20 if j%2 else .19,.037)
        for j,when in enumerate([[9.8,41.1,69.6],[22.8,59.0],[13.4,46.3,72]][n]):
            spot(bed,hoof,1.43,4.3,when,-21.4+j*.37,.92-.06*j,.4 if j%2==0 else -.5,.56)
        if n:spot(bed,signals,2.196,3.49,57 if n==2 else 34.7,-22.8,.75,-.3,.032)
        out=seam(bed,5,period,4.7)
        newclip(name,out,[-21.6,-21.3,-21.0][n],-5.1,True)


# Each foreground effect is pre-mixed into a single short one-shot. Tuple fields
# are the source name, source in/out, onset, relative peak (dB) and speed.
def cue(key,goal,*parts):
    items=[]
    for name,start,end,offset,level,*speed in parts:
        x=load(name)[at(start):at(end)].copy()
        speed=round((speed or [1])[0]*1000)
        if speed!=1000:x=signal.resample_poly(x,1000,speed,axis=0)
        x=band(x,55,11900)
        x=fade(x,min(.003,start+.0008),min(.14,len(x)/rate*.25))*db(level)/max(peak(x),.0001)
        items.append((at(offset),x))
    out=np.zeros((max(i+len(x) for i,x in items),2))
    for i,x in items:out[i:i+len(x)]+=x
    newclip(key,fade(out,.0015,.078),goal)
def events():
    h='Vanguard';g='GateFoley';d='CommandCalls';f='FallFoley';m='FieldSignals'
    strike=(h,9,9.62,0,0)
    shouts=(d,8.005,8.82,.58,-5,.91)
    bell=(m,2.18,3.46,0,0,.88)
    clasp=(m,.025,.73,0,-2)
    sword=(m,6.58,7.07,0,-1)
    run=('Gallop',2.39,4.37,.08,-5)
    east=(h,.006,2.99,.065,-4,.91)
    # Distinct beginnings and ride-ins; avoid the shrill top of the old horse cue.
    cue('RedMarshal',-16.3,strike,(h,9.4,11.67,.43,-1),(h,.01,2.37,.06,-4,.78),
        ('Gallop',1.7,4.34,.42,-6),(d,8,8.9,1.81,-5,.90))
    cue('WhiteMarshal',-16.3,(d,12,12.52,.02,-1),('HorseBreath',.32,1.43,.12,-3),('Whinny',.174,1.98,.36,-13,.70),
        ('Gallop',1.61,4.34,.23,-4),(h,13.63,15.9,.89,-6,1.1))
    cue('CourtArmy',-16.9,(g,4,5.39,0,-3),(h,.016,2.51,.18,-4,.87),
        (d,12,13.9,.27,-2),(d,8.01,8.87,1.21,-4,.87))
    cue('Muster',-17.4,(h,9,11.55,0,0,1.14), (d,8,8.86,1.55,-5,.96))
    cue('March',-18.0,('CommandDrum',.057,2.45,0,0,.76),
        (h,9.01,10.18,.89,-5,.95), ('BronzeFront',3.81,6.11,1.19,-9,.84),
        ('Gallop',1.58,3.72,.92,-11,.89))
    cue('Entry',-21.0,(m,.021,.561,.01,-5),('Banner',.364,1.15,.06,0))
    cue('Order',-20.5,clasp,(m,2.189,2.95,.093,-8,1.15))
    cue('Streak',-18.5,(m,4.39,5.42,0,0,.88),(m,2.188,3.35,.45,-3,1.23))
    cue('Power',-18.6,(h,9,9.38,0,-1,.84),(m,6.58,7.12,.06,-2,.72))
    cue('Learn',-18.4,bell,(m,2.184,3.38,.18,-3,1.32),(d,12,12.46,0,-5))
    cue('Body',-21.7,(f,.553,1.12,.014,0),(m,6.58,7.05,.102,-13,.81))
    cue('Foot',-21.2,(f,3.125,3.793,0,0,.96))
    cue('MountDown',-19.3,(f,9.112,9.72,0,0,.75),(f,6.22,6.73,.22,-5,.85))
    cue('MarshalDown',-16.9,(f,6.017,6.94,0,-1,.79),(d,12,14.41,.058,-2,.90),
        ('Banner',.364,.95,.13,-6,.78))
    cue('Turn',-22.0,(f,12.015,12.45,.018,0,1.15),(f,.55,.98,.19,-4,.9))
    cue('Clash2',-20.4,(m,6.576,6.99,.005,0,.79),('Clash',.01,.55,.018,-7,.74))
    cue('ArrowLoose',-21.1,(m,8.805,9.26,0,0),('Volley',.01,.35,.029,-2,1.08))
    cue('Impact',-22.1,(m,6.57,6.93,.024,-4,1.24),(f,3.135,3.59,0,0,1.26))
    cue('Boulder',-17.8,(g,4,4.947,.014,0,1.25),(f,6.115,6.86,.094,-2,1.29))
    cue('Timber',-17.8,(g,4,6.028,.02,0,1.11))
    cue('HoldTaken',-17.8,(f,12.002,12.94,0,-3),shouts,(d,12,12.83,.041,-1))
    cue('BridgeTaken',-17.4,(h,9,10.99,.01,0,1.39),(f,12.002,12.94,.244,-2),
        (h,13.6,15.6,.63,-5))
    cue('Call',-18.8,(m,.024,.74,0,-1,.85),bell)
    cue('StandFast',-16.9,(h,9,11.5,0,-1),(d,12.023,15.58,.44,-2),
        (h,13.58,17.77,1.59,-4),(m,2.18,3.34,2.11,-8,.81))
    cue('WardDrop',-22.1,(m,2.19,3.45,0,-3,.78), (f,12.08,12.6,.08,0,.93))
    cue('ChargeHorn',-17.7,(d,12,12.56,.07,-2),run,(h,13.58,15.47,.32,-6))
if args.mode in ('event','all'):events()
if args.mode in ('bed','all'):beds()
