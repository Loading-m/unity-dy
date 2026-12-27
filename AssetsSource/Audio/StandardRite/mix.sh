#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")"
audio="${1:-../../../Game/Assets/Resources/Audio}"
# Seconds relative to the start of the standard change. The command is one
# single cue, so the live and recorded mixes use the same foreground slot.
ffmpeg -nostdin -loglevel error -y -i StaffFall.wav -i Halyard.wav -i "$audio/Banner.wav" -i ArmyCry.wav \
 -filter_complex '[0:a]adelay=697:all=1,volume=1.08[old];[1:a]adelay=2575:all=1,volume=1.14[post];[2:a]atrim=0:0.59,afade=t=out:st=0.39:d=0.2,asetrate=39200,aresample=48000,adelay=2640:all=1,volume=0.58[gust];[3:a]adelay=4450:all=1,volume=1.34[call];[old][post][gust][call]amix=inputs=4:normalize=0,atrim=0:6.82,afade=t=out:st=6.44:d=0.38' \
 -c:a pcm_s16le -ar 48000 -ac 2 "$audio/Seize.wav"
