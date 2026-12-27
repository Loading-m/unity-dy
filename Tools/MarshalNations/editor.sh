#!/bin/bash
# Offline Unity Editor entry. Never start play mode or a standalone client.
set -euo pipefail
cd "$(dirname "$0")/../.."
case "${1:-}" in
    CheckSeats|CheckInstalledRiders|ReviewRiderYan|ReviewRiderQi|ReviewRiderChu|ReviewRiderZhao|InstallRiderYan|InstallRiderQi|InstallRiderChu|InstallRiderZhao|PublishPikes|VerifyPikes|SmokeNation|SmokeImport|InstallQi|InstallChu|InstallYan|ProofQi|ProofChu|ProofYan|ProofZhao|ShoesQi|ShoesChu|ShoesYan|ShoesZhao|ReviewQi|ReviewChu|ReviewYan|ReviewZhao|ProofAll|PublishNations|VerifyNations) ;;
    *) echo "See Tools/MarshalNations/README.md for permitted checks" >&2; exit 2 ;;
esac
[[ $# == 1 ]] || exit 2
if [[ -e "Game/Temp/UnityLockfile" ]]; then
    echo "This copy is already open. Use a closed copy or the Editor menu." >&2
    exit 1
fi
editor="${UNITY_EDITOR:-/Applications/Unity/Hub/Editor/2022.3.62f3c1/Unity.app/Contents/MacOS/Unity}"
dir="$PWD/Build/Verification/MarshalNations"
mkdir -p "$dir"
file="$dir/$1.log"
if ! "$editor" -batchmode -quit -muteaudio -projectPath "$PWD/Game" -executeMethod "MarshalBody.$1" -logFile "$file" >/dev/null 2>&1; then
    echo "Editor check failed. Review $file" >&2
    exit 1
fi
grep -E '^\[(MarshalNations|MountedPikes|MarshalBody|MarshalFoot)\]|Exiting batchmode' "$file"
