"""Replay a recorded gate assault twice, swapping up to the last four strikes in B."""
import argparse
import array
import hashlib
import json
import re
import subprocess
import tempfile
import wave
from dataclasses import dataclass
from pathlib import Path

BUILD = Path(__file__).resolve().parents[1]
AUDIO = BUILD.parent / 'Game/Assets/Resources/Audio'
SOURCE = BUILD.parent / 'AssetsSource/Sound/Gate'
VERIFY = BUILD / 'Verification'
FPS, HZ = 30, 48000


@dataclass(frozen=True)
class Cut:
    start: int
    end: int
    impacts: list
    breach: int
    channels: tuple

    @property
    def frames(self):
        return self.end - self.start


def select_cut(cues, total):
    channels = ([], [])
    hits, bursts = [], []
    previous = -1
    for row in cues.read_text().splitlines():
        if not row.strip():
            continue
        frame, key, gain = row.split()
        frame, gain = int(frame), float(gain)
        if not key.isalpha() or not (previous <= frame < total and frame >= 0) or not (0 < gain <= 1):
            raise ValueError(f'Invalid or unordered sound cue: {row}')
        previous = frame
        channels[int(key == 'Battle')].append((frame, key, gain))
        if key == 'Ram':
            if hits and frame == hits[-1]:
                raise ValueError(f'Duplicate strike at frame {frame}')
            hits.append(frame)
        elif key == 'Breach':
            # Gate destruction and a later stronghold capture share the same SFX.
            # Only the breach closing an actual sequence of strikes is relevant.
            if len(hits) >= 2 and frame > hits[-1]:
                bursts.append((hits, frame))
            hits = []
    if not bursts:
        raise ValueError('Need at least two Ram strikes followed by a Breach in this recording')
    hits, breach = bursts[-1]
    end = min(total, breach + FPS)
    selected = hits[-4:]
    # Keep A/B under 18 s where possible. Never drop the last two strikes or the break.
    budget = 9*FPS-1
    while len(selected) > 2 and end-selected[0]+20 > budget:
        selected = selected[1:]
    start = max(0, selected[0]-20, min(selected[0], end-budget))
    if len(selected) < len(hits):
        # Exclude the previous impact's tail where there is room to do so.
        with wave.open(str(AUDIO/'Ram.wav')) as old:
            tail = (old.getnframes()*FPS+old.getframerate()-1)//old.getframerate()
        start = max(start, min(selected[0]-1, hits[-len(selected)-1]+tail))
    return Cut(start, end, selected, breach, channels)


def ff(*args):
    subprocess.run(['ffmpeg', '-nostdin', '-y', '-v', 'error', '-xerror', *args], check=True)


def meter(file, start=0, span=None):
    args = ['ffmpeg', '-nostdin', '-hide_banner', '-nostats', '-ss', str(start)]
    if span is not None:
        args.extend(['-t', str(span)])
    result = subprocess.run([*args, '-i', file, '-vn', '-af', 'ebur128=peak=true',
                             '-f', 'null', '-'], stderr=subprocess.PIPE, text=True, check=True)
    stats = result.stderr.rsplit('Summary:', 1)[1]
    return tuple(float(re.search(label + r':\s+([-\d.]+)', stats)[1]) for label in ('I', 'Peak'))


def probe(file):
    args = ['ffprobe', '-v', 'error', '-select_streams', 'v:0', '-show_entries',
            'stream=nb_frames,r_frame_rate,width,height', '-of', 'json', file]
    info = json.loads(subprocess.check_output(args))['streams'][0]
    if (info['r_frame_rate'], info['width'], info['height']) != ('30/1', 1080, 1440):
        raise ValueError('Unexpected capture format')
    return int(info['nb_frames'])


