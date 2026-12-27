#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")"
base="$(pwd -P)"
case "${1:-}" in Command_v01|West_v01|East_v01) ;; *) exit 2 ;; esac
case "${2:-}" in inspect|finish) ;; *) exit 2 ;; esac
if [[ "$1" == East_v01 && "$2" == finish && -f "$base/Archive/East_v01/StudioFit_01/manifest.json" ]]; then
    echo "East base fit is archived. Use bash QA/east-final.sh to preserve the seated furniture." >&2
    exit 2
fi
mkdir -p "$base"/{Logs,Temp,Working,Deliver}
log="$(mktemp "$base/Logs/$1.$2.XXXXXXXX")"
export TMPDIR="$base/Temp"
echo "Blender log $log"
exec "${BLENDER_BIN:-/Applications/Blender.app/Contents/MacOS/Blender}" -b -t 4 \
  --factory-startup --disable-autoexec --offline-mode --python-exit-code 3 \
  --python "$base/tent.py" -- "$@" > "$log" 2>&1
