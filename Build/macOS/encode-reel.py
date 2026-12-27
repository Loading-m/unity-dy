"""Rebuild one foreground and one continuous bed from the Unity cue sheet."""
from array import array
from collections import Counter
from pathlib import Path
from typing import NamedTuple
import math
import re
import shutil
import subprocess
import sys
import tempfile
import wave

BUILD = Path(__file__).resolve().parents[1]
SOUNDS = BUILD.parent/'Game/Assets/Resources/Audio'
FPS, RATE = 30, 48000
SAMPLES = RATE // FPS
LOOPS = {'WaitingCamp','RiverMarch','SiegeDrums','LastBanner'}
LOW = {'Clash','Turn','Body','Foot','ArrowLoose','Impact','Clash2','Entry','WardDrop'}
DUCK, RECOVER = 10 ** (-3/20), round(.30*RATE)


class Span(NamedTuple):
    start: int
    end: int
    key: str
    gain: float


def plan(rows, length, sounds):
    """Resolve interrupts in samples, before deciding how long to duck."""
    front, bed = [], []
    last = 0
    for line in rows:
        frame,key,gain = line.split()
        frame,gain = int(frame),float(gain)
        if (not last <= frame < length or not math.isfinite(gain) or gain < 0 or
                not re.fullmatch(r'[A-Za-z][A-Za-z0-9_]*',key)):
            raise ValueError('Invalid cue: '+line)
        last = frame
        if key in ('BedStop','Seize'):
            # A stop can share a frame with the next piece or the victory cue.
            bed.append((frame*SAMPLES,None,0))
            if key=='BedStop':
                if gain!=0:raise ValueError('BedStop must have zero gain')
                continue
        track = bed if key in LOOPS or key=='Battle' else front
        track.append((frame*SAMPLES,key,gain))

    samples = length*SAMPLES
    sources = {}
    def cut(track):
        result = []
        for i,(start,key,gain) in enumerate(track):
            end = track[i+1][0] if i+1<len(track) else samples
            if key is None or end<=start or not gain:continue
            if key not in sources:
                audio = sounds/(key+'.wav')
                with wave.open(str(audio),'rb') as w:
                    sources[key] = (w.getnframes(),w.getframerate())
                if sources[key][0]<=0:raise ValueError('Empty clip: '+key)
            count,rate = sources[key]
            if key not in LOOPS:
                end = min(end,start+round(count*RATE/rate))
            if end>start:result.append(Span(start,end,key,gain))
        return result
    return cut(front),cut(bed),sources


def bed_envelope(front,samples):
    """Mono gain curve, independent of bed changes. No cumulative attenuation."""
    gain = array('f',[1])*samples
    hold = array('f',[DUCK])
    release = array('f',(DUCK+(1-DUCK)*j/RECOVER for j in range(RECOVER)))
    for clip in front:
        if clip.key in LOW:continue
        gain[clip.start:clip.end] = hold*(clip.end-clip.start)
        back = min(RECOVER,samples-clip.end)
        gain[clip.end:clip.end+back] = release[:back]
    if sys.byteorder!='little':gain.byteswap()
    return gain


def mix(rows,length,sounds=SOUNDS):
    """Build two sequential tracks. Input zero is the video, stdin the bed gain."""
    front,bed,sources = plan(rows,length,sounds)
    samples = length*SAMPLES
    args,graph = [],[]
    # Decode each distinct WAV once. Never buffer a separate full-length
    # delayed timeline or open a new file for every individual impact.
    use = Counter(s.key for s in front+bed)
    for i,key in enumerate(sources,1):
        args.extend(['-i',str(sounds/(key+'.wav'))])
        graph.append(f'[{i}:a]asplit={use[key]}'+''.join(f'[{key}_{j}]' for j in range(use[key])))
    for name,parts in (('front',front),('bed',bed)):
        cursor = 0
        for i,clip in enumerate(parts):
            start,end,key,level = clip
            use[key]-=1
            size = end-start
            count,rate = sources[key]
            filters = []
            if key in LOOPS:
                # Finite, sample-aligned repeats. Fade only the outer edges
                # of the entire scene, never every turn of its loop.
                repeats = math.ceil(size*rate/(RATE*count))-1
                if repeats>0:filters.append(f'aloop=loop={repeats}:size={count}')
            filters.extend([f'aresample={RATE}','aformat=sample_fmts=fltp:channel_layouts=stereo',
                            f'apad=whole_len={size}',f'atrim=end_sample={size}',f'volume={level}'])
            if name=='bed':
                scale = min(1,size/(RATE*.83))
                intro = round(RATE*.50*scale)
                tail = max(1,min(size-intro,round(RATE*.33*scale)))
                if intro:filters.append(f'afade=t=in:ss=0:ns={intro}')
            else:
                # Mirror the real-time mixer's 16/8 ms release on interrupts.
                # The raw samples already have their authored fall-off.
                fade = .016 if key in ('RedMarshal','WhiteMarshal','CourtArmy') else .008
                tail = min(size,round(RATE*fade))
            filters.append(f'afade=t=out:ss={size-tail}:ns={tail}'+(':curve=hsin' if name=='front' else ''))
            if start>cursor:filters.append(f'adelay={start-cursor}S:all=1')
            filters.append('asetpts=N/SR/TB')
            graph.append(f'[{key}_{use[key]}]'+','.join(filters)+f'[{name}{i}]')
            cursor = end
        if parts:
            chain = ''.join(f'[{name}{i}]' for i in range(len(parts)))
            chain += f'concat=n={len(parts)}:v=0:a=1,apad=whole_len={samples}'
        else:
            chain = f'anullsrc=r={RATE}:cl=stereo'
        graph.append(f'{chain},atrim=end_sample={samples},asetpts=N/SR/TB[{name}]')
    args.extend(['-f','f32le','-ar',str(RATE),'-ac','1','-i','pipe:0'])
    graph.extend([f'[{len(sources)+1}:a]pan=stereo|c0=c0|c1=c0[gain]',
                  '[bed][gain]amultiply[ambience]',
                  '[front][ambience]amix=inputs=2:normalize=0:duration=first,'
                  'alimiter=limit=0.78:level=false:latency=1[final]'])
    return args+['-filter_complex',';'.join(graph),'-map','0:v','-map','[final]'],bed_envelope(front,samples)


def frame_count(frames):
    # D4 is a minimum width. Keep the 10,001st frame and all following it.
    length=sum(1 for f in frames.glob('*.jpg') if f.stem.isascii() and f.stem.isdigit())
    if not length or not all((frames/f'{i:04d}.jpg').is_file() for i in range(length)):
        raise ValueError('Missing capture frames')
    return length

def encode(frames,out):
    length = frame_count(frames)
    args,gain = mix((frames/'cues.tsv').read_text().splitlines(),length)
    with tempfile.TemporaryDirectory(dir=out.parent) as d:
        result = Path(d)/out.name
        cmd = ['ffmpeg','-nostdin','-loglevel','error','-y','-filter_complex_threads','1',
               '-framerate',str(FPS),'-i',str(frames/'%04d.jpg'),
               *args,'-t',str(length/FPS),'-pix_fmt','yuv420p','-c:v','libx264','-threads','4',
               '-preset','veryfast','-crf','19','-c:a','aac','-b:a','192k','-movflags','+faststart',str(result)]
        subprocess.run(cmd,input=memoryview(gain).cast('B'),check=True)
        shutil.move(str(result),out)


if __name__=='__main__':
    encode(Path(sys.argv[1]).resolve(),Path(sys.argv[2]).resolve() if len(sys.argv)>2 else BUILD/'Fenghuo-Gifts.mp4')
