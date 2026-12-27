#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")/.."
base="$(pwd -P)"
case "${1:-}" in Command_v01|West_v01|East_v01) ;; *) exit 2 ;; esac
export TMPDIR="$base/Temp"
mkdir -p "$TMPDIR" "$base/Logs"
python3 -B - "$1" <<'PY'
from source_review import Original,HOME,digest,check
import json,sys
item=sys.argv[1]
target=HOME/"Deliver"/item
source=Original(item)
manifest=json.loads((target/"manifest.json").read_text())
recipe=manifest["recipe"]
check(recipe["source"]["glb_sha256"]==source.evidence["glb_sha256"],"Original GLB changed")
check(recipe["source"]["verified_inputs"]==source.evidence["verified_inputs"],"View changed")
for k in ("review_sha256","studio_sha256","concept_sha256","model_id","export_id","recipe"):
    check(recipe["source"][k]==source.evidence[k],"Source receipt changed after delivery: "+k)
for f,expected in manifest["files"].items():
    check(digest(target/f)==expected,"Changed delivery file "+f)
for f,expected in recipe["scripts"].items():
    check(digest(HOME/f)==expected,"Changed refinement script "+f)
print("Verified",len(manifest["files"]),"asset files and",len(recipe["scripts"]),"scripts")
PY
log="$(mktemp "$base/Logs/$1.placement.XXXXXXXX")"
echo "$log"
"${BLENDER_BIN:-/Applications/Blender.app/Contents/MacOS/Blender}" -b -t 3 \
  --factory-startup --disable-autoexec --offline-mode --python-exit-code 3 \
  --python "$base/QA/ground-check.py" -- "$1" > "$log" 2>&1
grep -E 'Global profile|Backface risk' "$log"
