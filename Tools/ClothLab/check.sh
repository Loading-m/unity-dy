#!/bin/bash
# Run with a disposable copy so Node dependencies never enter the Unity build.
set -euo pipefail
cd "$(dirname "$0")"
case "${1:-}" in
  --prepare) network=--prefer-offline ;;
  '') network=--offline ;;
  *) echo 'Usage: ./check.sh [--prepare]' >&2; exit 2 ;;
esac
node -e 'const [m,n] = process.versions.node.split(".").map(Number);if (m<22||(m===22&&n<18)) throw new Error("Use Node 22.18 or later")'
scratch=$(mktemp -d "${TMPDIR:-/tmp}/fenghuo-cloth.XXXXXXXX")
trap 'rm -rf -- "$scratch"' EXIT
cp -R package.json package-lock.json vendor mounted.mjs "$scratch/"
cd "$scratch"
npm ci "$network" --ignore-scripts --no-audit --no-fund --loglevel=error --engine-strict >&2
node --experimental-strip-types --test vendor/nb3/tests/verlet-cloth.test.ts >&2
node --experimental-strip-types mounted.mjs
