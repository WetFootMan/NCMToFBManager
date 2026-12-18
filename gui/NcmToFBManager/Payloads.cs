// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;

namespace NcmToFBManager
{
    internal static class Payloads
    {
        public const string BetterNcmResource = "payload.betterncm.dll";
        public const string ComponentDllResource = "payload.bridge.dll";
        public const string PluginZipResource = "payload.plugin.zip";
        public const string MainJsResource = "payload.main.js";
        public const string ManifestJsonResource = "payload.manifest.json";
        public const string CapturePs1Resource = "tools.capture.ps1";
        public const string CaptureCmdResource = "tools.capture.cmd";
        public const string WprpResource = "tools.wprp";

        private static byte[] _betterNcm;
        private static byte[] _componentDll;
        private static byte[] _pluginZip;
        private static byte[] _mainJs;
        private static byte[] _manifestJson;
        private static byte[] _capturePs1;
        private static byte[] _captureCmd;
        private static byte[] _wprp;
        private static string _betterNcmSha;
        private static string _componentDllSha;
        private static string _pluginZipSha;
        private static string _mainJsSha;
        private static string _manifestJsonSha;

        public static string PluginMeta
        {
            get { return "/plugins\\NCMFoobarPCMBridge.plugin"; }
        }

        private static byte[] Load(string name)
        {
            Assembly asm = Assembly.GetExecutingAssembly();
            using (Stream s = asm.GetManifestResourceStream(name))
            {
                if (s == null) throw new InvalidOperationException("缺少内嵌资源: " + name);
                using (MemoryStream ms = new MemoryStream())
                {
                    s.CopyTo(ms);
                    return ms.ToArray();
                }
            }
        }

        public static byte[] BetterNcm { get { if (_betterNcm == null) _betterNcm = Load(BetterNcmResource); return _betterNcm; } }
        public static byte[] ComponentDll { get { if (_componentDll == null) _componentDll = Load(ComponentDllResource); return _componentDll; } }
        public static byte[] PluginZip { get { if (_pluginZip == null) _pluginZip = Load(PluginZipResource); return _pluginZip; } }
        public static byte[] MainJs { get { if (_mainJs == null) _mainJs = Load(MainJsResource); return _mainJs; } }
        public static byte[] ManifestJson { get { if (_manifestJson == null) _manifestJson = Load(ManifestJsonResource); return _manifestJson; } }
        public static byte[] CapturePs1 { get { if (_capturePs1 == null) _capturePs1 = Load(CapturePs1Resource); return _capturePs1; } }
        public static byte[] CaptureCmd { get { if (_captureCmd == null) _captureCmd = Load(CaptureCmdResource); return _captureCmd; } }
        public static byte[] Wprp { get { if (_wprp == null) _wprp = Load(WprpResource); return _wprp; } }

        public static string BetterNcmSha { get { if (_betterNcmSha == null) _betterNcmSha = Sha256(BetterNcm); return _betterNcmSha; } }
        public static string ComponentDllSha { get { if (_componentDllSha == null) _componentDllSha = Sha256(ComponentDll); return _componentDllSha; } }
        public static string PluginZipSha { get { if (_pluginZipSha == null) _pluginZipSha = Sha256(PluginZip); return _pluginZipSha; } }
        public static string MainJsSha { get { if (_mainJsSha == null) _mainJsSha = Sha256(MainJs); return _mainJsSha; } }
        public static string ManifestJsonSha { get { if (_manifestJsonSha == null) _manifestJsonSha = Sha256(ManifestJson); return _manifestJsonSha; } }

        public static string Sha256(byte[] data)
        {
            using (SHA256 sha = SHA256.Create())
            {
                return Hex(sha.ComputeHash(data));
            }
        }

        public static string Sha256File(string path)
        {
            using (SHA256 sha = SHA256.Create())
            using (FileStream fs = File.OpenRead(path))
            {
                return Hex(sha.ComputeHash(fs));
            }
        }

        private static string Hex(byte[] hash)
        {
            StringBuilder sb = new StringBuilder(hash.Length * 2);
            foreach (byte b in hash) sb.Append(b.ToString("x2"));
            return sb.ToString();
        }
    }
}
