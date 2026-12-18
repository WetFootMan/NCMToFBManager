// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace NcmToFBManager
{
    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    internal class MMDeviceEnumeratorCom { }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMMDeviceCollection
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int Item(uint index, out IMMDevice device);
    }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IMMDeviceCollection devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device);
        [PreserveSig] int GetDevice(string id, out IMMDevice device);
        [PreserveSig] int RegisterEndpointNotificationCallback(IntPtr c);
        [PreserveSig] int UnregisterEndpointNotificationCallback(IntPtr c);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object iface);
        [PreserveSig] int OpenPropertyStore(int access, out IntPtr store);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetState(out int state);
    }

    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioSessionManager2
    {
        [PreserveSig] int GetAudioSessionControl(IntPtr AudioSessionGuid, int StreamFlags, out IntPtr sessionControl);
        [PreserveSig] int GetSimpleAudioVolume(IntPtr AudioSessionGuid, int StreamFlags, out IntPtr audioVolume);
        [PreserveSig] int GetSessionEnumerator(out IAudioSessionEnumerator sessionEnumerator);
        [PreserveSig] int RegisterSessionNotification(IntPtr notification);
        [PreserveSig] int UnregisterSessionNotification(IntPtr notification);
        [PreserveSig] int RegisterDuckNotification([MarshalAs(UnmanagedType.LPWStr)] string sessionID, IntPtr duckNotification);
        [PreserveSig] int UnregisterDuckNotification(IntPtr duckNotification);
    }

    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioSessionEnumerator
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int GetSession(int index, [MarshalAs(UnmanagedType.IUnknown)] out object session);
    }

    [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioSessionControl2
    {
        [PreserveSig] int GetState(out int state);
        [PreserveSig] int GetDisplayName([MarshalAs(UnmanagedType.LPWStr)] out string name);
        [PreserveSig] int SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string name, ref Guid context);
        [PreserveSig] int GetIconPath([MarshalAs(UnmanagedType.LPWStr)] out string path);
        [PreserveSig] int SetIconPath([MarshalAs(UnmanagedType.LPWStr)] string path, ref Guid context);
        [PreserveSig] int GetGroupingParam(out Guid param);
        [PreserveSig] int SetGroupingParam(ref Guid param, ref Guid context);
        [PreserveSig] int RegisterAudioSessionNotification(IntPtr notification);
        [PreserveSig] int UnregisterAudioSessionNotification(IntPtr notification);
        [PreserveSig] int GetSessionIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetSessionInstanceIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetProcessId(out uint pid);
        [PreserveSig] int IsSystemSoundsSession();
        [PreserveSig] int SetDuckingPreference(bool optOut);
    }

    [ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface ISimpleAudioVolume
    {
        [PreserveSig] int SetMasterVolume(float level, ref Guid context);
        [PreserveSig] int GetMasterVolume(out float level);
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid context);
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
    }

    [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioMeterInformation
    {
        [PreserveSig] int GetPeakValue(out float peak);
        [PreserveSig] int GetMeteringChannelCount(out uint channelCount);
        [PreserveSig] int GetChannelsPeakValues(uint channelCount, IntPtr peakValues);
        [PreserveSig] int QueryHardwareSupport(out uint hardwareSupportMask);
    }

    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioEndpointVolume
    {
        [PreserveSig] int RegisterControlChangeNotify(IntPtr notify);
        [PreserveSig] int UnregisterControlChangeNotify(IntPtr notify);
        [PreserveSig] int GetChannelCount(out uint channelCount);
        [PreserveSig] int SetMasterVolumeLevel(float levelDb, ref Guid context);
        [PreserveSig] int SetMasterVolumeLevelScalar(float level, ref Guid context);
        [PreserveSig] int GetMasterVolumeLevel(out float levelDb);
        [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
        [PreserveSig] int SetChannelVolumeLevel(uint channelNumber, float levelDb, ref Guid context);
        [PreserveSig] int SetChannelVolumeLevelScalar(uint channelNumber, float level, ref Guid context);
        [PreserveSig] int GetChannelVolumeLevel(uint channelNumber, out float levelDb);
        [PreserveSig] int GetChannelVolumeLevelScalar(uint channelNumber, out float level);
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid context);
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
    }

    internal static class AudioSessions
    {
        private const string PolicyStorePath = @"Software\Microsoft\Internet Explorer\LowRegistry\Audio\PolicyConfig\PropertyStore";
        private const string PolicyPropKey = "{219ED5A0-9CBF-4F3A-B927-37C9E5C5F14F}";

        private static HashSet<int> CollectPids(string processName)
        {
            HashSet<int> pids = new HashSet<int>();
            try
            {
                foreach (Process p in Process.GetProcessesByName(processName))
                {
                    pids.Add(p.Id);
                    p.Dispose();
                }
            }
            catch { }
            return pids;
        }

        private static bool SessionMatchesProcess(IAudioSessionControl2 ctl, HashSet<int> targetPids, string exeNameLower)
        {
            if (ctl == null) return false;
            try
            {
                uint pid;
                if (ctl.GetProcessId(out pid) == 0 && pid != 0 && targetPids.Contains((int)pid))
                    return true;
            }
            catch { }
            try
            {
                string sid;
                if (ctl.GetSessionIdentifier(out sid) == 0 && !string.IsNullOrEmpty(sid))
                {
                    if (sid.ToLowerInvariant().IndexOf("\\" + exeNameLower, StringComparison.Ordinal) >= 0)
                        return true;
                }
            }
            catch { }
            return false;
        }

        private static void ForEachMatchingSession(string processName, Action<object, IAudioSessionControl2> callback)
        {
            string exeLower = processName.ToLowerInvariant();
            if (!exeLower.EndsWith(".exe", StringComparison.Ordinal)) exeLower += ".exe";
            HashSet<int> targetPids = CollectPids(processName);

            IMMDeviceEnumerator enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
            IMMDeviceCollection devices;
            // eRender (0), DEVICE_STATE_ACTIVE (1)
            if (enumerator.EnumAudioEndpoints(0, 1, out devices) != 0 || devices == null) return;

            uint deviceCount;
            if (devices.GetCount(out deviceCount) != 0) return;

            Guid iidMgr = typeof(IAudioSessionManager2).GUID;
            for (uint d = 0; d < deviceCount; d++)
            {
                IMMDevice device = null;
                try
                {
                    if (devices.Item(d, out device) != 0 || device == null) continue;
                    object mgrObj;
                    if (device.Activate(ref iidMgr, 23, IntPtr.Zero, out mgrObj) != 0 || mgrObj == null) continue;
                    IAudioSessionManager2 mgr = (IAudioSessionManager2)mgrObj;
                    IAudioSessionEnumerator sessions;
                    if (mgr.GetSessionEnumerator(out sessions) != 0 || sessions == null) continue;
                    int count;
                    if (sessions.GetCount(out count) != 0) continue;
                    for (int i = 0; i < count; i++)
                    {
                        object sessionObj = null;
                        try
                        {
                            if (sessions.GetSession(i, out sessionObj) != 0 || sessionObj == null) continue;
                            IAudioSessionControl2 ctl = sessionObj as IAudioSessionControl2;
                            if (SessionMatchesProcess(ctl, targetPids, exeLower))
                            {
                                callback(sessionObj, ctl);
                            }
                        }
                        catch { }
                        finally
                        {
                            if (sessionObj != null && Marshal.IsComObject(sessionObj))
                            {
                                try { Marshal.ReleaseComObject(sessionObj); } catch { }
                            }
                        }
                    }
                }
                catch { }
                finally
                {
                    if (device != null && Marshal.IsComObject(device))
                    {
                        try { Marshal.ReleaseComObject(device); } catch { }
                    }
                }
            }
        }

        public static bool UnmuteProcess(string processName)
        {
            try
            {
                UnmuteAllSessionsForProcess(processName);
                return true;
            }
            catch { return false; }
        }

        public static int UnmuteAllSessionsForProcess(string processName)
        {
            int touched = 0;
            try
            {
                Guid empty = Guid.Empty;
                ForEachMatchingSession(processName, delegate(object sessionObj, IAudioSessionControl2 ctl)
                {
                    ISimpleAudioVolume vol = sessionObj as ISimpleAudioVolume;
                    if (vol != null)
                    {
                        bool muted;
                        if (vol.GetMute(out muted) == 0 && muted) touched++;
                        vol.SetMute(false, ref empty);
                    }
                });
            }
            catch { }
            return touched;
        }

        public static int ClearPersistedRegistryMute(string exeFileName)
        {
            int cleared = 0;
            string token = "\\" + exeFileName;
            try
            {
                using (RegistryKey store = Registry.CurrentUser.OpenSubKey(PolicyStorePath, false))
                {
                    if (store == null) return 0;
                    foreach (string subName in store.GetSubKeyNames())
                    {
                        try
                        {
                            using (RegistryKey itemKey = store.OpenSubKey(subName, false))
                            {
                                if (itemKey == null) continue;
                                string defVal = itemKey.GetValue(null) as string;
                                if (string.IsNullOrEmpty(defVal) ||
                                    defVal.IndexOf(token, StringComparison.OrdinalIgnoreCase) < 0)
                                    continue;
                            }
                            using (RegistryKey propKey = store.OpenSubKey(subName + "\\" + PolicyPropKey, true))
                            {
                                if (propKey == null) continue;
                                byte[] data = propKey.GetValue("5") as byte[];
                                if (data != null && data.Length >= 10 && data[0] == 0x0B && data[1] == 0x00)
                                {
                                    if (data[8] != 0 || data[9] != 0)
                                    {
                                        data[8] = 0;
                                        data[9] = 0;
                                        propKey.SetValue("5", data, RegistryValueKind.Binary);
                                        cleared++;
                                    }
                                }
                            }
                        }
                        catch { }
                    }
                }
            }
            catch { }
            return cleared;
        }

        public static void RepairCloudMusicAudio(out int liveUnmuted, out int regCleared)
        {
            liveUnmuted = UnmuteAllSessionsForProcess("cloudmusic");
            regCleared = ClearPersistedRegistryMute("cloudmusic.exe");
        }

        public static bool SetProcessVolume(string processName, float linear01, bool allowUnmute)
        {
            float clamped = Math.Max(0.0f, Math.Min(1.0f, linear01));
            int updated = 0;
            try
            {
                Guid empty = Guid.Empty;
                ForEachMatchingSession(processName, delegate(object sessionObj, IAudioSessionControl2 ctl)
                {
                    ISimpleAudioVolume vol = sessionObj as ISimpleAudioVolume;
                    if (vol != null)
                    {
                        if (vol.SetMasterVolume(clamped, ref empty) == 0) updated++;
                        if (allowUnmute && clamped > 0.0f)
                        {
                            vol.SetMute(false, ref empty);
                        }
                    }
                });
            }
            catch { }
            return updated > 0;
        }

        public static bool GetProcessPeakLinear(string processName, out float peak, out float volume, out bool muted)
        {
            peak = 0.0f;
            volume = 1.0f;
            muted = false;
            bool found = false;
            float maxPeak = 0.0f;
            float bestVol = 1.0f;
            bool anyUnmuted = false;
            bool sawAnyMute = false;
            try
            {
                ForEachMatchingSession(processName, delegate(object sessionObj, IAudioSessionControl2 ctl)
                {
                    found = true;
                    ISimpleAudioVolume vol = sessionObj as ISimpleAudioVolume;
                    if (vol != null)
                    {
                        float v;
                        if (vol.GetMasterVolume(out v) == 0) bestVol = v;
                        bool m;
                        if (vol.GetMute(out m) == 0)
                        {
                            if (!m) anyUnmuted = true;
                            else sawAnyMute = true;
                        }
                    }
                    IAudioMeterInformation meter = sessionObj as IAudioMeterInformation;
                    if (meter != null)
                    {
                        float p;
                        if (meter.GetPeakValue(out p) == 0 && p > maxPeak) maxPeak = p;
                    }
                });
            }
            catch { }
            if (!found) return false;
            peak = Math.Max(0.0f, Math.Min(1.0f, maxPeak));
            volume = Math.Max(0.0f, Math.Min(1.0f, bestVol));
            muted = !anyUnmuted && sawAnyMute;
            return true;
        }

        public static bool GetDefaultEndpointVolumeScalar(out float scalar, out bool muted)
        {
            scalar = 1.0f;
            muted = false;
            IMMDevice device = null;
            object epObj = null;
            try
            {
                IMMDeviceEnumerator enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
                if (enumerator.GetDefaultAudioEndpoint(0, 1, out device) != 0 || device == null) return false;
                Guid iid = typeof(IAudioEndpointVolume).GUID;
                if (device.Activate(ref iid, 23, IntPtr.Zero, out epObj) != 0 || epObj == null) return false;
                IAudioEndpointVolume ep = (IAudioEndpointVolume)epObj;
                if (ep.GetMasterVolumeLevelScalar(out scalar) != 0) return false;
                ep.GetMute(out muted);
                return true;
            }
            catch { return false; }
            finally
            {
                if (epObj != null && Marshal.IsComObject(epObj))
                {
                    try { Marshal.ReleaseComObject(epObj); } catch { }
                }
                if (device != null && Marshal.IsComObject(device))
                {
                    try { Marshal.ReleaseComObject(device); } catch { }
                }
            }
        }
    }
}
