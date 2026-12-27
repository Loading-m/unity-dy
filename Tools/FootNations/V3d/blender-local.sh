#!/bin/bash
set -euo pipefail
exec "${BLENDER_REAL:-/Applications/Blender.app/Contents/MacOS/Blender}" --offline-mode --disable-autoexec --threads "${FOOT_THREADS:-2}" "$@"
