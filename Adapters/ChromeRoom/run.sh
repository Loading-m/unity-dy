#!/bin/sh
set -eu
here=$(CDPATH= cd "$(dirname "$0")" && pwd)
node="$here/../../Build/Fenghuo.app/Contents/Helpers/Runtime/node"
if [ ! -x "$node" ] || [ ! -f "$here/../DyHub/node_modules/ws/wrapper.mjs" ]; then
  echo "缺少项目自带的 Node.js 或 ws，已停止，不会自动安装。" >&2
  exit 1
fi
exec "$node" "$here/main.mjs" "$@"
