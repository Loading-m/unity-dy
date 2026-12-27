#!/usr/bin/env bash
set -euo pipefail
echo "此脚本只打包服务启动器，不含 Unity 游戏。完整应用请用 Build/macOS/local.sh。" >&2

# 《四境烽火》macOS Apple Silicon 旧版服务启动器，不含 Unity 游戏。完整应用用 Build/macOS/local.sh。
# 仅支持 M 系列芯片 (osx-arm64)，不包含 macOS Intel

ROOT_DIR="$(cd "$(dirname "$0")/../.." && pwd)"
DIST_DIR="$ROOT_DIR/Build/macOS/dist"
APP_BUNDLE="$DIST_DIR/四境烽火.app"
DMG_PATH="$DIST_DIR/Fenghuo-osx-arm64.dmg"

SIGN_IDENTITY="${APPLE_DEVELOPER_ID_APP:-}"
NOTARY_PROFILE="${APPLE_NOTARY_PROFILE:-}"

echo "=== [1/5] 清理并准备 Apple Silicon (osx-arm64) .app 结构 ==="
rm -rf "$DIST_DIR"
mkdir -p "$APP_BUNDLE/Contents/MacOS" \
         "$APP_BUNDLE/Contents/Frameworks" \
         "$APP_BUNDLE/Contents/Resources/Dashboard" \
         "$APP_BUNDLE/Contents/Helpers/Services" \
         "$APP_BUNDLE/Contents/Helpers/Adapters"

cp "$ROOT_DIR/Build/macOS/Info.plist.template" "$APP_BUNDLE/Contents/Info.plist"

echo "=== [2/5] 发布自包含 .NET 10 本地服务 (osx-arm64) ==="
DOTNET_BIN="${DOTNET_BIN:-$(command -v dotnet || echo "$HOME/.dotnet/dotnet")}"
"$DOTNET_BIN" publish "$ROOT_DIR/Server/Fenghuo.Server/Fenghuo.Server.csproj" \
  -c Release -r osx-arm64 --self-contained true \
  -p:PublishSingleFile=false \
  -o "$APP_BUNDLE/Contents/Helpers/Services"

echo "=== [3/5] 构建 Vue 3 主播中控与独立进程弹幕适配器 ==="
(cd "$ROOT_DIR/Dashboard" && npm run build)
cp -R "$ROOT_DIR/Dashboard/dist/." "$APP_BUNDLE/Contents/Resources/Dashboard/"

(cd "$ROOT_DIR/Adapters/DyHub" && npm run build)
mkdir -p "$APP_BUNDLE/Contents/Helpers/Adapters/DyHub"
cp -R "$ROOT_DIR/Adapters/DyHub/dist" "$ROOT_DIR/Adapters/DyHub/package.json" "$APP_BUNDLE/Contents/Helpers/Adapters/DyHub/"

echo "=== [4/5] 写入一键双击启动入口（若已通过 Unity 6.3 LTS 导出可执行文件将优先使用 Unity 二进制） ==="
cat <<'LAUNCHER' > "$APP_BUNDLE/Contents/MacOS/Fenghuo"
#!/usr/bin/env bash
set -euo pipefail
CONTENTS_DIR="$(cd "$(dirname "$0")/.." && pwd)"
export FENGHUO_PORT="${FENGHUO_PORT:-17888}"
export FENGHUO_DATA_DIR="$HOME/Library/Application Support/Fenghuo"
mkdir -p "$FENGHUO_DATA_DIR"

"$CONTENTS_DIR/Helpers/Services/Fenghuo.Server" &
SERVER_PID=$!
trap 'kill "$SERVER_PID" 2>/dev/null || true' EXIT
sleep 2
open "http://127.0.0.1:${FENGHUO_PORT}/admin/"
wait "$SERVER_PID"
LAUNCHER
chmod +x "$APP_BUNDLE/Contents/MacOS/Fenghuo"

echo "=== [5/5] Developer ID 签名、Hardened Runtime 公证与 DMG 封装 ==="
if [[ -n "$SIGN_IDENTITY" ]]; then
  ENTITLEMENTS="$ROOT_DIR/Build/macOS/entitlements.plist"
  find "$APP_BUNDLE/Contents/Helpers" -type f \( -perm +111 -o -name "*.dylib" \) -print0 | while IFS= read -r -d '' bin; do
    codesign --force --options runtime --timestamp --entitlements "$ENTITLEMENTS" --sign "$SIGN_IDENTITY" "$bin"
  done
  codesign --force --deep --options runtime --timestamp --entitlements "$ENTITLEMENTS" --sign "$SIGN_IDENTITY" "$APP_BUNDLE"
  codesign --verify --deep --strict --verbose=2 "$APP_BUNDLE"

  hdiutil create -volname "四境烽火" -srcfolder "$APP_BUNDLE" -ov -format UDZO "$DMG_PATH"
  codesign --force --timestamp --sign "$SIGN_IDENTITY" "$DMG_PATH"

  if [[ -n "$NOTARY_PROFILE" ]]; then
    xcrun notarytool submit "$DMG_PATH" --keychain-profile "$NOTARY_PROFILE" --wait
    xcrun stapler staple "$DMG_PATH"
  fi
else
  echo "提示：未设置 APPLE_DEVELOPER_ID_APP，已生成未签名的本地开发版 .app：$APP_BUNDLE"
  echo "正式分发时请设置 APPLE_DEVELOPER_ID_APP=\"Developer ID Application: Your Name (TEAMID)\" 与 APPLE_NOTARY_PROFILE 后重新执行。"
fi

echo "✅ macOS Apple Silicon (osx-arm64) 打包完成：$APP_BUNDLE"
