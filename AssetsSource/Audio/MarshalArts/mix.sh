#!/bin/bash
# Original Sound Foley. Time zero is the beginning of the anticipation, with
# the attack and recoil on the same timeline as the skeletal pose.
set -euo pipefail
cd "$(dirname "$0")"
audio="${1:-../../../Game/Assets/Resources/Audio}"
make_form() {
  local name="$1" rate="$2" air="$3" hit="$4" trim="$5"
  ffmpeg -y -v error -nostdin -i Rush.wav -i "$name.wav" \
  -filter_complex "[0:a]asetrate=$rate,aresample=48000,adelay=$air:all=1,volume=1.08[p];[1:a]highpass=f=76,volume=0.89,adelay=$hit:all=1[q];[p][q]amix=inputs=2:normalize=0,atrim=0:$trim,alimiter=limit=0.77:level=false:latency=1,afade=out:st=1.16:d=0.24" \
  -ac 2 -c:a pcm_s16le -ar 48000 "$audio/$name.wav"
}
make_form DragonThrust 61500 0 481 1.42
make_form Crescent 46200 0 416 1.44
make_form ReturnLance 51900 162 568 1.46
