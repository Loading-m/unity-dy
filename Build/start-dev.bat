@echo off
chcp 65001 >nul
set FENGHUO_PORT=17888
echo 🔥 正在启动《四境烽火》本机国战服务 (http://127.0.0.1:17888)...
echo    - 主播中控后台: http://127.0.0.1:17888/admin/
cd /d "%~dp0.."
dotnet run --project Server\Fenghuo.Server\Fenghuo.Server.csproj
