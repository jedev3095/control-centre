using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using Windows.Devices.Radios;
using Windows.Media.Control;

namespace ControlCentre
{
    internal static class Shell
    {
        public static void Open(string target, string args = null)
        {
            try
            {
                Process.Start(new ProcessStartInfo(Environment.ExpandEnvironmentVariables(target), Environment.ExpandEnvironmentVariables(args ?? "")) { UseShellExecute = true });
            }
            catch (Exception e)
            {
                System.Windows.MessageBox.Show($"Couldn't open {target}\n\n{e.Message}", "Control Centre");
            }
        }
    }

    // ---- Core Audio ------------------------------------------------------------
    internal static partial class Audio
    {
        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] private class Enumerator { }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceEnumerator
        {
            int EnumAudioEndpoints(int flow, int mask, out IMMDeviceCollection devices);
            [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);
            int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDevice
        {
            int Activate(ref Guid iid, int ctx, IntPtr p, [MarshalAs(UnmanagedType.IUnknown)] out object o);
            int OpenPropertyStore(int access, out IPropertyStore store);
            int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
            int GetState(out int state);
        }

        [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioEndpointVolume
        {
            int RegisterControlChangeNotify(IntPtr n);
            int UnregisterControlChangeNotify(IntPtr n);
            int GetChannelCount(out int count);
            int SetMasterVolumeLevel(float db, ref Guid ctx);
            int SetMasterVolumeLevelScalar(float level, ref Guid ctx);
            int GetMasterVolumeLevel(out float db);
            int GetMasterVolumeLevelScalar(out float level);
            int SetChannelVolumeLevel(uint ch, float db, ref Guid ctx);
            int SetChannelVolumeLevelScalar(uint ch, float level, ref Guid ctx);
            int GetChannelVolumeLevel(uint ch, out float db);
            int GetChannelVolumeLevelScalar(uint ch, out float level);
            int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid ctx);
            int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
        }

        // flow: 0 = speakers, 1 = microphone. Looked up each time so device changes are picked up.
        private static IAudioEndpointVolume Endpoint(int flow)
        {
            try
            {
                var e = (IMMDeviceEnumerator)new Enumerator();
                if (e.GetDefaultAudioEndpoint(flow, 1, out var d) != 0) return null;
                var iid = typeof(IAudioEndpointVolume).GUID;
                d.Activate(ref iid, 23, IntPtr.Zero, out var o);
                return (IAudioEndpointVolume)o;
            }
            catch { return null; }
        }

        public static double? Volume
        {
            get { var v = Endpoint(0); if (v == null) return null; v.GetMasterVolumeLevelScalar(out var l); return l; }
        }

        public static void SetVolume(double level)
        {
            var v = Endpoint(0); if (v == null) return;
            var g = Guid.Empty;
            v.SetMasterVolumeLevelScalar((float)Math.Clamp(level, 0, 1), ref g);
            if (level > 0) v.SetMute(false, ref g);
        }

        public static bool? Muted(int flow)
        {
            var v = Endpoint(flow); if (v == null) return null; v.GetMute(out var m); return m;
        }

        public static void ToggleMute(int flow)
        {
            var v = Endpoint(flow); if (v == null) return;
            v.GetMute(out var m);
            var g = Guid.Empty;
            v.SetMute(!m, ref g);
        }
    }

    // ---- Brightness: WMI for laptop panels, DDC/CI for external monitors -------
    internal static class Brightness
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct PhysicalMonitor { public IntPtr Handle; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Name; }
        [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }

