using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Threading;
using UnityEditor;

namespace XRWebview.Editor
{
    /// <summary>
    /// Starts a headless Chrome on a free 127.0.0.1 port with a throwaway profile and kills it again.
    /// Only processes whose command line contains this launcher's unique profile dir name are ever killed.
    /// Cleanup runs on Stop/Dispose, play mode exit, before assembly reload and editor quit; a PID file under
    /// Temp/ lets the next editor session kill leftovers of a crash.
    /// </summary>
    public sealed class ChromeLauncher : IDisposable
    {
        public const string DefaultChromePath = "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome";

        static readonly List<ChromeLauncher> Active = new List<ChromeLauncher>();
        static string PidDir => Path.Combine(Path.GetDirectoryName(UnityEngine.Application.dataPath), "Temp");
        // One PID file per launcher, so every live launcher stays covered after a crash.
        string PidFilePath => Path.Combine(PidDir, "XRWebview.chrome." + ChromeLauncherLogic.ProfileMarker(profileDir) + ".pid");

        Process process;
        string profileDir;

        /// <summary>HTTP debug endpoint, e.g. http://127.0.0.1:9222. Pass to CdpBackend.</summary>
        public string Endpoint { get; private set; }
        public bool IsRunning => process != null && !process.HasExited;

        /// <summary>Attach mode: no Chrome is launched, the given endpoint is only exposed. Stop does nothing.</summary>
        public static ChromeLauncher Attach(string endpoint) => new ChromeLauncher { Endpoint = endpoint.TrimEnd('/') };

        /// <summary>Launches Chrome and blocks until /json/version answers. Throws if it does not.</summary>
        public static ChromeLauncher Launch(string chromePath = DefaultChromePath, int timeoutMs = 15000)
        {
            KillLeftovers();
            var l = new ChromeLauncher();
            l.StartProcess(chromePath, timeoutMs);
            return l;
        }

        volatile bool stopping;
        readonly System.Text.StringBuilder stderrTail = new System.Text.StringBuilder();

        void StartProcess(string chromePath, int timeoutMs)
        {
            int port = ChromeLauncherLogic.FindFreePort();
            profileDir = ChromeLauncherLogic.NewProfileDir(Path.GetTempPath().TrimEnd('/'));
            var psi = new ProcessStartInfo(chromePath)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            foreach (var a in new[] { "--headless=new", "--remote-debugging-port=" + port, "--user-data-dir=" + profileDir,
                                      "--no-first-run", "--no-default-browser-check", "about:blank" })
                psi.ArgumentList.Add(a);
            Active.Add(this); // registered before anything can fail, so Stop() always cleans up
            try
            {
                process = Process.Start(psi);
                // Drain output so Chrome never blocks on a full pipe.
                process.OutputDataReceived += (_, __) => { };
                process.ErrorDataReceived += (_, e) => { if (e.Data != null) lock (stderrTail) { stderrTail.Append(e.Data).Append(' '); if (stderrTail.Length > 400) stderrTail.Remove(0, stderrTail.Length - 400); } };
                process.EnableRaisingEvents = true;
                var watched = process;
                process.Exited += (_, __) =>
                {
                    if (stopping) return;
                    string stderr;
                    lock (stderrTail) stderr = stderrTail.ToString().Trim();
                    UnityEngine.Debug.LogWarning("Chrome exited unexpectedly with code " + watched.ExitCode + ". stderr: " + stderr);
                };
                process.BeginOutputReadLine();
                process.BeginErrorReadLine();
                Directory.CreateDirectory(PidDir);
                File.WriteAllText(PidFilePath, ChromeLauncherLogic.FormatPidFile(process.Id, profileDir));
                Endpoint = "http://127.0.0.1:" + port;

                if (!WaitUntilReady(timeoutMs))
                {
                    string stderr;
                    lock (stderrTail) stderr = stderrTail.ToString().Trim();
                    throw new TimeoutException(IsRunning
                        ? "Chrome is running but did not answer " + Endpoint + "/json/version within " + timeoutMs + " ms"
                        : "Chrome exited with code " + process.ExitCode + " before it answered " + Endpoint + "/json/version. stderr: " + stderr);
                }
            }
            catch (Exception)
            {
                Stop();
                throw;
            }
        }

        bool WaitUntilReady(int timeoutMs)
        {
            var sw = Stopwatch.StartNew();
            using (var http = new HttpClient { Timeout = TimeSpan.FromSeconds(2) })
            {
                while (sw.ElapsedMilliseconds < timeoutMs && IsRunning)
                {
                    try
                    {
                        var t = http.GetStringAsync(Endpoint + "/json/version");
                        if (t.Wait(2500) && !t.IsFaulted) return true;
                    }
                    catch (Exception) { }
                    Thread.Sleep(100);
                }
            }
            return false;
        }

        public void Stop()
        {
            if (profileDir == null) return; // attach mode or already stopped
            stopping = true;
            KillByMarker(ChromeLauncherLogic.ProfileMarker(profileDir));
            try { process?.Dispose(); } catch (Exception) { }
            process = null;
            DeleteDir(profileDir);
            try { File.Delete(PidFilePath); } catch (Exception) { }
            profileDir = null;
            Active.Remove(this);
        }

        public void Dispose() => Stop();

        public static void StopAll()
        {
            foreach (var l in Active.ToArray()) l.Stop();
        }

        /// <summary>Kills Chrome processes of a previous (crashed) session, identified by its profile dir name. Active launchers are left alone.</summary>
        public static void KillLeftovers()
        {
            if (!Directory.Exists(PidDir)) return;
            foreach (string path in Directory.GetFiles(PidDir, "XRWebview.chrome.*.pid"))
            {
                if (ChromeLauncherLogic.TryParsePidFile(File.ReadAllText(path), out _, out string dir))
                {
                    if (Active.Exists(a => a.profileDir == dir)) continue;
                    // Matching on the command line (not the PID) makes PID reuse harmless.
                    KillByMarker(ChromeLauncherLogic.ProfileMarker(dir));
                    DeleteDir(dir);
                }
                File.Delete(path);
            }
        }

        // pkill -f matches the full command line, which includes --user-data-dir=<profile> for the main and helper processes.
        static void KillByMarker(string marker)
        {
            Run("/usr/bin/pkill", "-TERM", "-f", marker);
            for (int i = 0; i < 20 && Run("/usr/bin/pgrep", "-f", marker) == 0; i++) Thread.Sleep(100);
            Run("/usr/bin/pkill", "-KILL", "-f", marker);
        }

        static int Run(string exe, params string[] args)
        {
            var psi = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true };
            foreach (var a in args) psi.ArgumentList.Add(a);
            using (var p = Process.Start(psi))
            {
                p.WaitForExit();
                return p.ExitCode;
            }
        }

        static void DeleteDir(string dir)
        {
            for (int i = 0; i < 10; i++)
            {
                try { if (Directory.Exists(dir)) Directory.Delete(dir, true); return; }
                catch (Exception) { Thread.Sleep(100); }
            }
        }

        [InitializeOnLoadMethod]
        static void Hook()
        {
            // Asset import workers are Unity processes of their own that load this assembly too. They share the project's Temp folder, so
            // their KillLeftovers would kill the Chrome of the Editor that is running tests (#48).
            if (AssetDatabase.IsAssetImportWorkerProcess()) return;
            KillLeftovers();
            AssemblyReloadEvents.beforeAssemblyReload += StopAll;
            EditorApplication.quitting += StopAll;
            EditorApplication.playModeStateChanged += s => { if (s == PlayModeStateChange.ExitingPlayMode) StopAll(); };
        }
    }
}
