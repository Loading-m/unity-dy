using System;
using System.Diagnostics;
using System.IO;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace Fenghuo.Game.Core
{
    /// <summary>
    /// Cross-platform child process manager for Windows (win-x64 .exe) and macOS Apple Silicon (osx-arm64 .app).
    /// Launches bundled local .NET 10 Server and optional DyHub adapter automatically on double-click launch.
    /// </summary>
    public sealed class PlatformProcessManager : IDisposable
    {
        private Process _serverProcess;
        private Process _adapterProcess;

        public string ServerHttpBaseUrl { get; }
        public string ServerWsBattleUrl { get; }

        public PlatformProcessManager(int port = 17888)
        {
            ServerHttpBaseUrl = $"http://127.0.0.1:{port}";
            ServerWsBattleUrl = $"ws://127.0.0.1:{port}/ws/battle";
        }

        public static string GetStandardDataDirectory()
        {
            var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            if (!string.IsNullOrEmpty(appData))
            {
                var dir = Path.Combine(appData, "Fenghuo");
                Directory.CreateDirectory(dir);
                return dir;
            }
            return Application.persistentDataPath;
        }

        public void StartBundledLocalServer(int port = 17888)
        {
            if (_serverProcess != null && !_serverProcess.HasExited) return;

            using(var client=new System.Net.Sockets.TcpClient()){
                try{client.Connect(System.Net.IPAddress.Loopback,port);return;}
                catch(System.Net.Sockets.SocketException){ }
            }
            var exePath = ResolveBundledServerBinary();
            if (string.IsNullOrEmpty(exePath) || !File.Exists(exePath))
            {
                Debug.Log($"[Fenghuo] Bundled local server binary not found at '{exePath}'. Assuming external/dev server at {ServerHttpBaseUrl}.");
                return;
            }

            var psi = new ProcessStartInfo
            {
                FileName = exePath,
                WorkingDirectory = Path.GetDirectoryName(exePath) ?? AppContext.BaseDirectory,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = false,
                RedirectStandardError = false
            };
            psi.Environment["FENGHUO_PORT"] = port.ToString();

            _serverProcess = Process.Start(psi);
            Debug.Log($"[Fenghuo] Started local .NET 10 server (PID={_serverProcess?.Id}) on port {port}");
        }

        public void StartBundledAdapter(string adapterName = "DyHub")
        {
            if (_adapterProcess != null && !_adapterProcess.HasExited) return;

            var scriptPath = ResolveBundledAdapterEntry(adapterName);
            if (string.IsNullOrEmpty(scriptPath) || !File.Exists(scriptPath))
            {
                Debug.Log($"[Fenghuo] Adapter '{adapterName}' entry not found at '{scriptPath}'. Skipping auto-spawn.");
                return;
            }

            var nodeBin = ResolveBundledNodeBinary();
            var psi = new ProcessStartInfo
            {
                FileName = nodeBin,
                Arguments = $"\"{scriptPath}\"",
                WorkingDirectory = Path.GetDirectoryName(scriptPath) ?? AppContext.BaseDirectory,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            psi.Environment["FENGHUO_INGEST_WS"] = ServerWsBattleUrl.Replace("/ws/battle", "/ws/ingest");

            _adapterProcess = Process.Start(psi);
            Debug.Log($"[Fenghuo] Started pluggable adapter '{adapterName}' (PID={_adapterProcess?.Id})");
        }

        public void OpenAdminDashboardInBrowser()
        {
            Application.OpenURL($"{ServerHttpBaseUrl}/admin/");
        }

        private static string ResolveBundledServerBinary()
        {
#if UNITY_EDITOR_OSX
            return Path.GetFullPath(Path.Combine(Application.dataPath, "../../Build/LocalService/Fenghuo.Server"));
#elif UNITY_STANDALONE_OSX
            // Inside 四境烽火.app/Contents/Helpers/Fenghuo.Server
            var contentsDir = Application.dataPath;
            return Path.Combine(contentsDir, "Helpers", "Services", "Fenghuo.Server");
#else
            // Alongside 四境烽火.exe -> Services/Fenghuo.Server.exe
            var rootDir = Directory.GetParent(Application.dataPath)?.FullName ?? Application.dataPath;
            return Path.Combine(rootDir, "Services", "Fenghuo.Server.exe");
#endif
        }

        private static string ResolveBundledAdapterEntry(string adapterName)
        {
#if UNITY_STANDALONE_OSX || UNITY_EDITOR_OSX
            var contentsDir = Application.dataPath;
            return Path.Combine(contentsDir, "Helpers", "Adapters", adapterName, "dist", "index.js");
#else
            var rootDir = Directory.GetParent(Application.dataPath)?.FullName ?? Application.dataPath;
            return Path.Combine(rootDir, "Adapters", adapterName, "dist", "index.js");
#endif
        }

        private static string ResolveBundledNodeBinary()
        {
#if UNITY_STANDALONE_OSX || UNITY_EDITOR_OSX
            var contentsDir = Application.dataPath;
            var bundled = Path.Combine(contentsDir, "Helpers", "Runtime", "node");
            return File.Exists(bundled) ? bundled : "node";
#else
            var rootDir = Directory.GetParent(Application.dataPath)?.FullName ?? Application.dataPath;
            var bundled = Path.Combine(rootDir, "Runtime", "node.exe");
            return File.Exists(bundled) ? bundled : "node";
#endif
        }

        public void Dispose()
        {
            TryKill(_adapterProcess);
            TryKill(_serverProcess);
            _adapterProcess = null;
            _serverProcess = null;
        }

        private static void TryKill(Process proc)
        {
            if (proc == null) return;
            try
            {
                if (!proc.HasExited) proc.Kill();
                proc.Dispose();
            }
            catch
            {
                // ignore cleanup errors on shutdown
            }
        }
    }
}