        [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(POINT p, uint flags);
        [DllImport("dxva2.dll")] private static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr h, out uint n);
        [DllImport("dxva2.dll")] private static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr h, uint n, [Out] PhysicalMonitor[] m);
        [DllImport("dxva2.dll")] private static extern bool GetMonitorBrightness(IntPtr h, out uint min, out uint cur, out uint max);
        [DllImport("dxva2.dll")] private static extern bool SetMonitorBrightness(IntPtr h, uint value);
        [DllImport("dxva2.dll")] private static extern bool DestroyPhysicalMonitors(uint n, PhysicalMonitor[] m);

        // DDC calls can take hundreds of ms, so they all run off the UI thread, one at a time.
        private static readonly object Gate = new object();
        private static int? pending;
        private static bool writing;

        private static T WithMonitor<T>(int x, int y, Func<IntPtr, T> f)
        {
            var h = MonitorFromPoint(new POINT { X = x, Y = y }, 2);
            if (!GetNumberOfPhysicalMonitorsFromHMONITOR(h, out var n) || n == 0) return default;
            var m = new PhysicalMonitor[n];
            if (!GetPhysicalMonitorsFromHMONITOR(h, n, m)) return default;
            try { return f(m[0].Handle); }
            finally { DestroyPhysicalMonitors(n, m); }
        }

        // With external, only a monitor on a cable counts, not a laptop's own screen.
        public static Task<double?> Get(int x, int y, bool external = false) => Task.Run<double?>(() =>
        {
            lock (Gate)
            {
                var ddc = WithMonitor<double?>(x, y, h =>
                    GetMonitorBrightness(h, out var min, out var cur, out var max) && max > min
                        ? (cur - (double)min) / (max - min) : null);
                if (ddc != null || external) return ddc;
                try
                {
                    using var s = new ManagementObjectSearcher(@"root\WMI", "SELECT CurrentBrightness FROM WmiMonitorBrightness");
                    foreach (ManagementObject o in s.Get()) return Convert.ToDouble(o["CurrentBrightness"]) / 100;
                }
                catch { }
                return null;
            }
        });

        private static (int X, int Y, double Level, long At) last;

        // What this screen was set to in the last few seconds, to save asking it again.
        public static double? Recent(int x, int y) =>
            last.At != 0 && last.X == x && last.Y == y && Environment.TickCount64 - last.At < 3000 ? last.Level : null;

        // Keeps only the newest value while the slider is being dragged.
        public static void Set(int x, int y, double level)
        {
            last = (x, y, Math.Clamp(level, 0, 1), Environment.TickCount64);
            lock (Gate2)
            {
                pending = (int)Math.Round(Math.Clamp(level, 0, 1) * 100);
                if (writing) return;
                writing = true;
            }
            Task.Run(() =>
            {
                while (true)
                {
                    int value;
                    lock (Gate2)
                    {
                        if (pending == null) { writing = false; return; }
                        value = pending.Value; pending = null;
                    }
                    try { lock (Gate) Apply(x, y, value); } catch { }
                    Thread.Sleep(40);
                }
            });
        }

        private static readonly object Gate2 = new object();

        private static void Apply(int x, int y, int percent)
        {
            bool ok = WithMonitor(x, y, h =>
                GetMonitorBrightness(h, out var min, out _, out var max) && max > min &&
                SetMonitorBrightness(h, min + (uint)((max - min) * percent / 100)));
            if (ok) return;
            using var s = new ManagementObjectSearcher(@"root\WMI", "SELECT * FROM WmiMonitorBrightnessMethods");
            foreach (ManagementObject o in s.Get()) o.InvokeMethod("WmiSetBrightness", new object[] { 1u, (byte)percent });
        }
    }

    // ---- Wi-Fi / Bluetooth -----------------------------------------------------
    internal static class Radios
    {
        public static async Task<IReadOnlyList<Radio>> All()
        {
            try { return await Radio.GetRadiosAsync(); }
            catch { return Array.Empty<Radio>(); }
        }

        public static async Task Set(IEnumerable<Radio> radios, bool on)
        {
            try
            {
                await Radio.RequestAccessAsync();
                foreach (var r in radios) await r.SetStateAsync(on ? RadioState.On : RadioState.Off);
            }
            catch { }
        }
    }

    // ---- Now playing -----------------------------------------------------------
    internal static class Media
    {
        private static GlobalSystemMediaTransportControlsSessionManager manager;

        public static async Task<GlobalSystemMediaTransportControlsSession> Current()
        {
            try
            {
                manager ??= await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
                return manager.GetCurrentSession();
            }
            catch { return null; }
        }

        [DllImport("user32.dll")] private static extern void keybd_event(byte vk, byte scan, uint flags, IntPtr extra);

        public static void Key(byte vk) { keybd_event(vk, 0, 0, IntPtr.Zero); keybd_event(vk, 0, 2, IntPtr.Zero); }
    }

    // ---- Misc toggles ----------------------------------------------------------
    internal static class SystemToggles
    {
        private const string Personalise = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SendMessageTimeout(IntPtr hwnd, uint msg, IntPtr w, string l, uint flags, uint timeout, out IntPtr result);
        [DllImport("kernel32.dll")] private static extern uint SetThreadExecutionState(uint flags);
        [DllImport("user32.dll")] private static extern bool LockWorkStation();
        [DllImport("powrprof.dll")] private static extern bool SetSuspendState(bool hibernate, bool force, bool disableWake);

        public static bool DarkMode
        {
            get { using var k = Registry.CurrentUser.OpenSubKey(Personalise); return (k?.GetValue("AppsUseLightTheme") as int?) == 0; }
            set
            {
                using (var k = Registry.CurrentUser.CreateSubKey(Personalise))
                {
                    k.SetValue("AppsUseLightTheme", value ? 0 : 1);
                    k.SetValue("SystemUsesLightTheme", value ? 0 : 1);
                }
                // Off the UI thread: a hung window elsewhere would otherwise stall us.
                Task.Run(() => SendMessageTimeout((IntPtr)0xffff, 0x001A, IntPtr.Zero, "ImmersiveColorSet", 2, 200, out _));
            }
        }

        private static bool awake;
        public static bool KeepAwake
        {
            get => awake;
            set { awake = value; SetThreadExecutionState(0x80000000u | (value ? 0x00000003u : 0u)); }
        }

        public static void Lock() => LockWorkStation();
        public static void Sleep() => Task.Run(() => SetSuspendState(false, false, false));

        public static bool StartWithWindows
        {
            get { using var k = Registry.CurrentUser.OpenSubKey(RunKey); return k?.GetValue("ControlCentre") != null; }
            set
            {
                using var k = Registry.CurrentUser.CreateSubKey(RunKey);
                if (value) k.SetValue("ControlCentre", $"\"{Environment.ProcessPath}\" --background");
                else k.DeleteValue("ControlCentre", false);
            }
        }
    }

    // ---- CPU / RAM / disk ------------------------------------------------------
    internal static class Stats
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct MemStatus { public uint Length, Load; public ulong Total, Avail, TotalPage, AvailPage, TotalVirt, AvailVirt, AvailExt; }
        [DllImport("kernel32.dll")] private static extern bool GlobalMemoryStatusEx(ref MemStatus s);
        [DllImport("kernel32.dll")] private static extern bool GetSystemTimes(out long idle, out long kernel, out long user);

        private static long lastIdle, lastTotal;
        private static double cpu;

        public static double Cpu()
        {
            if (GetSystemTimes(out var idle, out var kernel, out var user))
            {
                long total = kernel + user, dt = total - lastTotal;
                if (dt > 0 && lastTotal != 0) cpu = Math.Clamp(1 - (double)(idle - lastIdle) / dt, 0, 1);
                lastIdle = idle; lastTotal = total;
            }
            return cpu;
        }

        public static double Ram()
        {
            var m = new MemStatus { Length = (uint)Marshal.SizeOf<MemStatus>() };
            return GlobalMemoryStatusEx(ref m) ? m.Load / 100.0 : 0;
        }

        public static double Disk()
        {
            try
            {
                var d = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory));
                return 1 - (double)d.AvailableFreeSpace / d.TotalSize;
            }
            catch { return 0; }
        }
    }
}
