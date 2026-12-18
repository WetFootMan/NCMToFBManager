// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using System.Text;
using System.Windows.Forms;

namespace NcmToFBManager
{
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            if (args != null && args.Length >= 1)
            {
                if (string.Equals(args[0], "--selftest", StringComparison.OrdinalIgnoreCase))
                {
                    string outPath = args.Length >= 2 ? args[1] : Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "selftest.txt");
                    try
                    {
                        string report = BridgeService.BuildDetectionReport();
                        File.WriteAllText(outPath, report, new UTF8Encoding(false));
                        return 0;
                    }
                    catch (Exception ex)
                    {
                        try { File.WriteAllText(outPath, ex.ToString(), new UTF8Encoding(false)); } catch { }
                        return 1;
                    }
                }
                if (string.Equals(args[0], "--selftest-deploy", StringComparison.OrdinalIgnoreCase) && args.Length >= 3)
                {
                    return RunDeploySelftest(args[1], args[2]);
                }
                if (string.Equals(args[0], "--repair", StringComparison.OrdinalIgnoreCase) && args.Length >= 2)
                {
                    try
                    {
                        Detection d = BridgeService.Detect("", "", "", "");
                        string report = BridgeService.Deploy(d);
                        File.WriteAllText(args[1], report, new UTF8Encoding(false));
                        return 0;
                    }
                    catch (Exception ex)
                    {
                        try { File.WriteAllText(args[1], ex.ToString(), new UTF8Encoding(false)); } catch { }
                        return 1;
                    }
                }
                if (string.Equals(args[0], "--unmute-ncm", StringComparison.OrdinalIgnoreCase))
                {
                    int live;
                    int reg;
                    AudioSessions.RepairCloudMusicAudio(out live, out reg);
                    if (args.Length >= 2)
                    {
                        try
                        {
                            File.WriteAllText(args[1],
                                "liveUnmuted=" + live + Environment.NewLine + "regCleared=" + reg + Environment.NewLine,
                                new UTF8Encoding(false));
                        }
                        catch { }
                    }
                    return 0;
                }
            }

            if (!IsAdministrator())
            {
                try
                {
                    ProcessStartInfo psi = new ProcessStartInfo();
                    psi.FileName = Application.ExecutablePath;
                    psi.Verb = "runas";
                    psi.UseShellExecute = true;
                    Process.Start(psi);
                    return 0;
                }
                catch (Exception ex)
                {
                    MessageBox.Show("此程序需要管理员权限才能部署桥接。\r\n请右键以管理员身份运行。\r\n\r\n" + ex.Message,
                        "需要管理员权限", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return 1;
                }
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
            return 0;
        }

        private static bool IsAdministrator()
        {
            try
            {
                using (WindowsIdentity id = WindowsIdentity.GetCurrent())
                {
                    WindowsPrincipal p = new WindowsPrincipal(id);
                    return p.IsInRole(WindowsBuiltInRole.Administrator);
                }
            }
            catch { return false; }
        }

        private static bool CheckHash(string path, string expected, StringBuilder log, string label)
        {
            try
            {
                if (!File.Exists(path)) { log.AppendLine(label + " MISSING: " + path); return false; }
                string sha = Payloads.Sha256File(path);
                bool ok = string.Equals(sha, expected, StringComparison.OrdinalIgnoreCase);
                log.AppendLine(label + " hash ok=" + ok + " " + path);
                return ok;
            }
            catch (Exception ex)
            {
                log.AppendLine(label + " ERROR: " + ex.Message);
                return false;
            }
        }

        private static int RunDeploySelftest(string dir, string outPath)
        {
            StringBuilder log = new StringBuilder();
            try
            {
                Directory.CreateDirectory(dir);
                string ncmDir = Path.Combine(dir, "CloudMusic");
                string fbDir = Path.Combine(dir, "foobar2000");
                string profile = Path.Combine(dir, "profile");
                string better = Path.Combine(dir, "betterncm");
                Directory.CreateDirectory(ncmDir);
                Directory.CreateDirectory(fbDir);
                Directory.CreateDirectory(profile);

                string ncmExe = Path.Combine(ncmDir, "cloudmusic.exe");
                string fbExe = Path.Combine(fbDir, "foobar2000.exe");
                File.WriteAllText(ncmExe, "stub");
                File.WriteAllText(fbExe, "stub");

                BridgeService.DataRootOverride = Path.Combine(dir, "manager-data");

                string preexisting = Path.Combine(ncmDir, "msimg32.dll");
                File.WriteAllText(preexisting, "pre-existing-loader");

                Detection d = new Detection();
                d.NcmExe = ncmExe;
                d.FoobarExe = fbExe;
                d.FoobarProfileRoot = profile;
                d.BetterNcmRoot = better;

                log.AppendLine("DEPLOY:");
                log.AppendLine(BridgeService.Deploy(d));
                log.AppendLine("VERIFY AFTER DEPLOY:");
                bool ok = true;
                ok &= CheckHash(Path.Combine(ncmDir, "msimg32.dll"), Payloads.BetterNcmSha, log, "loader");
                byte[] expectedMain = BridgeService.PatchedMainJs(fbExe);
                byte[] expectedZip = BridgeService.BuildPluginZip(expectedMain);
                ok &= CheckHash(Path.Combine(better, "plugins", "NCMFoobarPCMBridge.plugin"), Payloads.Sha256(expectedZip), log, "plugin zip");
                ok &= CheckHash(Path.Combine(better, "plugins_runtime", "NCMFoobarPCMBridge", "main.js"), Payloads.Sha256(expectedMain), log, "main.js");
                ok &= CheckHash(Path.Combine(better, "plugins_runtime", "NCMFoobarPCMBridge", "manifest.json"), Payloads.ManifestJsonSha, log, "manifest.json");
                ok &= CheckHash(Path.Combine(profile, "user-components-x64", "foo_ncm_pcm_bridge", "foo_ncm_pcm_bridge.dll"), Payloads.ComponentDllSha, log, "component");

                log.AppendLine("RESTORE:");
                log.AppendLine(BridgeService.Restore());
                log.AppendLine("VERIFY AFTER RESTORE:");
                bool loaderRestored = File.Exists(preexisting) && File.ReadAllText(preexisting) == "pre-existing-loader";
                log.AppendLine("preexisting msimg32 restored=" + loaderRestored);
                ok &= loaderRestored;
                bool pluginRemoved = !File.Exists(Path.Combine(better, "plugins", "NCMFoobarPCMBridge.plugin"));
                bool mainRemoved = !File.Exists(Path.Combine(better, "plugins_runtime", "NCMFoobarPCMBridge", "main.js"));
                bool compRemoved = !File.Exists(Path.Combine(profile, "user-components-x64", "foo_ncm_pcm_bridge", "foo_ncm_pcm_bridge.dll"));
                log.AppendLine("plugin zip removed=" + pluginRemoved + " main removed=" + mainRemoved + " component removed=" + compRemoved);
                ok &= pluginRemoved && mainRemoved && compRemoved;
                log.AppendLine("RESULT=" + (ok ? "PASS" : "FAIL"));
                File.WriteAllText(outPath, log.ToString(), new UTF8Encoding(false));
                return ok ? 0 : 2;
            }
            catch (Exception ex)
            {
                log.AppendLine("EXCEPTION: " + ex);
                try { File.WriteAllText(outPath, log.ToString(), new UTF8Encoding(false)); } catch { }
                return 1;
            }
        }
    }
}