def peak_ms(file):
    with wave.open(str(file)) as w:
        if w.getsampwidth() != 2:
            raise ValueError('Expected 16-bit PCM')
        data = array.array('h', w.readframes(w.getnframes()))
        sample = max(range(len(data)), key=lambda j: abs(data[j]))
        return round(1000 * (sample // w.getnchannels()) / w.getframerate())


def mix(cut, total, ram, dest):
    # Keep the same truncation, fade, delay, bed, limiter and gain as encode-reel.py.
    args = ['-f','lavfi','-i',f'anullsrc=r={HZ}:cl=stereo:d={total/FPS}']
    chains, layers = [], ['[0:a]']
    for channel in cut.channels:
        for n, (frame, key, gain) in enumerate(channel):
            end = channel[n+1][0] if n+1 < len(channel) else total
            if frame >= cut.end or end <= cut.start or end <= frame:
                continue
            audio = ram if key == 'Ram' and frame in cut.impacts else AUDIO / (key+'.wav')
            with wave.open(str(audio)) as w:
                span = min(w.getnframes()/w.getframerate(), (end-frame)/FPS)
            i = len(layers)
            args.extend(['-i', audio])
            chains.append(f'[{i}:a]atrim=duration={span},volume={gain},'
                          f'afade=t=out:st={max(0,span-.055)}:d=0.055,'
                          f'adelay={round(frame*1000/FPS)}:all=1[s{i}]')
            layers.append(f'[s{i}]')
    # Identical short fades at the boundaries avoid a click when the cut repeats.
    chains.append(''.join(layers)+f'amix=inputs={len(layers)}:normalize=0:duration=first,'
                  'alimiter=limit=0.78:level=false:latency=1,'
                  f'atrim=start_sample={cut.start*HZ//FPS}:end_sample={cut.end*HZ//FPS},'
                  f'asetpts=N/SR/TB,afade=t=in:d=0.008,afade=t=out:st={cut.frames/FPS-.035}:d=0.035[m]')
    ff(*args, '-filter_complex', ';'.join(chains), '-map', '[m]', '-c:a', 'pcm_s16le', dest)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--video', type=Path, default=BUILD/'Demos/ThreeSiegeOne.mp4')
    parser.add_argument('--cues', type=Path, default=VERIFY/'ThreeSiegeOne-cues.tsv')
    opts = parser.parse_args()
    total = probe(opts.video)
    cut = select_cut(opts.cues, total)
    duration = cut.frames/FPS
    with tempfile.TemporaryDirectory(dir=BUILD) as temp:
        work = Path(temp)
        raw, cand, orig = work/'cut.wav', work/'Ram-Candidate.wav', AUDIO/'Ram.wav'
        session = SOURCE/'GateSession.wav'
        ff('-ss','1.135','-t','1.02','-i',session,'-af',
           'afade=t=in:d=0.003,afade=t=out:st=0.86:d=0.16','-ar',str(HZ),'-ac','2','-c:a','pcm_s16le',raw)
        a, b = work/'a.wav', work/'b.wav'
        mix(cut, total, orig, a)
        # Short, differently shaped transients can have the same isolated LUFS
        # yet sound different when repeated. Match the actual scene for the A/B.
        target = meter(a)[0]
        adjust = 0
        max_gain = -1.5 - meter(raw)[1]
        for _ in range(6):
            if adjust > max_gain:
                raise ValueError('Insufficient headroom for loudness match')
            ff('-i',raw,'-af',f'volume={adjust}dB','-c:a','pcm_s16le',cand)
            mix(cut, total, cand, b)
            delta = target - meter(b)[0]
            if abs(delta) <= .1:
                break
            adjust = round(adjust + delta, 1)
        else:
            raise ValueError('Inconsistent loudness across the reconstructed scene')
        def read(path):
            with wave.open(str(path)) as wav:
                if wav.getnframes() != cut.frames*HZ//FPS:
                    raise ValueError('Unexpected sample count')
                return wav.readframes(wav.getnframes())
        x, y = read(a), read(b)
        offsets = [max(0, round(f*1000/FPS)*(HZ//1000) - cut.start*HZ//FPS)*4
                   for f in [*cut.impacts, cut.breach]]
        # encode-reel rounds start offsets to milliseconds, but voice lengths to samples.
        first, last = offsets[0], offsets[-1]+(HZ//1000)*4
        if x[:first] != y[:first] or x[last:] != y[last:]:
            raise ValueError('Difference outside the Ram window, or unchanged samples')
        for frame, left, right in zip(cut.impacts, offsets, offsets[1:]):
            if x[left:right] == y[left:right]:
                raise ValueError(f'No audible sample change at Ram frame {frame}')
        metadata = work/'compare.ffmeta'
        lines = [';FFMETADATA1','title=四境烽火 · 撞门声对照']
        for i, name in enumerate(['A 原版', 'B 内置 Sound 候选']):
            lines.extend(['[CHAPTER]',f'TIMEBASE=1/{FPS}',f'START={i*cut.frames}',f'END={(i+1)*cut.frames}',f'title={name}'])
        metadata.write_text('\n'.join(lines)+'\n')
        output = work/'Fenghuo-Ram-AB.mp4'
        ff('-ss',str(cut.start/FPS),'-t',str(duration),'-i',opts.video,'-i',a,'-i',b,
           '-f','ffmetadata','-i',metadata,'-filter_complex',
           '[0:v]setpts=PTS-STARTPTS,split=2[x][y];[x][1:a][y][2:a]concat=n=2:v=1:a=1[v][m]',
           '-map','[v]','-map','[m]','-map_metadata','3','-map_chapters','3',
           '-c:v','libx264','-pix_fmt','yuv420p','-threads','3','-preset','veryfast','-crf','17',
           '-c:a','aac','-b:a','192k','-movflags','+faststart',output)
        if probe(output) != 2*cut.frames:
            raise ValueError('Unexpected video duration')
        ff('-i', output, '-map','0:v','-map','0:a','-f','null','-')
        levels = [meter(output, i*duration, duration) for i in (0,1)]
        if abs(levels[0][0]-levels[1][0]) > .5 or max(x[1] for x in levels) > -1.5:
            raise ValueError(f'Review encoded loudness and peaks: {levels}')
        report = [f'同一段三围一攻城录像。A 原版在前，B 内置 Sound 候选在后，每段 {duration:.3f} 秒。',
                  f'截取 {cut.start/FPS:.3f} 至 {cut.end/FPS:.3f} 秒，原片 {FPS} fps。每段重放相同的 cues.tsv。',
                  f'撞木帧 {cut.impacts}，破门帧 {cut.breach}。两段混音在首次撞击前及破门后 1 毫秒起 PCM 逐样本相同。',
                  f'候选取自 GateSession.wav 第 1.135 至 2.155 秒。匹配原版场景响度调整 {adjust:+} dB。',
                  f'单件主峰相对触发的时间为 A {peak_ms(orig)} ms、B {peak_ms(cand)} ms。候选为双声道 48 kHz 16 位 PCM。',
                  '录像重混，未替换游戏资源，未在手机或直播环境中实测。']
        for label, (i,p) in zip(['原版单件','候选单件','A 编码后','B 编码后','整段编码后'],
                                [meter(orig),meter(cand),*levels,meter(output)]):
            report.append(f'{label}  {i:.1f} LUFS  {p:.1f} dBTP')
        for f in [opts.video, opts.cues, session, orig, cand, output]:
            report.append(f'{hashlib.sha256(f.read_bytes()).hexdigest()}  {f.name}')
        report = '\n'.join(report)+'\n'
        proof = VERIFY/'Workflow'
        proof.mkdir(exist_ok=True, parents=True)
        cand.replace(SOURCE/cand.name)
        output.replace(BUILD/output.name)
        (proof/'ram-ab.txt').write_text(report)
        print(report)


if __name__ == '__main__':
    main()
