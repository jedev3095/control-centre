using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace ControlCentre
{
    // Windows only sends a keyboard's brightness keys to a laptop's own screen. This listens for
    // them and moves an external monitor instead. Keyboards that handle the keys privately, as many
    // laptops do, never report them and can't be heard.
    internal sealed class BrightnessKeys
    {
        [StructLayout(LayoutKind.Sequential)] private struct RawDevice { public ushort Page, Usage; public uint Flags; public IntPtr Window; }

        [DllImport("user32.dll")] private static extern bool RegisterRawInputDevices(RawDevice[] devices, uint count, uint size);
        [DllImport("user32.dll")] private static extern uint GetRawInputData(IntPtr input, uint command, byte[] data, ref uint size, uint header);
        [DllImport("user32.dll")] private static extern uint GetRawInputDeviceInfo(IntPtr device, uint command, byte[] data, ref uint size);
        [DllImport("hid.dll")] private static extern int HidP_GetUsages(int type, ushort page, ushort collection, [Out] ushort[] usages, ref uint count, byte[] device, byte[] report, uint length);
        [DllImport("hid.dll")] private static extern uint HidP_MaxUsageListLength(int type, ushort page, byte[] device);

        private const ushort Consumer = 0x0C, Up = 0x6F, Down = 0x70;
        private readonly IntPtr window;
        private readonly Action<int> pressed;
        private readonly Dictionary<IntPtr, byte[]> layouts = new Dictionary<IntPtr, byte[]>();
        private readonly HashSet<IntPtr> held = new HashSet<IntPtr>();

        // pressed gets +1 or -1.
        public BrightnessKeys(IntPtr window, Action<int> pressed)
        {
            this.window = window;
            this.pressed = pressed;
        }

        public bool Listen(bool on)
        {
            const uint background = 0x100, remove = 1;
            var device = new RawDevice { Page = Consumer, Usage = 1, Flags = on ? background : remove, Window = on ? window : IntPtr.Zero };
            return RegisterRawInputDevices(new[] { device }, 1, (uint)Marshal.SizeOf<RawDevice>());
        }

        // Handles WM_INPUT.
        public void Input(IntPtr handle)
        {
            const uint input = 0x10000003, preparsed = 0x20000005;
            var header = (uint)(8 + 2 * IntPtr.Size);
            uint size = 0;
            GetRawInputData(handle, input, null, ref size, header);
            var data = new byte[size];
            if (size < header + 8 || GetRawInputData(handle, input, data, ref size, header) != size) return;
            if (BitConverter.ToUInt32(data, 0) != 2) return;   // not a plain HID device
            var device = (IntPtr)BitConverter.ToInt64(data, 8);

            if (!layouts.TryGetValue(device, out var layout))
            {
                uint length = 0;
                GetRawInputDeviceInfo(device, preparsed, null, ref length);
                layout = new byte[length];
                if (length == 0 || GetRawInputDeviceInfo(device, preparsed, layout, ref length) == uint.MaxValue) return;
                layouts[device] = layout;
            }

            int each = BitConverter.ToInt32(data, (int)header), count = BitConverter.ToInt32(data, (int)header + 4);
            for (int i = 0; i < count && header + 8 + (long)each * (i + 1) <= data.Length; i++)
            {
                var direction = Direction(layout, data.AsSpan((int)header + 8 + each * i, each).ToArray());
                // One step a press, however many reports arrive while the key is down.
                if (direction == 0) held.Remove(device);
                else if (held.Add(device)) pressed(direction);
            }
        }

        // +1, -1, or 0 when neither key is down in this report.
        internal static int Direction(byte[] layout, byte[] report)
        {
            var count = HidP_MaxUsageListLength(0, Consumer, layout);
            if (count == 0) return 0;
            var usages = new ushort[count];
            if (HidP_GetUsages(0, Consumer, 0, usages, ref count, layout, report, (uint)report.Length) != 0x110000) return 0;
            for (int i = 0; i < count; i++)
            {
                if (usages[i] == Up) return 1;
                if (usages[i] == Down) return -1;
            }
            return 0;
        }
    }

    internal sealed partial class Overlay
    {
        private int brightnessSteps;
        private bool readingBrightness;

        // Moves the monitor the control centre is on, or the one with the mouse when it is closed.
        public async void StepBrightness(int direction)
        {
            brightnessSteps += direction;
            if (readingBrightness) return;   // counted; applied when the monitor answers
            var at = IsVisible ? MonitorPoint : Middle(System.Windows.Forms.Screen.FromPoint(System.Windows.Forms.Cursor.Position).Bounds);
            var level = Brightness.Recent(at.X, at.Y);
            if (level == null)
            {
                readingBrightness = true;
                try { level = await Brightness.Get(at.X, at.Y, true); }
                finally { readingBrightness = false; }
            }
            var steps = brightnessSteps;
            brightnessSteps = 0;
            if (level == null || steps == 0) return;   // a laptop's own screen, which Windows moves itself
            var next = Math.Clamp(level.Value + steps * 0.1, 0, 1);
            Brightness.Set(at.X, at.Y, next);
            foreach (var view in views) view.ShowBrightness?.Invoke(next);
        }

        private static System.Drawing.Point Middle(System.Drawing.Rectangle b) => new System.Drawing.Point(b.X + b.Width / 2, b.Y + b.Height / 2);
    }
}
