using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace SpotMini
{
    // Windows Core Audio (WASAPI) interop for:
    // 1) Real-time audio peak meter (drives visualizer, ambilight pulse, vibing pet)
    // 2) Smart Auto-Ducking (smoothly lowers SpotMini volume when YouTube/Discord/other apps play audio)
    static class AudioEngine
    {
        public static bool DuckingEnabled = true;
        public static volatile float PeakLevel;
        public static volatile bool IsDucked;

        static float currentGain = 1.0f;
        static float savedUserGain = 1.0f;
        static bool duckActive;
        static DateTime otherAudioStart = DateTime.MinValue;
        static DateTime otherAudioLast = DateTime.MinValue;
        static readonly HashSet<int> ownPids = new HashSet<int>();
        static DateTime lastPidRefresh = DateTime.MinValue;

        const float DuckGain = 0.16f;
        const float ActivityThreshold = 0.015f;

        public static void Tick()
        {
            try
            {
                if ((DateTime.UtcNow - lastPidRefresh).TotalSeconds > 4)
                {
                    RefreshOwnPids();
                    lastPidRefresh = DateTime.UtcNow;
                }

                IMMDeviceEnumerator enumerator = null;
                IMMDevice device = null;
                IAudioMeterInformation masterMeter = null;
                IAudioSessionManager2 mgr = null;
                IAudioSessionEnumerator sessions = null;

                try
                {
                    enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
                    if (enumerator.GetDefaultAudioEndpoint(0, 1, out device) != 0 || device == null)
                    {
                        PeakLevel *= 0.8f;
                        return;
                    }

                    // 1. Read master output peak as fallback, prefer SpotMini's own session peak
                    float ownPeak = -1f;
                    bool otherActive = false;
                    var ownVols = new List<ISimpleAudioVolume>();

                    Guid iidMgr = typeof(IAudioSessionManager2).GUID;
                    object objMgr;
                    if (device.Activate(ref iidMgr, 23, IntPtr.Zero, out objMgr) == 0 && objMgr != null)
                    {
                        mgr = (IAudioSessionManager2)objMgr;
                        if (mgr.GetSessionEnumerator(out sessions) == 0 && sessions != null)
                        {
                            int count;
                            sessions.GetCount(out count);
                            for (int i = 0; i < count; i++)
                            {
                                IAudioSessionControl ctrl = null;
                                bool keepCtrl = false;
                                try
                                {
                                    if (sessions.GetSession(i, out ctrl) != 0 || ctrl == null) continue;
                                    var ctrl2 = ctrl as IAudioSessionControl2;
                                    if (ctrl2 == null) continue;

                                    int state;
                                    ctrl.GetState(out state);
                                    uint pid;
                                    ctrl2.GetProcessId(out pid);
                                    bool isSys = ctrl2.IsSystemSoundsSession() == 0;

                                    var meter = ctrl as IAudioMeterInformation;
                                    float p = 0f;
                                    if (meter != null) meter.GetPeakValue(out p);

                                    if (ownPids.Contains((int)pid))
                                    {
                                        if (p > ownPeak) ownPeak = p;
                                        var vol = ctrl as ISimpleAudioVolume;
                                        if (vol != null) { ownVols.Add(vol); keepCtrl = true; }
                                    }
                                    else if (DuckingEnabled && !isSys && state == 1 && p > ActivityThreshold)
                                    {
                                        otherActive = true;
                                    }
                                }
                                catch { }
                                finally
                                {
                                    if (ctrl != null && !keepCtrl)
                                        try { Marshal.ReleaseComObject(ctrl); } catch { }
                                }
                            }
                        }
                    }

                    if (ownPeak < 0f)
                    {
                        Guid iidMeter = typeof(IAudioMeterInformation).GUID;
                        object objMeter;
                        if (device.Activate(ref iidMeter, 23, IntPtr.Zero, out objMeter) == 0 && objMeter != null)
                        {
                            masterMeter = (IAudioMeterInformation)objMeter;
                            float mp = 0f;
                            masterMeter.GetPeakValue(out mp);
                            ownPeak = mp;
                        }
                        else ownPeak = 0f;
                    }

                    // Smooth peak level for visuals
                    PeakLevel = ownPeak > PeakLevel ? PeakLevel * 0.35f + ownPeak * 0.65f : PeakLevel * 0.78f + ownPeak * 0.22f;

                    // 2. Smart Ducking state machine (preserves user's Windows volume mixer level!)
                    var now = DateTime.UtcNow;
                    if (DuckingEnabled && otherActive)
                    {
                        if (otherAudioStart == DateTime.MinValue) otherAudioStart = now;
                        otherAudioLast = now;
                        if ((now - otherAudioStart).TotalMilliseconds > 280)
                        {
                            if (!IsDucked && !duckActive && ownVols.Count > 0)
                            {
                                float curVol;
                                if (ownVols[0].GetMasterVolume(out curVol) == 0 && curVol > 0.05f)
                                {
                                    savedUserGain = curVol;
                                    currentGain = curVol;
                                }
                            }
                            IsDucked = true;
                            duckActive = true;
                        }
                    }
                    else
                    {
                        otherAudioStart = DateTime.MinValue;
                        if (IsDucked && (now - otherAudioLast).TotalMilliseconds > 1600) IsDucked = false;
                        if (!DuckingEnabled) IsDucked = false;
                    }

                    if (duckActive)
                    {
                        float target = IsDucked ? Math.Min(savedUserGain, savedUserGain * DuckGain) : savedUserGain;
                        float step = target < currentGain ? 0.14f : 0.07f;
                        if (Math.Abs(target - currentGain) <= step)
                        {
                            currentGain = target;
                            if (!IsDucked) duckActive = false;
                        }
                        else
                        {
                            currentGain += Math.Sign(target - currentGain) * step;
                        }

                        Guid empty = Guid.Empty;
                        foreach (var v in ownVols)
                        {
                            try { v.SetMasterVolume(currentGain, ref empty); } catch { }
                            try { Marshal.ReleaseComObject(v); } catch { }
                        }
                    }
                    else
                    {
                        foreach (var v in ownVols) try { Marshal.ReleaseComObject(v); } catch { }
                    }
                }
                finally
                {
                    if (sessions != null) try { Marshal.ReleaseComObject(sessions); } catch { }
                    if (mgr != null) try { Marshal.ReleaseComObject(mgr); } catch { }
                    if (masterMeter != null) try { Marshal.ReleaseComObject(masterMeter); } catch { }
                    if (device != null) try { Marshal.ReleaseComObject(device); } catch { }
                    if (enumerator != null) try { Marshal.ReleaseComObject(enumerator); } catch { }
                }
            }
            catch
            {
                PeakLevel *= 0.85f;
            }
        }

        public static void RestoreVolume()
        {
            DuckingEnabled = false;
            if (!duckActive) return;
            IsDucked = false;
            currentGain = savedUserGain;
            try { Tick(); } catch { }
            duckActive = false;
        }

        static void RefreshOwnPids()
        {
            try
            {
                int self = Process.GetCurrentProcess().Id;
                ownPids.Clear();
                ownPids.Add(self);
                // Any msedgewebview2 process with SpotMini in its user-data-dir is ours;
                // cheaper & reliable without WMI: include all msedgewebview2 processes started by our app,
                // or simply match parent PID via Toolhelp32 snapshot.
                var parents = GetProcessParents();
                bool added = true;
                while (added)
                {
                    added = false;
                    foreach (var kv in parents)
                        if (ownPids.Contains(kv.Value) && ownPids.Add(kv.Key)) added = true;
                }
            }
            catch { }
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        struct PROCESSENTRY32
        {
            public uint dwSize, cntUsage, th32ProcessID;
            public IntPtr th32DefaultHeapID;
            public uint th32ModuleID, cntThreads, th32ParentProcessID;
            public int pcPriClassBase;
            public uint dwFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szExeFile;
        }

        [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint pid);
        [DllImport("kernel32.dll", CharSet = CharSet.Auto)] static extern bool Process32First(IntPtr h, ref PROCESSENTRY32 pe);
        [DllImport("kernel32.dll", CharSet = CharSet.Auto)] static extern bool Process32Next(IntPtr h, ref PROCESSENTRY32 pe);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);

        static Dictionary<int, int> GetProcessParents()
        {
            var map = new Dictionary<int, int>();
            IntPtr snap = CreateToolhelp32Snapshot(2, 0);
            if (snap == IntPtr.Zero || snap == new IntPtr(-1)) return map;
            try
            {
                var pe = new PROCESSENTRY32 { dwSize = (uint)Marshal.SizeOf(typeof(PROCESSENTRY32)) };
                if (Process32First(snap, ref pe))
                    do { map[(int)pe.th32ProcessID] = (int)pe.th32ParentProcessID; } while (Process32Next(snap, ref pe));
            }
            finally { CloseHandle(snap); }
            return map;
        }

        // ---------------- COM interfaces
        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        class MMDeviceEnumeratorCom { }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDeviceEnumerator
        {
            int EnumAudioEndpoints(int dataFlow, int stateMask, out IntPtr devices);
            int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDevice
        {
            int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object iface);
        }

        [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioSessionManager2
        {
            int GetAudioSessionControl(IntPtr audioSessionGuid, uint streamFlags, out IAudioSessionControl sessionControl);
            int GetSimpleAudioVolume(IntPtr audioSessionGuid, uint streamFlags, out ISimpleAudioVolume audioVolume);
            int GetSessionEnumerator(out IAudioSessionEnumerator sessionEnum);
        }

        [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioSessionEnumerator
        {
            int GetCount(out int sessionCount);
            int GetSession(int sessionCount, out IAudioSessionControl session);
        }

        [ComImport, Guid("F4B1A599-7266-4319-A8CA-E70ACB11E8CD"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioSessionControl
        {
            int GetState(out int state);
            int GetDisplayName([MarshalAs(UnmanagedType.LPWStr)] out string name);
            int SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string value, ref Guid eventContext);
            int GetIconPath([MarshalAs(UnmanagedType.LPWStr)] out string path);
            int SetIconPath([MarshalAs(UnmanagedType.LPWStr)] string value, ref Guid eventContext);
            int GetGroupingParam(out Guid groupingParam);
            int SetGroupingParam(ref Guid @override, ref Guid eventContext);
            int RegisterAudioSessionNotification(IntPtr newNotifications);
            int UnregisterAudioSessionNotification(IntPtr newNotifications);
        }

        [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioSessionControl2
        {
            int GetState(out int state);
            int GetDisplayName([MarshalAs(UnmanagedType.LPWStr)] out string name);
            int SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string value, ref Guid eventContext);
            int GetIconPath([MarshalAs(UnmanagedType.LPWStr)] out string path);
            int SetIconPath([MarshalAs(UnmanagedType.LPWStr)] string value, ref Guid eventContext);
            int GetGroupingParam(out Guid groupingParam);
            int SetGroupingParam(ref Guid @override, ref Guid eventContext);
            int RegisterAudioSessionNotification(IntPtr newNotifications);
            int UnregisterAudioSessionNotification(IntPtr newNotifications);
            int GetSessionIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string retVal);
            int GetSessionInstanceIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string retVal);
            int GetProcessId(out uint retVal);
            int IsSystemSoundsSession();
            int SetDuckingPreference(bool optOut);
        }

        [ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface ISimpleAudioVolume
        {
            int SetMasterVolume(float level, ref Guid eventContext);
            int GetMasterVolume(out float level);
            int SetMute(bool isMuted, ref Guid eventContext);
            int GetMute(out bool isMuted);
        }

        [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioMeterInformation
        {
            int GetPeakValue(out float peak);
        }
    }
}
