#!/bin/bash
set -euo pipefail
HERE=$(cd "$(dirname "$0")" && pwd)
export PYTHONDONTWRITEBYTECODE=1 OMP_NUM_THREADS=2 OPENBLAS_NUM_THREADS=1
for python in "${FOOT_PYTHON:-python3}" "$HOME/.pyenv/versions/3.11.15/bin/python3"; do
    if "$python" -c 'import sys,PIL;assert sys.version_info>=(3,10)' >/dev/null 2>&1; then
        export PATH=$("$python" -c 'import os,sys;print(os.path.dirname(sys.executable))'):$PATH
        exec "$python" "$HERE/prepare.py" "$@"
    fi
done
echo "需要本机 Python 3.10+ 和 Pillow。用 FOOT_PYTHON 指向现有环境。" >&2
exit 2
