#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")/../.."
export PATH="$HOME/.dotnet:$PATH"

if [[ -n "${FENGHUO_MAC_BUILD:-}" && "$FENGHUO_MAC_BUILD" != /* ]]; then
 export FENGHUO_MAC_BUILD="$PWD/$FENGHUO_MAC_BUILD"
fi

# A Finder launch does not source the user's shell or nvm. Package a standalone
# Apple Silicon Node, never a Homebrew executable linked to local libraries.
node_bin="${FENGHUO_NODE_BIN:-$(command -v node || true)}"
nvm_dir="${NVM_DIR:-$HOME/.nvm}"
if [[ -z "$node_bin" && -r "$nvm_dir/alias/default" ]]; then
 version="$(cat "$nvm_dir/alias/default")"
 node_bin="$nvm_dir/versions/node/v${version#v}/bin/node"
fi
if [[ ! -x "$node_bin" ]]; then
 echo "请用 FENGHUO_NODE_BIN 指定独立的 arm64 Node 可执行文件。" >&2
 exit 1
fi
node_bin="$("$node_bin" -p 'process.execPath')"
export PATH="$(dirname "$node_bin"):$PATH"
if [[ "$("$node_bin" -p 'process.arch')" != arm64 ]] ||
   [[ -n "$(otool -L "$node_bin" | awk 'NR>1 && $1 !~ /^\/(usr\/lib|System\/Library)\// {print $1}')" ]]; then
 echo "当前 Node 不适合独立分发，请用 FENGHUO_NODE_BIN 指定官方 arm64 二进制。" >&2
 exit 1
fi

app="${FENGHUO_MAC_BUILD:-$PWD/Build/Fenghuo.app}"
if [[ "$app" != *.app || -L "$app" || -L Build/LocalService ]]; then
 echo "请指定本机常规 .app 目录。应用和服务目录不能使用链接。" >&2
 exit 1
fi
check_files() { python3 -B Build/macOS/stage-helpers.py "$@"; }
if [[ -e "$app" ]]; then
 check_files inspect "$app"
 if pgrep -f -x "$app/Contents/MacOS/Fenghuo" >/dev/null ||
    lsof -t "$app/Contents/MacOS/Fenghuo" >/dev/null 2>&1;then
  echo "应用仍在运行，原件已保留。请将 FENGHUO_MAC_BUILD 指向另一份输出。" >&2
  exit 1
 fi
fi
mkdir -p "$(dirname "$app")"
work="$(mktemp -d "$(dirname "$app")/.fenghuo.XXXXXX")"
candidate="$work/Fenghuo.app"
# Never patch a signed application in place. Keep the original available
# until the complete replacement, license and dependencies pass verification.
if [[ "${1:-}" == --bundle-only ]];then
 check_files clone "$app" "$candidate"
else
 (cd Dashboard && npm ci --prefer-offline --no-audit --no-fund && npm run build)
 (cd Adapters/DyHub && npm ci --prefer-offline --no-audit --no-fund && npm run build)
 dotnet publish Server/Fenghuo.Server -c Release -r osx-arm64 --self-contained true -p:PublishSingleFile=false -o Build/LocalService
 FENGHUO_MAC_BUILD="$candidate" "${UNITY_EDITOR:-/Applications/Unity/Hub/Editor/2022.3.62f3c1/Unity.app/Contents/MacOS/Unity}" -batchmode -quit -projectPath "$PWD/Game" -executeMethod PassBuild.Mac -logFile "$PWD/Build/UnityBuild.log"
fi
test -x "$candidate/Contents/MacOS/Fenghuo"
check_files roster "$candidate"
check_files prepare "$candidate"
helpers="$candidate/Contents/Helpers"
svc="$helpers/Services"
adp="$helpers/Adapters/DyHub"
runtime="$helpers/Runtime"
test -x "$svc/Fenghuo.Server"
mkdir -p "$runtime"
(cd "$adp" && npm ci --omit=dev --ignore-scripts --prefer-offline --no-audit --no-fund)
cp -L "$node_bin" "$runtime/node"
cp "$(dirname "$node_bin")/../LICENSE" "$runtime/LICENSE.node"
# Resolve the module with the same limited PATH as Finder.
(cd "$adp/dist" && env -i PATH=/usr/bin:/bin "$runtime/node" --input-type=module -e 'import ws from "ws"; if (typeof ws !== "function") process.exit(1)')
cmp Adapters/DyHub/dist/index.js "$adp/dist/index.js"
cmp Build/LocalService/Fenghuo.Server.dll "$svc/Fenghuo.Server.dll"
cmp Dashboard/dist/index.html "$svc/Dashboard/dist/index.html"
check_files verify "$candidate"
codesign --force --deep -s - "$candidate"
codesign --verify --deep --strict "$candidate"
check_files verify "$candidate"
# Rename within a single volume. Restore on an interrupted or failed swap.
previous="$work/previous.package"
undo_swap() {
 if [[ -e "$previous" && ! -e "$app" ]];then mv "$previous" "$app";fi
}
trap undo_swap EXIT
if [[ -e "$app" ]];then mv "$app" "$previous";fi
mv "$candidate" "$app"
trap - EXIT
if [[ -d "$previous" ]];then echo "已保留旧应用 $previous";fi
echo "应用已签名并核验 $app"
