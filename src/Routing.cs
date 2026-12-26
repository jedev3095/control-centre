using System;
using System.Runtime.InteropServices;

namespace ControlCentre
{
    // Which device one app plays through: the same setting as Windows' own volume mixer page.
    // Windows has no public API for it, so this uses the internal one behind that page.
    internal static partial class Audio
    {
        // Declared as IUnknown because .NET can no longer marshal IInspectable itself, so the
        // placeholders are IInspectable's three methods and then nineteen we never call.
        [ComImport, Guid("AB3D4648-E242-459F-B02F-541C70306324"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioPolicyConfig
        {
            void P01(); void P02(); void P03(); void P04(); void P05(); void P06(); void P07(); void P08();
            void P09(); void P10(); void P11(); void P12(); void P13(); void P14(); void P15(); void P16();
            void P17(); void P18(); void P19(); void P20(); void P21(); void P22();
            [PreserveSig] int SetPersistedDefaultAudioEndpoint(uint process, int flow, int role, IntPtr device);
            [PreserveSig] int GetPersistedDefaultAudioEndpoint(uint process, int flow, int role, out IntPtr device);
        }

        [DllImport("combase.dll")] private static extern int RoGetActivationFactory(IntPtr className, ref Guid iid, out IntPtr factory);
        [DllImport("combase.dll", CharSet = CharSet.Unicode)] private static extern int WindowsCreateString(string text, int length, out IntPtr result);
        [DllImport("combase.dll")] private static extern int WindowsDeleteString(IntPtr text);
        [DllImport("combase.dll")] private static extern IntPtr WindowsGetStringRawBuffer(IntPtr text, out uint length);

        private const string DevicePrefix = @"\\?\SWD#MMDEVAPI#";
        private const string RenderSuffix = "#{e6327cad-dcec-4949-ae8a-991e976a79d2}";

        private static IAudioPolicyConfig routing;
        private static bool routingTried;

        private static IAudioPolicyConfig Routing
        {
            get
            {
                if (routingTried) return routing;
                routingTried = true;
                const string name = "Windows.Media.Internal.AudioPolicyConfig";
                WindowsCreateString(name, name.Length, out var className);
                try
                {
                    var iid = typeof(IAudioPolicyConfig).GUID;
                    if (RoGetActivationFactory(className, ref iid, out var factory) == 0)
                    {
                        routing = (IAudioPolicyConfig)Marshal.GetObjectForIUnknown(factory);
                        Marshal.Release(factory);
                    }
                }
                catch { routing = null; }
                finally { WindowsDeleteString(className); }
                return routing;
            }
        }

        // False on a Windows version that doesn't have it; the mixer then leaves the choice out.
        public static bool CanRoute => Routing != null;

        // The device id the app is pinned to, or null when it follows the default.
        private static string Pinned(uint process)
        {
            if (Routing == null || Routing.GetPersistedDefaultAudioEndpoint(process, 0, 1, out var text) != 0 || text == IntPtr.Zero) return null;
            var id = Marshal.PtrToStringUni(WindowsGetStringRawBuffer(text, out var length), (int)length);
            WindowsDeleteString(text);
            if (id.StartsWith(DevicePrefix, StringComparison.OrdinalIgnoreCase)) id = id.Substring(DevicePrefix.Length);
            if (id.EndsWith(RenderSuffix, StringComparison.OrdinalIgnoreCase)) id = id.Substring(0, id.Length - RenderSuffix.Length);
            return id.Length == 0 ? null : id;
        }

        // Pins the app to a device, or with null puts it back on the default.
        public static void Route(AudioApp app, string device)
        {
            if (Routing == null) return;
            var text = IntPtr.Zero;
            if (device != null)
            {
                var full = DevicePrefix + device + RenderSuffix;
                WindowsCreateString(full, full.Length, out text);
            }
            try
            {
                foreach (var process in app.Processes)
                    for (int role = 0; role < 2; role++) Routing.SetPersistedDefaultAudioEndpoint(process, 0, role, text);
            }
            finally { if (text != IntPtr.Zero) WindowsDeleteString(text); }
        }
    }
}
