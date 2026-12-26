using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace ControlCentre
{
    // One app in the mixer. An app can hold several audio sessions; they move together.
    internal sealed class AudioApp
    {
        public string Key, Name, Path;
        public bool SystemSounds;
        public string Output;   // the device it is pinned to; null follows the default
        internal readonly HashSet<uint> Processes = new HashSet<uint>();
        internal readonly SortedSet<string> SessionIds = new SortedSet<string>(StringComparer.Ordinal);
        internal readonly List<Audio.ISimpleAudioVolume> Sessions = new List<Audio.ISimpleAudioVolume>();

        public double Level
        {
            get { Sessions[0].GetMasterVolume(out var v); return v; }
        }

        public bool Muted
        {
            get { Sessions[0].GetMute(out var m); return m; }
        }

        public void SetLevel(double level)
        {
            var g = Guid.Empty;
            foreach (var s in Sessions)
            {
                try
                {
                    s.SetMasterVolume((float)Math.Clamp(level, 0, 1), ref g);
                    if (level > 0) s.SetMute(false, ref g);
                }
                catch { /* this session has ended; the app's others still need the change */ }
            }
        }

        public void ToggleMute()
        {
            var g = Guid.Empty;
            bool mute;
            try { mute = !Muted; } catch { return; }   // the app has just closed
            foreach (var s in Sessions)
            {
                try { s.SetMute(mute, ref g); }
                catch { /* as above */ }
            }
        }
    }

    // A set of speakers or headphones that is plugged in and switched on.
    internal sealed record AudioOutput(string Id, string Name, bool IsDefault);

    internal static partial class Audio
    {
        [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceCollection
        {
            int GetCount(out int count);
            int Item(int index, out IMMDevice device);
        }

        [StructLayout(LayoutKind.Sequential)] private struct PropertyKey { public Guid Format; public int Id; }
        [StructLayout(LayoutKind.Sequential)] private struct PropVariant { public ushort Type, R1, R2, R3; public IntPtr Value, Extra; }

        [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IPropertyStore
        {
            int GetCount(out int count);
            int GetAt(int index, out PropertyKey key);
            int GetValue(ref PropertyKey key, out PropVariant value);
        }

        // Windows has no public way to change the default device. This is the interface the Sound
        // control panel uses; only SetDefaultEndpoint is called, the rest hold their places.
        [ComImport, Guid("F8679F50-850A-41CF-9C72-430F290290C8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IPolicyConfig
        {
            void GetMixFormat(); void GetDeviceFormat(); void ResetDeviceFormat(); void SetDeviceFormat();
            void GetProcessingPeriod(); void SetProcessingPeriod(); void GetShareMode(); void SetShareMode();
            void GetPropertyValue(); void SetPropertyValue();
            [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, int role);
        }

        [ComImport, Guid("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9")] private class PolicyConfig { }

        [DllImport("ole32.dll")] private static extern int PropVariantClear(ref PropVariant value);

        public static List<AudioOutput> Outputs()
        {
            var outputs = new List<AudioOutput>();
            try
            {
                var e = (IMMDeviceEnumerator)new Enumerator();
                string current = null;
                if (e.GetDefaultAudioEndpoint(0, 1, out var main) == 0) main.GetId(out current);
                e.EnumAudioEndpoints(0, 1, out var devices);   // speakers, active only
                devices.GetCount(out var count);
                for (int i = 0; i < count; i++)
                {
                    devices.Item(i, out var device);
                    device.GetId(out var id);
                    outputs.Add(new AudioOutput(id, DeviceName(device), id == current));
                }
            }
            catch { }
            return outputs;
        }

        private static string DeviceName(IMMDevice device)
        {
            device.OpenPropertyStore(0, out var store);
            var key = new PropertyKey { Format = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"), Id = 14 };   // friendly name
            store.GetValue(ref key, out var value);
            try { return value.Type == 31 ? Marshal.PtrToStringUni(value.Value) : "Speakers"; }
            finally { PropVariantClear(ref value); }
        }

        // Games, music and calls all move to the chosen device.
        public static void SetOutput(string id)
        {
            try
            {
                var policy = (IPolicyConfig)new PolicyConfig();
                for (int role = 0; role < 3; role++) policy.SetDefaultEndpoint(id, role);
            }
            catch { }
        }

        [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioSessionManager2
        {
            int GetAudioSessionControl(IntPtr session, int flags, out IntPtr control);
            int GetSimpleAudioVolume(IntPtr session, int flags, out IntPtr volume);
            int GetSessionEnumerator(out IAudioSessionEnumerator sessions);
        }

        [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioSessionEnumerator
        {
            int GetCount(out int count);
            int GetSession(int index, out IAudioSessionControl2 session);
        }

        [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioSessionControl2
        {
            // IAudioSessionControl
            int GetState(out int state);
            int GetDisplayName(out IntPtr name);
            int SetDisplayName(IntPtr name, IntPtr context);
            int GetIconPath(out IntPtr path);
            int SetIconPath(IntPtr path, IntPtr context);
            int GetGroupingParam(out Guid group);
            int SetGroupingParam(IntPtr group, IntPtr context);
            int RegisterAudioSessionNotification(IntPtr events);
            int UnregisterAudioSessionNotification(IntPtr events);
            // IAudioSessionControl2
            int GetSessionIdentifier(out IntPtr id);
            int GetSessionInstanceIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string id);
            [PreserveSig] int GetProcessId(out uint id);
            [PreserveSig] int IsSystemSoundsSession();
        }

        [ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        internal interface ISimpleAudioVolume
        {
            int SetMasterVolume(float level, ref Guid context);
            int GetMasterVolume(out float level);
            int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid context);
            int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
        }

        [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access, bool inherit, uint id);
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder name, ref int size);

        private static readonly Dictionary<string, string> Names = new Dictionary<string, string>();

        // Apps with an audio session: everything on the default device, plus whatever is playing on
        // or pinned to another one.
        public static List<AudioApp> Apps()
        {
            var apps = new Dictionary<string, AudioApp>(StringComparer.OrdinalIgnoreCase);
            foreach (var output in Outputs().OrderByDescending(o => o.IsDefault))
            {
                try
                {
                    var e = (IMMDeviceEnumerator)new Enumerator();
                    e.GetDevice(output.Id, out var device);
                    var iid = typeof(IAudioSessionManager2).GUID;
                    device.Activate(ref iid, 23, IntPtr.Zero, out var manager);
                    ((IAudioSessionManager2)manager).GetSessionEnumerator(out var sessions);
                    sessions.GetCount(out var count);
                    for (int i = 0; i < count; i++)
                    {
                        try { sessions.GetSession(i, out var session); Add(apps, session, output); }
                        catch { /* the app closed while we were looking */ }
                    }
                }
                catch { /* the device was unplugged */ }
            }
            return apps.Values.OrderBy(a => a.SystemSounds).ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        private static void Add(Dictionary<string, AudioApp> apps, IAudioSessionControl2 session, AudioOutput output)
        {
            session.GetState(out var state);
            if (state == 2) return;   // expired
            var system = session.IsSystemSoundsSession() == 0;
            session.GetProcessId(out var pid);
            var path = system ? null : ImagePath(pid);
            var name = system ? null : NameOf(path, pid);
            // Windows services play through svchost, which isn't an app anyone would recognise.
            // Its path is often off limits, so go by name.
            if (name is "svchost" or "Host Process for Windows Services") { system = true; path = null; }
            var pinned = system ? null : Pinned(pid);
            // Elsewhere than the default, idle leftovers would only clutter the list.
            if (!output.IsDefault && (system || (state != 1 && pinned != output.Id))) return;

            var key = system ? "system" : path ?? "pid " + pid;
            if (!apps.TryGetValue(key, out var app))
                apps[key] = app = new AudioApp { Key = key, Path = path, SystemSounds = system, Name = system ? "System sounds" : name };
            if (!system) app.Processes.Add(pid);
            session.GetSessionInstanceIdentifier(out var instance);
            app.SessionIds.Add(instance ?? "");
            app.Output ??= pinned;
            // The first session is the one the slider reads, so keep the pinned device's in front.
            var volume = (ISimpleAudioVolume)session;
            if (pinned == output.Id) app.Sessions.Insert(0, volume);
            else app.Sessions.Add(volume);
        }

        private static string ImagePath(uint pid)
        {
            var process = OpenProcess(0x1000, false, pid);   // query limited information: works for elevated apps too
            if (process == IntPtr.Zero) return null;
            try
            {
                var name = new StringBuilder(1024);
                var size = name.Capacity;
                return QueryFullProcessImageName(process, 0, name, ref size) ? name.ToString() : null;
            }
            finally { CloseHandle(process); }
        }

        private static string NameOf(string path, uint pid)
        {
            if (path == null)
            {
                try { return Process.GetProcessById((int)pid).ProcessName; }
                catch { return "App"; }
            }
            if (Names.TryGetValue(path, out var known)) return known;
            string name = null;
            try { name = FileVersionInfo.GetVersionInfo(path).FileDescription?.Trim(); }
            catch { }
            return Names[path] = string.IsNullOrEmpty(name) ? System.IO.Path.GetFileNameWithoutExtension(path) : name;
        }
    }
}
