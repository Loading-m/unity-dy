#!/usr/bin/env python3
"""Join the six 30 fps portrait demonstrations without re-encoding video."""
import argparse
import json
import os
from fractions import Fraction
from pathlib import Path
import subprocess
import tempfile

BUILD = Path(__file__).resolve().parents[1]
MODES = [
    ("DuelSiege", "两国攻城"),
    ("DualAlliance", "双盟攻关"),
    ("ThreeSiegeOne", "三国围城"),
    ("OneSiegeThree", "三国联防"),
    ("FourSeals", "四国夺印"),
    ("DiplomacyWar", "合纵连横"),
]
FPS, RATE = 30, 48000


def inspect(path):
    data = json.loads(subprocess.check_output([
        "ffprobe", "-v", "error", "-show_streams", "-show_chapters",
        "-show_format", "-show_data_hash", "sha256", "-of", "json", str(path)]))
    video, = (s for s in data["streams"] if s["codec_type"] == "video")
    audio, = (s for s in data["streams"] if s["codec_type"] == "audio")
    if (video["codec_name"], video["width"], video["height"]) != ("h264", 1080, 1440):
        raise ValueError(f"{path} 应为 H.264 1080×1440 竖屏")
    if any(Fraction(video[k]) != FPS for k in ("r_frame_rate", "avg_frame_rate")):
        raise ValueError(f"{path} 应为恒定 30 帧/秒")
    if (audio["codec_name"], int(audio["sample_rate"]), audio["channels"]) != ("aac", RATE, 2):
        raise ValueError(f"{path} 应含 48 kHz 双声道 AAC 音轨")
    frames = int(video["nb_frames"])
    duration = Fraction(frames, FPS)
    if frames <= 0 or Fraction(video["time_base"]) * video["duration_ts"] != duration:
        raise ValueError(f"{path} 视频帧数和时间戳不符")
    for stream in (video, audio):
        if abs(Fraction(stream["start_time"])) > Fraction(1, 1000):
            raise ValueError(f"{path} {stream['codec_type']} 起始时间不为零")
    if abs(Fraction(audio["time_base"]) * audio["duration_ts"] - duration) > Fraction(1024, RATE):
        raise ValueError(f"{path} 音画时长不符")
    if abs(Fraction(data["format"]["duration"]) - duration) > Fraction(1, FPS):
        raise ValueError(f"{path} 容器时长和视频时长不符")
    return frames, (video["time_base"], video["extradata_hash"]), data["chapters"]


def assemble(folder, output):
    if output.exists():
        raise FileExistsError(f"保留已有视频 {output}。请用 -o 指定新文件名")
    files = [folder / (key + ".mp4") for key, _ in MODES]
    playlist = ["ffconcat version 1.0"]
    chapters = [";FFMETADATA1", "title=四境烽火 · 六模式速览"]
    boundaries = []
    filters = []
    total = 0
    signature = None
    for index, (path, (_, title)) in enumerate(zip(files, MODES), 1):
        frames, config, _ = inspect(path)
        if signature is not None and config != signature:
            raise ValueError(f"{path} 的 H.264 编码参数与首段不同，不能直接拼接")
        signature = config
        # Use absolute input paths, escaping single quotes in ffconcat syntax.
        name = str(path.resolve()).replace("'", "'\\''")
        playlist += [f"file '{name}'", f"duration {frames / FPS:.9f}"]
        boundaries.append((title, total, total + frames))
        chapters += ["[CHAPTER]", f"TIMEBASE=1/{FPS}", f"START={total}",
                     f"END={total + frames}", f"title={title}"]
        total += frames
        # Decode AAC per file, removing each encoder's priming and trailing pad.
        # Exactly 1600 samples per video frame prevents drift at every chapter.
        samples = frames * RATE // FPS
        filters.append(f"[{index}:a:0]apad=whole_len={samples},atrim=end_sample={samples},"
                       f"asetpts=N/SR/TB[a{index}]")
    filters.append("".join(f"[a{i}]" for i in range(1, len(files) + 1)) +
                   f"concat=n={len(files)}:v=0:a=1[mix]")
    output.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(dir=output.parent) as work:
        tmp = Path(work)
        listing, meta, result = tmp / "reel.ffconcat", tmp / "chapters.ffmeta", tmp / "all.mp4"
        listing.write_text("\n".join(playlist) + "\n", encoding="utf-8")
        meta.write_text("\n".join(chapters) + "\n", encoding="utf-8")
        cmd = ["ffmpeg", "-nostdin", "-v", "error", "-xerror", "-copyts",
               "-f", "concat", "-safe", "0", "-auto_convert", "0", "-i", str(listing)]
        for file in files:
            cmd.extend(["-i", str(file)])
        cmd += ["-f", "ffmetadata", "-i", str(meta), "-filter_complex", ";".join(filters),
                "-map", "0:v:0", "-map", "[mix]", "-map_metadata", str(len(files) + 1),
                "-map_chapters", str(len(files) + 1), "-c:v", "copy", "-c:a", "aac",
                "-b:a", "192k", "-movflags", "+faststart", str(result)]
        subprocess.run(cmd, check=True)
        frames, config, actual = inspect(result)
        if frames != total or config != signature or len(actual) != len(boundaries):
            raise ValueError("合片帧数、编码参数或章节数与源片不符")
        for chapter, (title, start, end) in zip(actual, boundaries):
            # QuickTime chapter timestamps are rounded to milliseconds.
            if (chapter["tags"]["title"] != title or
                abs(float(chapter["start_time"]) - start / FPS) > 0.001 or
                abs(float(chapter["end_time"]) - end / FPS) > 0.001):
                raise ValueError(f"章节 {title} 时间或名称不符")
            print(f"{start // (60 * FPS):02}:{(start / FPS) % 60:06.3f}  {title}")
        # Atomic, no-overwrite publication on the same volume.
        os.link(result, output)
    print(f"{output}  1080×1440  30 fps  AAC 48 kHz  {total} 帧  {total / FPS:.3f} 秒")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--input-dir", type=Path, default=BUILD / "Demos")
    parser.add_argument("-o", "--output", type=Path, default=BUILD / "Fenghuo-All.mp4")
    args = parser.parse_args()
    try:
        assemble(args.input_dir, args.output)
    except (ValueError, KeyError, OSError, subprocess.CalledProcessError) as err:
        parser.error(str(err))
