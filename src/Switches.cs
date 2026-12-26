using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace ControlCentre
{
    // Windows has no public switch for night light, so this writes the same record the Settings
    // page does; Windows watches it and reacts at once. Anything unfamiliar is left alone.
    internal static class NightLight
    {
        private const string Store = @"Software\Microsoft\Windows\CurrentVersion\CloudStore\Store\DefaultAccount\Current";
        private const string Key = Store + @"\default$windows.data.bluelightreduction.bluelightreductionstate\windows.data.bluelightreduction.bluelightreductionstate";

        // The record: Start, time written (Unix seconds), Middle, body length, body, three zeros.
        // The body: Body, then On if night light is on, then Changed and the time it was switched, zero.
        private static readonly byte[] Start = { 0x43, 0x42, 1, 0, 0x0A, 2, 1, 0, 0x2A, 6 };
        private static readonly byte[] Middle = { 0x2A, 0x2B, 0x0E };
        private static readonly byte[] Body = { 0x43, 0x42, 1, 0 };
        private static readonly byte[] On = { 0x10, 0 };
        private static readonly byte[] Changed = { 0xD0, 0x0A, 2, 0xC6, 0x14 };

        // Null when it can't be read.
        public static bool? State
        {
            get
            {
                try
                {
                    using var k = Registry.CurrentUser.OpenSubKey(Key);
                    return Read(k?.GetValue("Data") as byte[], out _);
                }
                catch { return null; }
            }
        }

        // False, changing nothing, if this Windows version keeps it some other way.
        public static bool Toggle()
        {
            try
            {
                using var k = Registry.CurrentUser.OpenSubKey(Key, true) ?? Create();
                var data = k?.GetValue("Data");
                bool on = false;
                ulong written = 0;
                // There is no record until night light is first used, which means it is off.
                if (k != null && data == null) { }
                else if (Read(data as byte[], out written) is bool read) on = read;
                else return false;
                // Windows ignores a record that isn't newer than the last.
                var now = Math.Max((ulong)DateTimeOffset.UtcNow.ToUnixTimeSeconds(), written + 1);
                k.SetValue("Data", Write(!on, now, (ulong)DateTime.UtcNow.ToFileTimeUtc()), RegistryValueKind.Binary);
                if (data == null) Task.Run(TurnOnAgain);
                return true;
            }
            catch { return false; }
        }

        // Windows answers a brand new record by switching it back off, once. After that it listens.
        private static async Task TurnOnAgain()
        {
            for (int i = 0; i < 20; i++)
            {
                await Task.Delay(100);
                if (State == false) { Toggle(); return; }
            }
        }

        // Only where Windows keeps its other records the same way.
        private static RegistryKey Create()
        {
            using var store = Registry.CurrentUser.OpenSubKey(Store);
            return store != null && Array.Exists(store.GetSubKeyNames(), n => n.StartsWith("default$windows.data.", StringComparison.OrdinalIgnoreCase))
                ? Registry.CurrentUser.CreateSubKey(Key) : null;
        }

        internal static byte[] Write(bool on, ulong written, ulong switched)
        {
            var body = new List<byte>(Body);
            if (on) body.AddRange(On);
            body.AddRange(Changed);
            AddNumber(body, switched);
            body.Add(0);

            var data = new List<byte>(Start);
            AddNumber(data, written);
            data.AddRange(Middle);
            data.Add((byte)body.Count);
            data.AddRange(body);
            data.AddRange(new byte[3]);
            return data.ToArray();
        }

        internal static bool? Read(byte[] data, out ulong written)
        {
            written = 0;
            if (data == null || !data.AsSpan().StartsWith(Start)) return null;
            int i = Start.Length;
            for (int shift = 0; ; shift += 7)
            {
                if (i >= data.Length || shift > 56) return null;
                written |= (ulong)(data[i] & 0x7F) << shift;
                if (data[i++] < 0x80) break;
            }
            var rest = data.AsSpan(i);
            if (!rest.StartsWith(Middle) || rest.Length < Middle.Length + 1) return null;
            var length = rest[Middle.Length];
            rest = rest.Slice(Middle.Length + 1);
            if (rest.Length < length || !rest.StartsWith(Body)) return null;
            return rest.Slice(Body.Length).StartsWith(On);
        }

        // Seven bits at a time, lowest first.
        private static void AddNumber(List<byte> to, ulong value)
        {
            for (; value >= 0x80; value >>= 7) to.Add((byte)(value | 0x80));
            to.Add((byte)value);
        }
    }

    // Do not disturb, through the internal interface behind the bell in the notification centre.
    internal static class DoNotDisturb
    {
        [ComImport, Guid("6BFF4732-81EC-4FFB-AE67-B6C1BC29631F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IQuietHoursSettings
        {
            [PreserveSig] int GetUserSelectedProfile([MarshalAs(UnmanagedType.LPWStr)] out string profile);
            [PreserveSig] int SetUserSelectedProfile([MarshalAs(UnmanagedType.LPWStr)] string profile);
        }

        [ComImport, Guid("F53321FA-34F8-4B7F-B9A3-361877CB94CF")] private class QuietHoursSettings { }

        private const string Off = "Microsoft.QuietHoursProfile.Unrestricted", PriorityOnly = "Microsoft.QuietHoursProfile.PriorityOnly";

        // Null when it can't be read.
        public static bool? State
        {
            get
            {
                try
                {
                    var settings = (IQuietHoursSettings)new QuietHoursSettings();
                    if (settings.GetUserSelectedProfile(out var profile) != 0 || string.IsNullOrEmpty(profile)) return null;
                    return !profile.Equals(Off, StringComparison.OrdinalIgnoreCase);
                }
                catch { return null; }
            }
        }

        // False if this Windows version doesn't have it.
        public static bool Toggle()
        {
            try
            {
                return State is bool on && ((IQuietHoursSettings)new QuietHoursSettings()).SetUserSelectedProfile(on ? Off : PriorityOnly) == 0;
            }
            catch { return false; }
        }
    }
}
