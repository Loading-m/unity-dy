#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")/.."
base="$(pwd -P)"
mkdir -p "$base"/{Logs,Temp,Working,Deliver}
export TMPDIR="$base/Temp"
blender="${BLENDER_BIN:-/Applications/Blender.app/Contents/MacOS/Blender}"
if [[ -f "$base/Deliver/East_v01/manifest.json" ]] && grep -q '"seating"' "$base/Deliver/East_v01/manifest.json"; then
    echo "East furniture correction is already present. Checking without writing assets."
    exec bash QA/check.sh East_v01
fi
if [[ ! -f "$base/Archive/East_v01/StudioFit_01/manifest.json" && ! -f "$base/Deliver/East_v01/manifest.json" ]]; then
    python3 -B source_review.py East_v01
    bash run-offline.sh East_v01 inspect
    bash run-offline.sh East_v01 finish --front 90 --bury .032 --note 'From_090 faces the supplies, left sacks and crates, central rolled curtain and right awning with bedrolls. Pre-burial low rim P95 .031315 m.'
fi
folder="$base/Working/East_v01/7668ffa4106a792c"
mkdir -p "$folder"
log="$(mktemp "$base/Logs/East_v01.seat.XXXXXXXX")"
echo "East validation log $log"
"$blender" -b -t 4 --factory-startup --disable-autoexec --offline-mode --python-exit-code 3 --python QA/east-seat.py >"$log" 2>&1
grep -E 'Current revision verified|Verified and delivered' "$log"
bash QA/check.sh East_v01
