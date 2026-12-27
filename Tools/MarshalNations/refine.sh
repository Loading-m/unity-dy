#!/bin/bash
# Four-nation marshal pipeline. Offline only. Studio originals are read-only.
set -euo pipefail
cd "$(dirname "$0")/../.."
export PYTHONDONTWRITEBYTECODE=1 GIT_OPTIONAL_LOCKS=0
case "${1:-}" in
    Qi|Chu|Yan) tag="Marshal_${1}_v01"; origin="$PWD/AssetsSource/Models/Characters/$tag" ;;
    --smoke) tag="Marshal_Smoke_v01"; origin="$PWD/AssetsSource/Models/Characters/Marshal_v01" ;;
    *) echo "usage: $0 Qi|Chu|Yan|--smoke [--replace-derived]" >&2; exit 2 ;;
esac
[[ $# == 1 || ( $# == 2 && $2 == --replace-derived ) ]] || exit 2
raw="$origin/Marshal_Source.glb"
pbr="$origin/Marshal_PBR.glb"
[[ -s "$raw" && -s "$pbr" && ! -L "$origin" && ! -L "$raw" && ! -L "$pbr" ]] || { echo "Missing or linked $tag source pair" >&2; exit 1; }
work="$PWD/Build/Verification/MarshalNations/$tag"
mkdir -p "$work"
bin="${BLENDER:-/Applications/Blender.app/Contents/MacOS/Blender}"
src="${FENGHUO_CHARPIPE_HOME:-$HOME/.local/share/fenghuo/charpipe}/stage3-refine/blender"
Tools/Charpipe/charpipe check "$raw" > "$work/raw.log"
out="$(mktemp -d "$work/batch.XXXXXXXX")/$tag"
mkdir -p "$out/verified"
products=(Marshal.fbx Marshal.blend Albedo.png Normal.png MetallicGloss.png geometry.json cuff-audit.json)
if [[ "$1" != --smoke ]]; then
    for f in "${products[@]}" provenance.json; do
        [[ ! -e "$origin/$f" || ( "${2:-}" == --replace-derived && ! -L "$origin/$f" ) ]] || { echo "Existing derived file: $f" >&2; exit 1; }
    done
    for name in Marshal_v01 Marshal_Qi_v01 Marshal_Chu_v01 Marshal_Yan_v01; do
        [[ "$name" == "$tag" ]] && continue
        other="$PWD/AssetsSource/Models/Characters/$name/Marshal_Source.glb"
        if [[ -f "$other" ]] && cmp -s "$other" "$raw"; then echo "Duplicate source: $name" >&2; exit 1; fi
    done
fi
run_blender() {
    local script="$1"
    shift
    "$bin" -b --factory-startup --python-exit-code 1 -P "$script" -- "$@" >> "$work/refine.log" 2>&1
}
: > "$work/refine.log"
run_blender Tools/MarshalNations/export-pbr.py "$origin" "$out/verified"
run_blender Tools/Charpipe/marshal-front.py "$src" "$raw" "$work/Facing.glb"
run_blender "$src/face_rig.py" --in "$work/Facing.glb" --out "$work/Face.glb" --render "$work/FaceWeights.png"
run_blender "$src/refine_body.py" --in "$work/Face.glb" --out "$work/Body.glb" --report "$work/refine.json" --target-tris 0
run_blender "$src/torso_weights.py" --in "$work/Body.glb" --out "$work/Torso.glb"
run_blender "$src/arm_weights.py" --in "$work/Torso.glb" --out "$work/Refined.glb"
python3 Tools/MarshalNations/trim-cuff.py "$raw" "$work/Refined.glb" "$work/Dressed.glb" "$out/cuff-audit.json" "$tag"
run_blender "$src/face_rig.py" --in "$work/Dressed.glb" --check
run_blender Tools/Charpipe/marshal-fbx.py "$work/Dressed.glb" "$out"
# Never use a GLB-supplied lower resolution normal in place of the checked PBR map.
cp "$out/verified/Normal.png" "$out/verified/MetallicGloss.png" "$out/"
run_blender Tools/MarshalNations/blend-pbr.py link "$out"
if [[ "$tag" == Marshal_Chu_v01 ]]; then
    run_blender Tools/MarshalNations/extend-chu.py "$raw" "$out"
    run_blender Tools/MarshalNations/blend-pbr.py verify "$out"
fi
python3 Tools/MarshalNations/evidence.py "$origin" "$out" "$src" "${products[@]}"
if [[ "$1" != --smoke ]]; then
    for f in "${products[@]}" provenance.json; do cp "$out/$f" "$origin/$f"; done
    echo "Exported $tag to $origin"
else
    echo "Smoke check only. Output retained at $out"
fi
