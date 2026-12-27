#!/bin/bash
# Local processing only. Keep the original Studio result separate and immutable.
set -euo pipefail
cd "$(dirname "$0")/../.."
unit=${UNIT:-Marshal}
case "$unit" in Marshal|Blade|Pike|Bow) ;; *) exit 2 ;; esac
assets="$PWD/AssetsSource/Models/Characters/${unit}_v01"
work="$PWD/Build/Verification/${unit}_v01"
bin="${BLENDER:-/Applications/Blender.app/Contents/MacOS/Blender}"
src="${FENGHUO_CHARPIPE_HOME:-$HOME/.local/share/fenghuo/charpipe}/stage3-refine/blender"
mkdir -p "$work"
raw="$assets/${unit}_Source.glb"
Tools/Charpipe/charpipe check "$raw" > "$work/raw.log"
run_blender() {
    local name="$1"
    shift
    "$bin" -b --factory-startup --python-exit-code 1 -P "$src/$name.py" -- "$@" >> "$work/refine.log" 2>&1
}
: > "$work/refine.log"
"$bin" -b --factory-startup --python-exit-code 1 -P Tools/Charpipe/marshal-front.py -- "$src" "$raw" "$work/Facing.glb" >> "$work/refine.log" 2>&1
run_blender face_rig --in "$work/Facing.glb" --out "$work/Face.glb" --render "$work/FaceWeights.png"
run_blender refine_body --in "$work/Face.glb" --out "$work/Body.glb" --report "$work/refine.json" --target-tris 0
run_blender torso_weights --in "$work/Body.glb" --out "$work/Torso.glb"
run_blender arm_weights --in "$work/Torso.glb" --out "$work/Refined.glb"
run_blender face_rig --in "$work/Refined.glb" --check
if [[ "${1:-}" == --fbx ]]; then
    "$bin" -b --factory-startup --python-exit-code 1 -P Tools/Charpipe/marshal-fbx.py -- "$work/Refined.glb" "$assets" >> "$work/refine.log" 2>&1
fi
