using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace ControlCentre
{
    // Battery level, and the power mode from Settings > Power.
    internal static class Power
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct Status { public byte Line, Flag, Percent, Saver; public int Left, Full; }

        [DllImport("kernel32.dll")] private static extern bool GetSystemPowerStatus(out Status status);
        [DllImport("kernel32.dll")] private static extern IntPtr LocalFree(IntPtr memory);
        [DllImport("powrprof.dll")] private static extern uint PowerGetActiveScheme(IntPtr root, out IntPtr scheme);
        [DllImport("powrprof.dll")] private static extern uint PowerReadACValueIndex(IntPtr root, IntPtr scheme, ref Guid group, ref Guid setting, out uint value);
        // Not documented, but what the Settings page has used since the modes were added.
        [DllImport("powrprof.dll")] private static extern uint PowerGetEffectiveOverlayScheme(out Guid mode);
        [DllImport("powrprof.dll")] private static extern uint PowerSetActiveOverlayScheme(Guid mode);

        public static readonly (Guid Id, string Name, string Glyph)[] Modes =
        {
            (new Guid("961cc777-2547-4f9d-8174-7d86181b8a7a"), "Best efficiency", "\uEC48"),
            (Guid.Empty, "Balanced", "\uEC49"),
            (new Guid("ded574b5-45a0-4f42-8737-46345c09c238"), "Best performance", "\uEC4A"),
        };

        // Percent is null without a battery. Left is only known while running on one.
        public static (int? Percent, bool PluggedIn, TimeSpan? Left) Battery()
        {
            if (!GetSystemPowerStatus(out var s)) return (null, true, null);
            var none = s.Flag == 255 || (s.Flag & 128) != 0 || s.Percent > 100;
            return (none ? null : s.Percent, s.Line != 0, s.Line == 0 && s.Left > 0 ? TimeSpan.FromSeconds(s.Left) : null);
        }

        // The modes adjust the Balanced plan; on any other plan Windows ignores them.
        public static bool HasModes
        {
            get
            {
                var scheme = IntPtr.Zero;
                try
                {
                    if (PowerGetActiveScheme(IntPtr.Zero, out scheme) != 0) return false;
                    var none = new Guid("fea3413e-7e05-4911-9a71-700331f1c294");
                    var personality = new Guid("245d8541-3943-4422-b025-13a784f679b7");
                    return PowerReadACValueIndex(IntPtr.Zero, scheme, ref none, ref personality, out var kind) == 0 && kind == 2;
                }
                catch (EntryPointNotFoundException) { return false; }
                finally { if (scheme != IntPtr.Zero) LocalFree(scheme); }
            }
        }

        public static Guid? Mode
        {
            get
            {
                try { return PowerGetEffectiveOverlayScheme(out var mode) == 0 ? mode : null; }
                catch (EntryPointNotFoundException) { return null; }
            }
            set
            {
                try { if (value != null) PowerSetActiveOverlayScheme(value.Value); }
                catch (EntryPointNotFoundException) { }
            }
        }
    }

    // HDR for one screen, like Win+Alt+B but for the screen the control centre is on.
    internal static class Hdr
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct DisplayPath
        {
            public long SourceAdapter; public uint SourceId, SourceMode, SourceStatus;
            public uint TargetAdapterLow, TargetAdapterHigh; public uint TargetId, TargetMode, Technology, Rotation, Scaling, RateTop, RateBottom, Scan, Available, TargetStatus;
            public uint Flags;
        }

        [DllImport("user32.dll")] private static extern int GetDisplayConfigBufferSizes(uint flags, out uint paths, out uint modes);
        [DllImport("user32.dll")] private static extern int QueryDisplayConfig(uint flags, ref uint pathCount, [Out] DisplayPath[] paths, ref uint modeCount, byte[] modes, IntPtr topology);
        [DllImport("user32.dll")] private static extern int DisplayConfigGetDeviceInfo(byte[] packet);
        [DllImport("user32.dll")] private static extern int DisplayConfigSetDeviceInfo(byte[] packet);

        private static volatile bool switching;
        private static bool wanted;

        // Null when the screen can't do HDR.
        public static bool? State(System.Drawing.Point point)
        {
            // Asking in the middle of a switch would hold up the window until it finished.
            if (switching) return wanted;
            return Find(point, out _, out _) is { } on ? on : null;
        }

        // False if there is nothing to switch. The screen goes black for a moment, so it runs in the background.
        public static bool Toggle(System.Drawing.Point point)
        {
            if (switching) return true;
            if (Find(point, out var target, out var modern) is not bool on) return false;
            wanted = !on;
            switching = true;
            Task.Run(() =>
            {
                try
                {
                    // Windows 11 24H2 has a call for HDR alone; before that it was "advanced colour".
                    var set = Packet(modern ? 16u : 10u, 24, target.Adapter, target.Id);
                    set[20] = (byte)(wanted ? 1 : 0);
                    DisplayConfigSetDeviceInfo(set);
                }
                finally { switching = false; }
            });
            return true;
        }

        private static byte[] Packet(uint type, int size, ulong adapter, uint id)
        {
            var packet = new byte[size];
            BitConverter.TryWriteBytes(packet.AsSpan(0), type);
            BitConverter.TryWriteBytes(packet.AsSpan(4), size);
            BitConverter.TryWriteBytes(packet.AsSpan(8), adapter);
            BitConverter.TryWriteBytes(packet.AsSpan(16), id);
            return packet;
        }

        private static bool? Find(System.Drawing.Point point, out (ulong Adapter, uint Id) target, out bool modern)
        {
            target = default;
            modern = false;
            var screen = System.Windows.Forms.Screen.FromPoint(point).DeviceName;
            if (GetDisplayConfigBufferSizes(2, out var pathCount, out var modeCount) != 0) return null;   // active screens only
            var paths = new DisplayPath[pathCount];
            if (QueryDisplayConfig(2, ref pathCount, paths, ref modeCount, new byte[modeCount * 64], IntPtr.Zero) != 0) return null;
            for (int i = 0; i < pathCount; i++)
            {
                var name = Packet(1, 84, (ulong)paths[i].SourceAdapter, paths[i].SourceId);
                if (DisplayConfigGetDeviceInfo(name) != 0) continue;
                if (System.Text.Encoding.Unicode.GetString(name, 20, 64).Split('\0')[0] != screen) continue;

                target = (paths[i].TargetAdapterLow | (ulong)paths[i].TargetAdapterHigh << 32, paths[i].TargetId);
                var info = Packet(15, 36, target.Adapter, target.Id);
                if (DisplayConfigGetDeviceInfo(info) == 0)
                {
                    modern = true;
                    if ((info[20] & 0x10) != 0) return (info[20] & 0x20) != 0;
                    continue;
                }
                info = Packet(9, 32, target.Adapter, target.Id);
                if (DisplayConfigGetDeviceInfo(info) == 0 && (info[20] & 1) != 0 && (info[20] & 8) == 0) return (info[20] & 2) != 0;
            }
            return null;
        }
    }
}
