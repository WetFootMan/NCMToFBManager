// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Globalization;
using System.IO;
using System.Net.Sockets;
using System.Text;

namespace NcmToFBManager
{
    internal sealed class FoobarAudioStatus
    {
        public bool Connected;
        public float VolumeDb;
        public bool Muted;
        public bool Playing;
        public bool Paused;
        public float PeakDbfs = -100.0f;
        public float RmsDbfs = -100.0f;
        public bool SignalActive;
        public bool PreVolume = true;
        public bool BridgeEnabled = true;
        public bool VolumeLocked;
    }

    internal static class FoobarControlClient
    {
        private const string Host = "127.0.0.1";
        private const int Port = 37392;
        private const string ProtocolMarker = "b541dc61f9af44f8ad7d32c84e87f51b";
        private const int TimeoutMs = 400;

        private static string SendCommand(string line)
        {
            using (TcpClient client = new TcpClient())
            {
                IAsyncResult ar = client.BeginConnect(Host, Port, null, null);
                if (!ar.AsyncWaitHandle.WaitOne(TimeoutMs, false))
                    return null;
                client.EndConnect(ar);
                client.ReceiveTimeout = TimeoutMs;
                client.SendTimeout = TimeoutMs;

                using (NetworkStream stream = client.GetStream())
                {
                    byte[] bytes = Encoding.ASCII.GetBytes(line + "\n");
                    stream.Write(bytes, 0, bytes.Length);
                    stream.Flush();
                    using (StreamReader reader = new StreamReader(stream, Encoding.ASCII))
                    {
                        return reader.ReadLine();
                    }
                }
            }
        }

        public static FoobarAudioStatus QueryStatus()
        {
            FoobarAudioStatus status = new FoobarAudioStatus();
            try
            {
                string reply = SendCommand("STATUS " + ProtocolMarker);
                if (string.IsNullOrEmpty(reply) || !reply.StartsWith("OK ", StringComparison.Ordinal))
                    return status;

                status.Connected = true;
                string[] parts = reply.Substring(3).Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                foreach (string part in parts)
                {
                    int eq = part.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = part.Substring(0, eq);
                    string v = part.Substring(eq + 1);
                    if (k == "vol")
                    {
                        float f;
                        if (float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out f))
                            status.VolumeDb = f;
                    }
                    else if (k == "muted") status.Muted = (v == "1");
                    else if (k == "playing") status.Playing = (v == "1");
                    else if (k == "paused") status.Paused = (v == "1");
                    else if (k == "peak_dbfs")
                    {
                        float f;
                        if (float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out f))
                            status.PeakDbfs = f;
                    }
                    else if (k == "rms_dbfs")
                    {
                        float f;
                        if (float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out f))
                            status.RmsDbfs = f;
                    }
                    else if (k == "active") status.SignalActive = (v == "1");
                    else if (k == "pre_vol") status.PreVolume = (v == "1");
                    else if (k == "enabled") status.BridgeEnabled = (v != "0");
                    else if (k == "locked") status.VolumeLocked = (v == "1");
                }
            }
            catch
            {
                status.Connected = false;
            }
            return status;
        }

        public static bool SetVolumeDb(float db)
        {
            try
            {
                float clamped = Math.Max(-100.0f, Math.Min(0.0f, db));
                string reply = SendCommand("SETVOL " + ProtocolMarker + " " + clamped.ToString("F2", CultureInfo.InvariantCulture));
                return !string.IsNullOrEmpty(reply) && reply.StartsWith("OK", StringComparison.Ordinal);
            }
            catch
            {
                return false;
            }
        }

        public static bool SetMute(bool muted)
        {
            try
            {
                string reply = SendCommand("MUTE " + ProtocolMarker + " " + (muted ? "1" : "0"));
                return !string.IsNullOrEmpty(reply) && reply.StartsWith("OK", StringComparison.Ordinal);
            }
            catch
            {
                return false;
            }
        }

        public static bool SetBridgeEnabled(bool enabled)
        {
            try
            {
                string reply = SendCommand("ENABLE " + ProtocolMarker + " " + (enabled ? "1" : "0"));
                return !string.IsNullOrEmpty(reply) && reply.StartsWith("OK", StringComparison.Ordinal);
            }
            catch
            {
                return false;
            }
        }

        public static bool SetVolumeLock(bool locked)
        {
            try
            {
                string reply = SendCommand("LOCKVOL " + ProtocolMarker + " " + (locked ? "1" : "0"));
                return !string.IsNullOrEmpty(reply) && reply.StartsWith("OK", StringComparison.Ordinal);
            }
            catch
            {
                return false;
            }
        }
    }
}
