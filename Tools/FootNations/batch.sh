#!/bin/bash
# Use the release recorded for each individual source.
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd -P)
cd "$here"/../..
export PYTHONDONTWRITEBYTECODE=1 OMP_NUM_THREADS=2 OPENBLAS_NUM_THREADS=1
for exe in "${FOOT_PYTHON:-python3}" "$HOME/.pyenv/versions/3.11.15/bin/python3"; do
    if "$exe" -c 'import sys,PIL;assert sys.version_info>=(3,10)' >/dev/null 2>&1; then
        export FOOT_PYTHON=$("$exe" -c 'import sys;print(sys.executable)')
        export PATH=$(dirname "$FOOT_PYTHON"):$PATH
        break
    fi
done
: "${FOOT_PYTHON:?需要 Python 3.10+ 和 Pillow}"
if [[ "${1:-}" == roster && $# == 1 ]]; then
    exec "$FOOT_PYTHON" -B "$here"/roster.py
fi
b=${2:?请指定批次名称}
case "$b" in
    Pike_Qi_v01|Bow_Chu_v01|Pike_Chu_v01) impl="$here";;
    Blade_Qi_v01|Blade_Yan_v01|Bow_Zhao_v01|Pike_Zhao_v01) impl="$here"/V2;;
    Blade_Zhao_v01) impl="$here"/V3;;
    Bow_Yan_v01) impl="$here"/V3d;;
    *) echo "不支持该批次" >&2; exit 2;;
esac
case "$1" in
    verify) exec "$impl"/foot.sh verify "$b";;
    refine) "$impl"/foot.sh refine "$b"
        for s in head_armor finger_check; do "$FOOT_PYTHON" -B "$here/$s.py" "$b"; done;;
    eyes) exec "$FOOT_PYTHON" -B "$impl"/review.py eyes "AssetsSource/Models/Characters/$b/foot-report.json" "${3:?左瞳孔行号}" "${4:?右瞳孔行号}";;
    face) [[ "$b" == Pike_Chu_v01 || "$b" == Blade_Zhao_v01 ]] || exit 2
        "$impl"/foot.sh verify "$b"
        approved="$PWD/AssetsSource/Models/Characters/$b"
        if [[ -f "$approved/face-report.json" ]]; then
            cd "$PWD/Build/Verification/BeforeFace"
        fi
        d="$PWD/Build/Verification/FacePass/${3:?请指定新的对照组编号}/$b"
        [[ "$3" =~ ^[A-Za-z0-9_-]+$ && ! -e "$d" && ! -L "$d" ]] || exit 2
        mkdir -p "$d"/Review
        "$here"/blender-local.sh -b --factory-startup --python-exit-code 1 -P "$here"/FacePass/continuity.py -- "$b" "$d" >"$d"/prepare.log 2>&1
        "$FOOT_PYTHON" -B "$here"/FacePass/verify.py "$d"
        "$here"/blender-local.sh -b --factory-startup --python-exit-code 1 -P "$impl"/measure.py -- "$d" "$d/Review" "${b%%_*}" >"$d/measurement.log" 2>&1
        "$FOOT_PYTHON" -B -c 'import json,sys;assert not json.load(open(sys.argv[1]))["failures"]' "$d/Review/calibration.json"
        if [[ -f "$approved/face-report.json" ]]; then
            "$FOOT_PYTHON" -B - "$here" "$approved" "$d" "${b%%_*}" <<'PY'
import runpy,sys,json
from pathlib import Path
read=runpy.run_path(sys.argv[1]+'/FacePass/verify.py')['read']
a,b=map(Path,sys.argv[2:4]);model=sys.argv[4]+'.fbx'
assert read(a/model)==read(b/model),'FBX geometry, pose bindings, UV or corner normals differ'
for file in ['Albedo.png','face-mask.json']:assert (a/file).read_bytes()==(b/file).read_bytes()
print(model,'original FBX layers, weights, geometry, UV, normal vectors and albedo reproduced')
PY
        fi
        echo "复核位置 $d/Review/Views/Face.png";;
    *) echo '支持 refine、verify、eyes、face 或 roster' >&2; exit 2;;
esac

