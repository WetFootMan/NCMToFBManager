// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.NetworkInformation;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace NcmToFBManager
{
    internal sealed class Detection
    {
        public string NcmExe = "";
        public string NcmVersion = "";
        public string FoobarExe = "";
        public string FoobarVersion = "";
        public string FoobarProfileRoot = "";
        public string BetterNcmRoot = "";
        public bool FoobarPortable;
        public bool NcmRunning;
        public bool FoobarRunning;
        public bool BridgeListening;
        public bool LoaderInstalled;
        public bool LoaderMatches;
        public bool PluginInstalled;
        public bool PluginMatches;
        public bool ComponentInstalled;
        public bool ComponentMatches;

        public string NcmDir { get { return string.IsNullOrEmpty(NcmExe) ? "" : Path.GetDirectoryName(NcmExe); } }
        public string LoaderPath { get { return string.IsNullOrEmpty(NcmExe) ? "" : Path.Combine(Path.GetDirectoryName(NcmExe), "msimg32.dll"); } }
        public string PluginZipPath { get { return string.IsNullOrEmpty(BetterNcmRoot) ? "" : Path.Combine(BetterNcmRoot, "plugins", "NCMFoobarPCMBridge.plugin"); } }
        public string PluginRuntimeDir { get { return string.IsNullOrEmpty(BetterNcmRoot) ? "" : Path.Combine(BetterNcmRoot, "plugins_runtime", "NCMFoobarPCMBridge"); } }
        public string ComponentDir { get { return string.IsNullOrEmpty(FoobarProfileRoot) ? "" : Path.Combine(FoobarProfileRoot, "user-components-x64", "foo_ncm_pcm_bridge"); } }
        public string ComponentPath { get { return string.IsNullOrEmpty(ComponentDir) ? "" : Path.Combine(ComponentDir, "foo_ncm_pcm_bridge.dll"); } }

        public string NcmDisplayVersion
        {
            get
            {
                if (string.Equals(NcmVersion, BridgeService.VerifiedNcmFileVersion, StringComparison.OrdinalIgnoreCase))
                    return BridgeService.VerifiedNcmDisplay;
                return NcmVersion;
            }
        }

        public bool NcmVersionSupported
        {
            get
            {
                return string.Equals(NcmVersion, BridgeService.VerifiedNcmFileVersion, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(NcmVersion, BridgeService.VerifiedNcmDisplay, StringComparison.OrdinalIgnoreCase);
            }
        }

        public bool FoobarVersionSupported
        {
            get
            {
                return string.Equals(FoobarVersion, BridgeService.VerifiedFoobarVersion, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(FoobarVersion, "2.25.10", StringComparison.OrdinalIgnoreCase);
            }
        }
    }

    internal sealed class ManagerSettings
    {
        public string NcmExe = "";
        public string FoobarExe = "";
        public string FoobarProfileRoot = "";
        public string BetterNcmRoot = "";
        public bool CloseNcmOnExit;
        public bool CloseFoobarOnExit;
        public bool LinkClosePlayers;
        public bool AutoEnableOnStart = true;
        public bool DisableBridgeOnExit = true;
        public bool LockMasterVolume = true;
        public float MasterVolumePercent = 55.0f;
        public bool MasterMuted;
        public float ReferenceSplDb = 85.0f;
    }

    internal sealed class StateRecord
    {
        public string Id = "";
        public string TargetPath = "";
        public string Mode = "created";
        public string BackupPath = "";
        public string InstalledSha = "";
    }

    internal static class BridgeService
    {
        public const string VerifiedNcmDisplay = "3.1.38.205386";
        public const string VerifiedNcmFileVersion = "3.1.38.8778";
        public const string VerifiedFoobarVersion = "2.25.10.0";
        public const string DefaultBetterNcmRoot = "C:\\betterncm";
        public const int BridgePort = 37391;

        public static string DataRootOverride = "";

        private static string DataRoot
        {
            get
            {
                if (!string.IsNullOrEmpty(DataRootOverride)) return DataRootOverride;
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FiosLivetube-NCMtoFB", "manager");
            }
        }

        public static string SettingsPath { get { return Path.Combine(DataRoot, "settings.txt"); } }
        public static string StatePath { get { return Path.Combine(DataRoot, "state.txt"); } }
        public static string BackupRoot { get { return Path.Combine(DataRoot, "backups"); } }
        public static string ToolsDir { get { return Path.Combine(DataRoot, "tools"); } }
        public static string BridgeDisabledMarkerPath { get { return Path.Combine(DataRoot, "bridge.disabled"); } }

        public static bool IsBridgeEnabled()
        {
            return !File.Exists(BridgeDisabledMarkerPath);
        }

        public static void SetBridgeEnabled(bool enabled)
        {
            try
            {
                Directory.CreateDirectory(DataRoot);
                if (enabled)
                {
                    if (File.Exists(BridgeDisabledMarkerPath)) File.Delete(BridgeDisabledMarkerPath);
                    FoobarControlClient.SetBridgeEnabled(true);
                }
                else
                {
                    File.WriteAllText(BridgeDisabledMarkerPath, "disabled" + Environment.NewLine, new UTF8Encoding(false));
                    FoobarControlClient.SetBridgeEnabled(false);
                    int liveUnmuted;
                    int regCleared;
                    AudioSessions.RepairCloudMusicAudio(out liveUnmuted, out regCleared);
                }
            }
            catch { }
        }

        public static string DiagnosticsRoot
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FiosLivetube-NCMtoFB", "diagnostics"); }
        }

        public static string CapturesRoot { get { return Path.Combine(DiagnosticsRoot, "captures"); } }
        public static string CaptureMarkerPath { get { return Path.Combine(DiagnosticsRoot, "capture.active"); } }
        public static string BridgeLogPath { get { return Path.Combine(DiagnosticsRoot, "bridge-events.jsonl"); } }

        public static ManagerSettings LoadSettings()
        {
            ManagerSettings s = new ManagerSettings();
            try
            {
                if (File.Exists(SettingsPath))
                {
                    foreach (string line in File.ReadAllLines(SettingsPath, Encoding.UTF8))
                    {
                        int i = line.IndexOf('=');
                        if (i <= 0) continue;
                        string k = line.Substring(0, i).Trim();
                        string v = line.Substring(i + 1).Trim();
                        if (k == "NcmExe") s.NcmExe = v;
                        else if (k == "FoobarExe") s.FoobarExe = v;
                        else if (k == "FoobarProfileRoot") s.FoobarProfileRoot = v;
                        else if (k == "BetterNcmRoot") s.BetterNcmRoot = v;
                        else if (k == "CloseNcmOnExit") s.CloseNcmOnExit = string.Equals(v, "true", StringComparison.OrdinalIgnoreCase) || v == "1";
                        else if (k == "CloseFoobarOnExit") s.CloseFoobarOnExit = string.Equals(v, "true", StringComparison.OrdinalIgnoreCase) || v == "1";
                        else if (k == "LinkClosePlayers") s.LinkClosePlayers = string.Equals(v, "true", StringComparison.OrdinalIgnoreCase) || v == "1";
                        else if (k == "AutoEnableOnStart") s.AutoEnableOnStart = !(string.Equals(v, "false", StringComparison.OrdinalIgnoreCase) || v == "0");
                        else if (k == "DisableBridgeOnExit") s.DisableBridgeOnExit = !(string.Equals(v, "false", StringComparison.OrdinalIgnoreCase) || v == "0");
                        else if (k == "LockMasterVolume") s.LockMasterVolume = !(string.Equals(v, "false", StringComparison.OrdinalIgnoreCase) || v == "0");
                        else if (k == "MasterVolumePercent")
                        {
                            float f;
                            if (float.TryParse(v, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out f))
                                s.MasterVolumePercent = Math.Max(0.0f, Math.Min(100.0f, f));
                        }
                        else if (k == "MasterMuted") s.MasterMuted = string.Equals(v, "true", StringComparison.OrdinalIgnoreCase) || v == "1";
                        else if (k == "ReferenceSplDb")
                        {
                            float f;
                            if (float.TryParse(v, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out f))
                                s.ReferenceSplDb = Math.Max(60.0f, Math.Min(120.0f, f));
                        }
                    }
                }
            }
            catch { }
            return s;
        }

        public static void SaveSettings(ManagerSettings s)
        {
            try
            {
                Directory.CreateDirectory(DataRoot);
                string[] lines = new string[]
                {
                    "NcmExe=" + (s.NcmExe ?? ""),
                    "FoobarExe=" + (s.FoobarExe ?? ""),
                    "FoobarProfileRoot=" + (s.FoobarProfileRoot ?? ""),
                    "BetterNcmRoot=" + (s.BetterNcmRoot ?? ""),
                    "CloseNcmOnExit=" + (s.CloseNcmOnExit ? "true" : "false"),
                    "CloseFoobarOnExit=" + (s.CloseFoobarOnExit ? "true" : "false"),
                    "LinkClosePlayers=" + (s.LinkClosePlayers ? "true" : "false"),
                    "AutoEnableOnStart=" + (s.AutoEnableOnStart ? "true" : "false"),
                    "DisableBridgeOnExit=" + (s.DisableBridgeOnExit ? "true" : "false"),
                    "LockMasterVolume=" + (s.LockMasterVolume ? "true" : "false"),
                    "MasterVolumePercent=" + Math.Max(0.0f, Math.Min(100.0f, s.MasterVolumePercent)).ToString("F1", System.Globalization.CultureInfo.InvariantCulture),
                    "MasterMuted=" + (s.MasterMuted ? "true" : "false"),
                    "ReferenceSplDb=" + Math.Max(60.0f, Math.Min(120.0f, s.ReferenceSplDb)).ToString("F1", System.Globalization.CultureInfo.InvariantCulture)
                };
                File.WriteAllLines(SettingsPath, lines, new UTF8Encoding(false));
            }
            catch { }
        }

        public static Detection Detect(string ncmOverride, string foobarOverride, string profileOverride, string betterOverride)
        {
            Detection d = new Detection();
            d.NcmExe = PickExistingExe(ncmOverride, AutoFindNcm());
            d.FoobarExe = PickExistingExe(foobarOverride, AutoFindFoobar());
            if (d.NcmExe.Length > 0) d.NcmVersion = GetFileVersion(d.NcmExe);
            if (d.FoobarExe.Length > 0) d.FoobarVersion = GetFileVersion(d.FoobarExe);
            if (d.FoobarExe.Length > 0)
            {
                string fbDir = Path.GetDirectoryName(d.FoobarExe);
                d.FoobarPortable = File.Exists(Path.Combine(fbDir, "portable_mode_enabled"));
            }
            if (!string.IsNullOrWhiteSpace(profileOverride))
                d.FoobarProfileRoot = profileOverride.Trim();
            else
                d.FoobarProfileRoot = AutoProfileRoot(d.FoobarExe, d.FoobarPortable);
            d.BetterNcmRoot = string.IsNullOrWhiteSpace(betterOverride) ? DefaultBetterNcmRoot : betterOverride.Trim();

            d.NcmRunning = HasProcess("cloudmusic");
            d.FoobarRunning = HasProcess("foobar2000");
            d.BridgeListening = IsPortListening(BridgePort);

            if (d.NcmExe.Length > 0)
            {
                d.LoaderInstalled = File.Exists(d.LoaderPath);
                if (d.LoaderInstalled)
                {
                    try { d.LoaderMatches = string.Equals(Payloads.Sha256File(d.LoaderPath), Payloads.BetterNcmSha, StringComparison.OrdinalIgnoreCase); }
                    catch { }
                }
            }

            string mainPath = d.PluginRuntimeDir.Length > 0 ? Path.Combine(d.PluginRuntimeDir, "main.js") : "";
            string manifestPath = d.PluginRuntimeDir.Length > 0 ? Path.Combine(d.PluginRuntimeDir, "manifest.json") : "";
            string metaPath = d.PluginRuntimeDir.Length > 0 ? Path.Combine(d.PluginRuntimeDir, ".plugin.path.meta") : "";
            if (d.PluginZipPath.Length > 0)
            {
                d.PluginInstalled = File.Exists(d.PluginZipPath) && File.Exists(mainPath) && File.Exists(manifestPath) && File.Exists(metaPath);
                if (d.PluginInstalled)
                {
                    try
                    {
                        string metaText = File.ReadAllText(metaPath, Encoding.UTF8).Trim();
                        byte[] expectedMain = PatchedMainJs(d.FoobarExe);
                        byte[] expectedZip = BuildPluginZip(expectedMain);
                        d.PluginMatches =
                            string.Equals(Payloads.Sha256File(d.PluginZipPath), Payloads.Sha256(expectedZip), StringComparison.OrdinalIgnoreCase)
                            && string.Equals(Payloads.Sha256File(mainPath), Payloads.Sha256(expectedMain), StringComparison.OrdinalIgnoreCase)
                            && string.Equals(Payloads.Sha256File(manifestPath), Payloads.ManifestJsonSha, StringComparison.OrdinalIgnoreCase)
                            && string.Equals(metaText, Payloads.PluginMeta, StringComparison.Ordinal);
                    }
                    catch { }
                }
            }

            if (d.ComponentPath.Length > 0)
            {
                d.ComponentInstalled = File.Exists(d.ComponentPath);
                if (d.ComponentInstalled)
                {
                    try { d.ComponentMatches = string.Equals(Payloads.Sha256File(d.ComponentPath), Payloads.ComponentDllSha, StringComparison.OrdinalIgnoreCase); }
                    catch { }
                }
            }
            return d;
        }

        private static string AutoProfileRoot(string foobarExe, bool portable)
        {
            if (foobarExe.Length > 0 && portable) return Path.Combine(Path.GetDirectoryName(foobarExe), "profile");
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "foobar2000-v2");
        }

        private static string PickExistingExe(string preferred, string fallback)
        {
            string p = NormalizeExe(preferred);
            if (p.Length > 0 && File.Exists(p)) return Path.GetFullPath(p);
            string f = NormalizeExe(fallback);
            if (f.Length > 0 && File.Exists(f)) return Path.GetFullPath(f);
            return "";
        }

        private static string NormalizeExe(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return "";
            string p = path.Trim();
            if (p.Length >= 2 && p.StartsWith("\"") && p.EndsWith("\"")) p = p.Substring(1, p.Length - 2).Trim();
            return p;
        }

        private static string AutoFindNcm()
        {
            string p = FindAppPath("cloudmusic.exe");
            if (p.Length > 0) return p;
            p = FindUninstallExe("cloudmusic.exe", "(\u7f51\u6613\u4e91|CloudMusic|cloudmusic)");
            if (p.Length > 0) return p;
            p = FindProcessExe("cloudmusic");
            if (p.Length > 0) return p;
            string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            string pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            return FirstExistingFile(
                Path.Combine(pf, "NetEase", "CloudMusic", "cloudmusic.exe"),
                Path.Combine(pf86, "NetEase", "CloudMusic", "cloudmusic.exe"),
                Path.Combine(pf, "CloudMusic", "cloudmusic.exe"),
                Path.Combine(pf86, "CloudMusic", "cloudmusic.exe"));
        }

        private static string AutoFindFoobar()
        {
            string p = FindAppPath("foobar2000.exe");
            if (p.Length > 0) return p;
            p = FindUninstallExe("foobar2000.exe", "foobar2000");
            if (p.Length > 0) return p;
            p = FindProcessExe("foobar2000");
            if (p.Length > 0) return p;
            string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            string pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return FirstExistingFile(
                Path.Combine(pf, "foobar2000", "foobar2000.exe"),
                Path.Combine(pf86, "foobar2000", "foobar2000.exe"),
                Path.Combine(local, "Programs", "foobar2000", "foobar2000.exe"));
        }

        private static string FirstExistingFile(params string[] candidates)
        {
            foreach (string c in candidates)
            {
                if (string.IsNullOrWhiteSpace(c)) continue;
                string p = c.Trim();
                if (File.Exists(p)) return Path.GetFullPath(p);
            }
            return "";
        }

        private static string GetFileVersion(string path)
        {
            try
            {
                FileVersionInfo v = FileVersionInfo.GetVersionInfo(path);
                return (v.FileVersion ?? "").Trim();
            }
            catch { return ""; }
        }

        private static string FindProcessExe(string processName)
        {
            try
            {
                Process[] procs = Process.GetProcessesByName(processName);
                foreach (Process p in procs)
                {
                    try
                    {
                        string path = p.MainModule.FileName;
                        if (!string.IsNullOrEmpty(path) && File.Exists(path)) return path;
                    }
                    catch { }
                    finally { p.Dispose(); }
                }
            }
            catch { }
            return "";
        }

        public static bool HasProcess(string processName)
        {
            try
            {
                Process[] procs = Process.GetProcessesByName(processName);
                bool any = procs.Length > 0;
                foreach (Process p in procs) p.Dispose();
                return any;
            }
            catch { return false; }
        }

        private static string ReadRegDefault(RegistryHive hive, RegistryView view, string subKey)
        {
            try
            {
                using (RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, view))
                using (RegistryKey key = baseKey.OpenSubKey(subKey))
                {
                    if (key == null) return "";
                    object v = key.GetValue(null);
                    return v == null ? "" : Convert.ToString(v);
                }
            }
            catch { return ""; }
        }

        private static string NormalizeCandidate(string candidate, string exeName)
        {
            if (string.IsNullOrWhiteSpace(candidate)) return "";
            string p = candidate.Trim().Trim('"');
            if (File.Exists(p) && string.Equals(Path.GetFileName(p), exeName, StringComparison.OrdinalIgnoreCase))
                return Path.GetFullPath(p);
            if (Directory.Exists(p))
            {
                string joined = Path.Combine(p, exeName);
                if (File.Exists(joined)) return Path.GetFullPath(joined);
            }
            return "";
        }

        private static string FindAppPath(string exeName)
        {
            RegistryHive[] hives = new RegistryHive[] { RegistryHive.LocalMachine, RegistryHive.CurrentUser };
            RegistryView[] views = new RegistryView[] { RegistryView.Registry64, RegistryView.Registry32 };
            foreach (RegistryHive hive in hives)
            {
                foreach (RegistryView view in views)
                {
                    string val = ReadRegDefault(hive, view, "SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\App Paths\\" + exeName);
                    string p = NormalizeCandidate(val, exeName);
                    if (p.Length > 0) return p;
                }
            }
            return "";
        }

        private static string CandidateFromDisplayIcon(string icon, string exeName)
        {
            if (string.IsNullOrWhiteSpace(icon)) return "";
            string p = icon.Trim();
            int comma = p.LastIndexOf(',');
            if (comma > 0) p = p.Substring(0, comma);
            return NormalizeCandidate(p, exeName);
        }

        private static string CandidateFromCommand(string command, string exeName)
        {
            if (string.IsNullOrWhiteSpace(command)) return "";
            string p = command.Trim();
            string token;
            if (p.StartsWith("\""))
            {
                int close = p.IndexOf('"', 1);
                token = close > 1 ? p.Substring(1, close - 1) : p.Trim('"');
            }
            else
            {
                int sp = p.IndexOf(' ');
                token = sp > 0 ? p.Substring(0, sp) : p;
            }
            if (string.IsNullOrEmpty(token)) return "";
            if (File.Exists(token))
            {
                string dir = Path.GetDirectoryName(token);
                if (dir != null)
                {
                    string joined = Path.Combine(dir, exeName);
                    if (File.Exists(joined)) return Path.GetFullPath(joined);
                }
            }
            return "";
        }

        private static string FindUninstallExe(string exeName, string namePattern)
        {
            RegistryHive[] hives = new RegistryHive[] { RegistryHive.LocalMachine, RegistryHive.CurrentUser };
            RegistryView[] views = new RegistryView[] { RegistryView.Registry64, RegistryView.Registry32 };
            string[] rootPaths = new string[]
            {
                "SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Uninstall",
                "SOFTWARE\\WOW6432Node\\Microsoft\\Windows\\CurrentVersion\\Uninstall"
            };
            foreach (RegistryHive hive in hives)
            {
                foreach (RegistryView view in views)
                {
                    foreach (string rootPath in rootPaths)
                    {
                        try
                        {
                            using (RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, view))
                            using (RegistryKey root = baseKey.OpenSubKey(rootPath))
                            {
                                if (root == null) continue;
                                foreach (string sub in root.GetSubKeyNames())
                                {
                                    try
                                    {
                                        using (RegistryKey k = root.OpenSubKey(sub))
                                        {
                                            if (k == null) continue;
                                            string name = Convert.ToString(k.GetValue("DisplayName"));
                                            if (string.IsNullOrEmpty(name)) continue;
                                            if (!Regex.IsMatch(name, namePattern, RegexOptions.IgnoreCase)) continue;

                                            string il = Convert.ToString(k.GetValue("InstallLocation"));
                                            string p = "";
                                            if (!string.IsNullOrWhiteSpace(il))
                                            {
                                                string dir = il.Trim().Trim('"');
                                                if (File.Exists(dir))
                                                {
                                                    string parent = Path.GetDirectoryName(dir);
                                                    if (parent != null) dir = parent;
                                                }
                                                string cur = dir.TrimEnd('\\', '/');
                                                for (int level = 0; level < 4 && !string.IsNullOrEmpty(cur); level++)
                                                {
                                                    p = NormalizeCandidate(cur, exeName);
                                                    if (p.Length > 0) break;
                                                    string parent = Path.GetDirectoryName(cur);
                                                    if (string.IsNullOrEmpty(parent) || string.Equals(parent, cur, StringComparison.OrdinalIgnoreCase)) break;
                                                    cur = parent;
                                                }
                                            }
                                            if (p.Length > 0) return p;

                                            p = CandidateFromDisplayIcon(Convert.ToString(k.GetValue("DisplayIcon")), exeName);
                                            if (p.Length > 0) return p;

                                            p = CandidateFromCommand(Convert.ToString(k.GetValue("UninstallString")), exeName);
                                            if (p.Length > 0) return p;
                                        }
                                    }
                                    catch { }
                                }
                            }
                        }
                        catch { }
                    }
                }
            }
            return "";
        }

        public static bool IsPortListening(int port)
        {
            try
            {
                IPEndPoint[] eps = IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners();
                foreach (IPEndPoint ep in eps)
                {
                    if (ep.Port == port) return true;
                }
            }
            catch { }
            return false;
        }

        public static string[] RunningHostNames()
        {
            List<string> names = new List<string>();
            if (HasProcess("cloudmusic")) names.Add("cloudmusic");
            if (HasProcess("foobar2000")) names.Add("foobar2000");
            return names.ToArray();
        }

        public static bool CloseHostProcesses(out string message)
        {
            return CloseSelectedHosts(true, true, 3000, out message);
        }

        private static bool CloseProcessGroup(string name, int waitMs, StringBuilder errors)
        {
            bool ok = true;
            Process[] procs = Process.GetProcessesByName(name);
            if (procs.Length == 0) return true;

            foreach (Process p in procs)
            {
                try
                {
                    if (!p.HasExited && p.MainWindowHandle != IntPtr.Zero) p.CloseMainWindow();
                }
                catch { }
            }

            Stopwatch sw = Stopwatch.StartNew();
            foreach (Process p in procs)
            {
                try
                {
                    int remaining = Math.Max(50, waitMs - (int)sw.ElapsedMilliseconds);
                    if (!p.HasExited) p.WaitForExit(remaining);
                    if (!p.HasExited)
                    {
                        p.Kill();
                        p.WaitForExit(4000);
                    }
                    if (!p.HasExited)
                    {
                        ok = false;
                        errors.AppendLine(name + " 仍在运行。");
                    }
                }
                catch (Exception ex)
                {
                    ok = false;
                    errors.AppendLine(name + ": " + ex.Message);
                }
                try { p.Dispose(); } catch { }
            }
            return ok;
        }

        public static bool CloseSelectedHosts(bool closeNcm, bool closeFoobar, int waitMs, out string message)
        {
            StringBuilder errors = new StringBuilder();
            bool ok = true;

            if (closeFoobar || closeNcm)
            {
                SetBridgeEnabled(false);
            }

            // Always close foobar2000 first so its bridge mute loop stops before
            // cloudmusic exits and Windows persists per-app mixer mute state.
            if (closeFoobar)
            {
                ok &= CloseProcessGroup("foobar2000", waitMs, errors);
            }

            if (closeFoobar || closeNcm)
            {
                int liveUnmuted;
                int regCleared;
                AudioSessions.RepairCloudMusicAudio(out liveUnmuted, out regCleared);
                if (closeNcm) System.Threading.Thread.Sleep(120);
            }

            if (closeNcm)
            {
                ok &= CloseProcessGroup("cloudmusic", waitMs, errors);
                AudioSessions.ClearPersistedRegistryMute("cloudmusic.exe");
            }

            message = errors.ToString();
            return ok;
        }

        public static string DescribeDeployment(Detection d)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("将通过以下写入部署桥接（原文件如存在会先备份）：");
            sb.AppendLine();
            sb.AppendLine("1) BetterNCM 加载器:");
            sb.AppendLine("   " + d.LoaderPath);
            sb.AppendLine("2) BetterNCM 插件包:");
            sb.AppendLine("   " + d.PluginZipPath);
            sb.AppendLine("3) 插件运行文件:");
            sb.AppendLine("   " + Path.Combine(d.PluginRuntimeDir, "main.js"));
            sb.AppendLine("   " + Path.Combine(d.PluginRuntimeDir, "manifest.json"));
            sb.AppendLine("   " + Path.Combine(d.PluginRuntimeDir, ".plugin.path.meta"));
            sb.AppendLine("4) foobar2000 组件:");
            sb.AppendLine("   " + d.ComponentPath);
            return sb.ToString();
        }

        private const string DefaultFoobarPathLiteral = "const DEFAULT_FOOBAR_PATH = \"C:\\\\Program Files\\\\foobar2000\\\\foobar2000.exe\";";

        public static byte[] PatchedMainJs(string foobarExe)
        {
            string text = Encoding.UTF8.GetString(Payloads.MainJs);
            if (!string.IsNullOrEmpty(foobarExe))
            {
                string escaped = foobarExe.Replace("\\", "\\\\").Replace("\"", "\\\"");
                string replacement = "const DEFAULT_FOOBAR_PATH = \"" + escaped + "\";";
                if (text.IndexOf(DefaultFoobarPathLiteral, StringComparison.Ordinal) >= 0)
                    text = text.Replace(DefaultFoobarPathLiteral, replacement);
            }
            return new UTF8Encoding(false).GetBytes(text);
        }

        public static byte[] BuildPluginZip(byte[] mainJs)
        {
            using (MemoryStream ms = new MemoryStream())
            {
                using (ZipArchive zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
                {
                    DateTimeOffset stamp = new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero);
                    ZipArchiveEntry e1 = zip.CreateEntry("main.js");
                    e1.LastWriteTime = stamp;
                    using (Stream s = e1.Open()) s.Write(mainJs, 0, mainJs.Length);
                    ZipArchiveEntry e2 = zip.CreateEntry("manifest.json");
                    e2.LastWriteTime = stamp;
                    using (Stream s = e2.Open()) s.Write(Payloads.ManifestJson, 0, Payloads.ManifestJson.Length);
                }
                return ms.ToArray();
            }
        }

        private static List<StateRecord> LoadState()
        {
            List<StateRecord> list = new List<StateRecord>();
            try
            {
                if (!File.Exists(StatePath)) return list;
                foreach (string line in File.ReadAllLines(StatePath, Encoding.UTF8))
                {
                    if (line.Length == 0) continue;
                    string[] parts = line.Split('|');
                    if (parts.Length < 5) continue;
                    StateRecord r = new StateRecord();
                    r.Id = DecodeB64(parts[0]);
                    r.TargetPath = DecodeB64(parts[1]);
                    r.Mode = parts[2];
                    r.BackupPath = DecodeB64(parts[3]);
                    r.InstalledSha = parts[4];
                    list.Add(r);
                }
            }
            catch { }
            return list;
        }

        private static void SaveState(List<StateRecord> list)
        {
            try
            {
                Directory.CreateDirectory(DataRoot);
                List<string> lines = new List<string>();
                foreach (StateRecord r in list)
                {
                    lines.Add(EncodeB64(r.Id) + "|" + EncodeB64(r.TargetPath) + "|" + (r.Mode ?? "created") + "|" + EncodeB64(r.BackupPath ?? "") + "|" + (r.InstalledSha ?? ""));
                }
                File.WriteAllLines(StatePath, lines.ToArray(), new UTF8Encoding(false));
            }
            catch { }
        }

        private static string EncodeB64(string s)
        {
            return Convert.ToBase64String(Encoding.UTF8.GetBytes(s ?? ""));
        }

        private static string DecodeB64(string s)
        {
            try { return Encoding.UTF8.GetString(Convert.FromBase64String(s)); }
            catch { return ""; }
        }

        private static StateRecord FindState(List<StateRecord> states, string target)
        {
            string full;
            try { full = Path.GetFullPath(target); }
            catch { full = target; }
            foreach (StateRecord r in states)
            {
                string rf;
                try { rf = Path.GetFullPath(r.TargetPath); }
                catch { rf = r.TargetPath; }
                if (string.Equals(rf, full, StringComparison.OrdinalIgnoreCase)) return r;
            }
            return null;
        }

        private static void AtomicWrite(string target, byte[] data)
        {
            string dir = Path.GetDirectoryName(target);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            string tmp = target + ".ncmfb-" + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllBytes(tmp, data);
                if (File.Exists(target)) File.Delete(target);
                File.Move(tmp, target);
            }
            catch (Exception ex)
            {
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
                throw new IOException("无法写入 " + target + "（文件可能仍被播放器占用）: " + ex.Message, ex);
            }
        }

        private sealed class DeployItem
        {
            public string Id;
            public string Target;
            public byte[] Data;
        }

        public static string Deploy(Detection d)
        {
            if (string.IsNullOrEmpty(d.NcmExe) || !File.Exists(d.NcmExe)) throw new Exception("未找到网易云音乐 cloudmusic.exe，请检查路径。");
            if (string.IsNullOrEmpty(d.FoobarExe) || !File.Exists(d.FoobarExe)) throw new Exception("未找到 foobar2000.exe，请检查路径。");
            if (string.IsNullOrEmpty(d.FoobarProfileRoot)) throw new Exception("未确定 foobar2000 配置目录。");
            if (string.IsNullOrEmpty(d.BetterNcmRoot)) throw new Exception("未确定 BetterNCM 数据目录。");

            List<DeployItem> items = new List<DeployItem>();
            byte[] mainJsBytes = PatchedMainJs(d.FoobarExe);
            byte[] pluginZipBytes = BuildPluginZip(mainJsBytes);
            items.Add(new DeployItem { Id = "betterncm-loader", Target = d.LoaderPath, Data = Payloads.BetterNcm });
            items.Add(new DeployItem { Id = "plugin-package", Target = d.PluginZipPath, Data = pluginZipBytes });
            items.Add(new DeployItem { Id = "plugin-main", Target = Path.Combine(d.PluginRuntimeDir, "main.js"), Data = mainJsBytes });
            items.Add(new DeployItem { Id = "plugin-manifest", Target = Path.Combine(d.PluginRuntimeDir, "manifest.json"), Data = Payloads.ManifestJson });
            items.Add(new DeployItem { Id = "plugin-meta", Target = Path.Combine(d.PluginRuntimeDir, ".plugin.path.meta"), Data = new UTF8Encoding(false).GetBytes(Payloads.PluginMeta) });
            items.Add(new DeployItem { Id = "foobar-component", Target = d.ComponentPath, Data = Payloads.ComponentDll });

            List<StateRecord> states = LoadState();
            string backupDir = Path.Combine(BackupRoot, DateTime.Now.ToString("yyyyMMdd-HHmmss"));
            StringBuilder report = new StringBuilder();
            bool changed = false;

            foreach (DeployItem item in items)
            {
                if (string.IsNullOrEmpty(item.Target)) throw new Exception("部署目标为空: " + item.Id);
                string dir = Path.GetDirectoryName(item.Target);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                string newSha = Payloads.Sha256(item.Data);
                StateRecord rec = FindState(states, item.Target);
                bool exists = File.Exists(item.Target);

                if (exists)
                {
                    string curSha = Payloads.Sha256File(item.Target);
                    if (string.Equals(curSha, newSha, StringComparison.OrdinalIgnoreCase))
                    {
                        if (rec == null)
                        {
                            report.AppendLine("已存在且一致（未接管）: " + item.Target);
                        }
                        else
                        {
                            rec.InstalledSha = newSha;
                            report.AppendLine("已是当前版本: " + item.Target);
                        }
                        SaveState(states);
                        continue;
                    }

                    bool stillOurs = rec != null && string.Equals(curSha, rec.InstalledSha, StringComparison.OrdinalIgnoreCase);
                    if (!stillOurs)
                    {
                        Directory.CreateDirectory(backupDir);
                        string backupPath = Path.Combine(backupDir, item.Id + ".bak");
                        File.Copy(item.Target, backupPath, true);
                        if (rec == null)
                        {
                            rec = new StateRecord();
                            rec.Id = item.Id;
                            rec.TargetPath = item.Target;
                            states.Add(rec);
                        }
                        rec.Mode = "replaced";
                        rec.BackupPath = backupPath;
                    }
                    AtomicWrite(item.Target, item.Data);
                    rec.InstalledSha = newSha;
                    changed = true;
                    report.AppendLine("已更新: " + item.Target);
                }
                else
                {
                    AtomicWrite(item.Target, item.Data);
                    if (rec == null)
                    {
                        rec = new StateRecord();
                        rec.Id = item.Id;
                        rec.TargetPath = item.Target;
                        rec.Mode = "created";
                        rec.BackupPath = "";
                        states.Add(rec);
                    }
                    rec.InstalledSha = newSha;
                    changed = true;
                    report.AppendLine("已创建: " + item.Target);
                }
                SaveState(states);
            }

            if (!changed) report.AppendLine("所有目标文件均已是最新版本，无需改动。");
            return report.ToString();
        }

        public static string Restore()
        {
            List<StateRecord> states = LoadState();
            if (states.Count == 0) return "没有由本管理器记录的安装文件。";
            List<StateRecord> remaining = new List<StateRecord>();
            StringBuilder report = new StringBuilder();

            foreach (StateRecord rec in states)
            {
                if (!File.Exists(rec.TargetPath))
                {
                    report.AppendLine("已不存在: " + rec.TargetPath);
                    continue;
                }
                string curSha;
                try { curSha = Payloads.Sha256File(rec.TargetPath); }
                catch (Exception ex)
                {
                    report.AppendLine("无法读取，已跳过: " + rec.TargetPath + " (" + ex.Message + ")");
                    remaining.Add(rec);
                    continue;
                }
                if (!string.Equals(curSha, rec.InstalledSha, StringComparison.OrdinalIgnoreCase))
                {
                    report.AppendLine("已跳过（安装后被修改）: " + rec.TargetPath);
                    remaining.Add(rec);
                    continue;
                }
                if (rec.Mode == "replaced")
                {
                    if (!string.IsNullOrEmpty(rec.BackupPath) && File.Exists(rec.BackupPath))
                    {
                        try
                        {
                            AtomicWrite(rec.TargetPath, File.ReadAllBytes(rec.BackupPath));
                            report.AppendLine("已恢复原文件: " + rec.TargetPath);
                        }
                        catch (Exception ex)
                        {
                            report.AppendLine("恢复失败: " + rec.TargetPath + " (" + ex.Message + ")");
                            remaining.Add(rec);
                        }
                    }
                    else
                    {
                        report.AppendLine("缺少备份，已跳过: " + rec.TargetPath);
                        remaining.Add(rec);
                    }
                }
                else
                {
                    try
                    {
                        File.Delete(rec.TargetPath);
                        report.AppendLine("已删除: " + rec.TargetPath);
                        TryDeleteEmptyDir(Path.GetDirectoryName(rec.TargetPath));
                    }
                    catch (Exception ex)
                    {
                        report.AppendLine("删除失败: " + rec.TargetPath + " (" + ex.Message + ")");
                        remaining.Add(rec);
                    }
                }
            }
            SaveState(remaining);
            return report.ToString();
        }

        private static void TryDeleteEmptyDir(string dir)
        {
            try
            {
                if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir) && Directory.GetFileSystemEntries(dir).Length == 0)
                    Directory.Delete(dir, false);
            }
            catch { }
        }

        public static void EnsureToolsExtracted()
        {
            Directory.CreateDirectory(ToolsDir);
            File.WriteAllBytes(Path.Combine(ToolsDir, "capture-audio-dropout.ps1"), Payloads.CapturePs1);
            File.WriteAllBytes(Path.Combine(ToolsDir, "capture-audio-dropout.cmd"), Payloads.CaptureCmd);
            File.WriteAllBytes(Path.Combine(ToolsDir, "FiosAudioDropout.wprp"), Payloads.Wprp);
        }

        public static string BuildDetectionReport()
        {
            ManagerSettings s = LoadSettings();
            Detection d = Detect(s.NcmExe, s.FoobarExe, s.FoobarProfileRoot, s.BetterNcmRoot);
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("NcmExe=" + d.NcmExe);
            sb.AppendLine("NcmVersion=" + d.NcmVersion);
            sb.AppendLine("NcmVersionSupported=" + d.NcmVersionSupported);
            sb.AppendLine("FoobarExe=" + d.FoobarExe);
            sb.AppendLine("FoobarVersion=" + d.FoobarVersion);
            sb.AppendLine("FoobarVersionSupported=" + d.FoobarVersionSupported);
            sb.AppendLine("FoobarPortable=" + d.FoobarPortable);
            sb.AppendLine("FoobarProfileRoot=" + d.FoobarProfileRoot);
            sb.AppendLine("BetterNcmRoot=" + d.BetterNcmRoot);
            sb.AppendLine("NcmRunning=" + d.NcmRunning);
            sb.AppendLine("FoobarRunning=" + d.FoobarRunning);
            sb.AppendLine("BridgeListening=" + d.BridgeListening);
            sb.AppendLine("LoaderInstalled=" + d.LoaderInstalled);
            sb.AppendLine("LoaderMatches=" + d.LoaderMatches);
            sb.AppendLine("PluginInstalled=" + d.PluginInstalled);
            sb.AppendLine("PluginMatches=" + d.PluginMatches);
            sb.AppendLine("ComponentInstalled=" + d.ComponentInstalled);
            sb.AppendLine("ComponentMatches=" + d.ComponentMatches);
            sb.AppendLine("EmbeddedBetterNcmSha=" + Payloads.BetterNcmSha);
            sb.AppendLine("EmbeddedComponentDllSha=" + Payloads.ComponentDllSha);
            sb.AppendLine("EmbeddedMainJsSha=" + Payloads.MainJsSha);
            sb.AppendLine("EmbeddedManifestJsonSha=" + Payloads.ManifestJsonSha);
            sb.AppendLine("EmbeddedPluginZipSha=" + Payloads.PluginZipSha);
            sb.AppendLine("SettingsPath=" + SettingsPath);
            sb.AppendLine("StatePath=" + StatePath);
            sb.AppendLine("StateExists=" + File.Exists(StatePath));
            return sb.ToString();
        }
    }
}