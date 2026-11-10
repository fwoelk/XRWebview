using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;

namespace XRChromeWebview.Editor
{
    /// <summary>Pure helpers of <see cref="ChromeLauncher"/> (no process or file side effects).</summary>
    public static class ChromeLauncherLogic
    {
        const string Prefix = "xrchromewebview-profile-";
        static readonly Regex Leaf = new Regex("^" + Prefix + "[0-9a-f]{32}$");

        public static int FindFreePort()
        {
            var l = new TcpListener(IPAddress.Loopback, 0);
            l.Start();
            try { return ((IPEndPoint)l.LocalEndpoint).Port; }
            finally { l.Stop(); }
        }

        public static string NewProfileDir(string tempRoot) =>
            Path.Combine(tempRoot, Prefix + Guid.NewGuid().ToString("N"));

        /// <summary>Unique leaf name of the profile dir; used to find the launcher's own processes by command line.</summary>
        public static string ProfileMarker(string profileDir) => Path.GetFileName(profileDir);

        public static string FormatPidFile(int pid, string profileDir) => pid + "\n" + profileDir;

        /// <summary>Accepts only content that names a profile dir created by this launcher.</summary>
        public static bool TryParsePidFile(string content, out int pid, out string profileDir)
        {
            pid = 0;
            profileDir = null;
            if (string.IsNullOrEmpty(content)) return false;
            var lines = content.Split('\n');
            if (lines.Length != 2 || !int.TryParse(lines[0].Trim(), out pid)) return false;
            string dir = lines[1].Trim();
            if (!Leaf.IsMatch(Path.GetFileName(dir))) return false;
            profileDir = dir;
            return true;
        }
    }
}
