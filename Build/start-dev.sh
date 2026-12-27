#!/usr/bin/env bash
set -euo pipefail
ROOT_DIR="$(cd "$(dirname "$0")/.." && pwd)"
DOTNET_BIN="${DOTNET_BIN:-$(command -v dotnet || echo "$HOME/.dotnet/dotnet")}"
PORT="${FENGHUO_PORT:-17888}"

echo "🔥 正在启动《四境烽火》本机国战服务 (http://127.0.0.1:${PORT})..."
echo "   - 主播中控后台 (Vue 3): http://127.0.0.1:${PORT}/admin/"
cd "$ROOT_DIR"
FENGHUO_PORT="$PORT" "$DOTNET_BIN" run --project "$ROOT_DIR/Server/Fenghuo.Server/Fenghuo.Server.csproj"
