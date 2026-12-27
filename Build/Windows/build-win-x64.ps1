# 《四境烽火》Windows x64 (win-x64) 独立打包脚本
# 交付目录结构：四境烽火/ (四境烽火.exe + Fenghuo_Data/ + Services/ + Adapters/ + Runtime/ + Resources/)

$ErrorActionPreference = "Stop"
$Root = Resolve-Path "$PSScriptRoot\..\.."
$OutDir = Join-Path $Root "Build\Windows\dist\四境烽火"

if (Test-Path $OutDir) { Remove-Item $OutDir -Recurse -Force }
New-Item -ItemType Directory -Path "$OutDir\Services","$OutDir\Adapters\DyHub","$OutDir\Runtime","$OutDir\Resources\Dashboard" | Out-Null

Write-Host "=== [1/4] 发布自包含 .NET 10 服务 (win-x64) ==="
dotnet publish "$Root\Server\Fenghuo.Server\Fenghuo.Server.csproj" `
  -c Release -r win-x64 --self-contained true `
  -o "$OutDir\Services"

Write-Host "=== [2/4] 构建 Vue 3 中控后台与双端预览 ==="
Push-Location "$Root\Dashboard"
npm run build
Pop-Location
Copy-Item "$Root\Dashboard\dist\*" "$OutDir\Resources\Dashboard" -Recurse -Force

Write-Host "=== [3/4] 构建独立进程弹幕适配器 ==="
Push-Location "$Root\Adapters\DyHub"
npm run build
Pop-Location
Copy-Item "$Root\Adapters\DyHub\dist","$Root\Adapters\DyHub\package.json" "$OutDir\Adapters\DyHub" -Recurse -Force

Write-Host "=== [4/4] 生成 Windows 一键启动器（与 Unity 导出的 四境烽火.exe 协同） ==="
@"
@echo off
chcp 65001 >nul
set FENGHUO_PORT=17888
start "" /B "%~dp0Services\Fenghuo.Server.exe"
timeout /t 2 /nobreak >nul
start "" "http://127.0.0.1:17888/admin/"
"@ | Out-File -FilePath "$OutDir\启动四境烽火.bat" -Encoding UTF8

Write-Host "✅ Windows x64 构建目录已生成：$OutDir"
Write-Host "提示：在 Unity 6.3 LTS 中执行 Build Settings -> Windows x64 输出 四境烽火.exe 至该目录即可完成最终合成。"
