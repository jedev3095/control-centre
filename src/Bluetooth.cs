using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;
using Windows.Devices.Radios;

namespace ControlCentre
{
    // CanConnect: Windows only lets a program connect sound devices. Mice, keyboards and pads
    // connect themselves when they are switched on. For a sound device, Connected means sound can
    // play: it can hold a Bluetooth link without that, for one after being used with a phone.
    internal sealed record BluetoothItem(Guid Container, string Name, bool Connected, bool CanConnect, ulong Address);

    internal static class BluetoothDevices
    {
        // What is being connected (true) or disconnected (false) right now.
        public static readonly ConcurrentDictionary<Guid, bool> Changing = new ConcurrentDictionary<Guid, bool>();

        public static Task<List<BluetoothItem>> All() => Task.Run(async () =>
        {
            const string container = "System.Devices.Aep.ContainerId", connected = "System.Devices.Aep.IsConnected", address = "System.Devices.Aep.DeviceAddress";
            var found = new Dictionary<Guid, BluetoothItem>();
            var sound = Audio.BluetoothSound();
            foreach (var selector in new[] { BluetoothDevice.GetDeviceSelectorFromPairingState(true), BluetoothLEDevice.GetDeviceSelectorFromPairingState(true) })
            {
                try
                {
                    foreach (var d in await DeviceInformation.FindAllAsync(selector, new[] { container, connected, address }, DeviceInformationKind.AssociationEndpoint))
                    {
                        if (string.IsNullOrWhiteSpace(d.Name) || !d.Properties.TryGetValue(container, out var c) || c is not Guid id) continue;
                        var on = d.Properties.TryGetValue(connected, out var v) && v is true;
                        // One device can be paired both ways, as classic and low energy.
                        found.TryGetValue(id, out var known);
                        // The classic address, looked up first, is the one sound uses.
                        var at = known?.Address ?? (d.Properties.TryGetValue(address, out var a) ? ParseAddress(a as string) : 0);
                        var canConnect = sound.TryGetValue(id, out var playing);
                        found[id] = new BluetoothItem(id, known?.Name ?? d.Name, canConnect ? playing : on || known?.Connected == true, canConnect, at);
                    }
                }
                catch { /* no Bluetooth adapter, or it was just removed */ }
            }
            return found.Values.OrderByDescending(d => d.Connected).ThenByDescending(d => d.CanConnect).ThenBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        });

        // True once it has happened, which takes a few seconds; false if the device never answers.
        public static async Task<bool> Set(BluetoothItem device, bool connect)
        {
            if (!Changing.TryAdd(device.Container, connect)) return true;   // already on its way
            try
            {
                return await Task.Run(async () =>
                {
                    async Task<bool> Reached(int ms)
                    {
                        for (var end = Environment.TickCount64 + ms; Environment.TickCount64 < end; await Task.Delay(250))
                            if ((Audio.BluetoothSound().TryGetValue(device.Container, out var playing) && playing) == connect) return true;
                        return false;
                    }
                    if (!connect)
                    {
                        Audio.AskBluetooth(device.Container, false);
                        DropLink(device.Address);
                        return await Reached(8000);
                    }
                    for (int attempt = 0; attempt < 2; attempt++)
                    {
                        // Windows says yes and then does nothing if a link without sound is still up.
                        DropLink(device.Address);
                        await Task.Delay(1000);
                        if (Audio.AskBluetooth(device.Container, true) && await Reached(10000)) return true;
                    }
                    return false;
                });
            }
            finally { Changing.TryRemove(device.Container, out _); }
        }

        internal static ulong ParseAddress(string text) =>
            ulong.TryParse((text ?? "").Replace(":", ""), System.Globalization.NumberStyles.HexNumber, null, out var address) ? address : 0;

        [StructLayout(LayoutKind.Sequential)] private struct RadioSearch { public uint Size; }
        [DllImport("bthprops.cpl")] private static extern IntPtr BluetoothFindFirstRadio(ref RadioSearch search, out IntPtr radio);
        [DllImport("bthprops.cpl")] private static extern bool BluetoothFindRadioClose(IntPtr search);
        [DllImport("kernel32.dll")] private static extern bool DeviceIoControl(IntPtr device, uint code, ref ulong input, uint inputSize, IntPtr output, uint outputSize, out uint returned, IntPtr overlapped);
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);

        private static void DropLink(ulong address)
        {
            if (address == 0) return;
            var options = new RadioSearch { Size = (uint)Marshal.SizeOf<RadioSearch>() };
            var search = BluetoothFindFirstRadio(ref options, out var radio);
            if (search == IntPtr.Zero) return;
            BluetoothFindRadioClose(search);
            DeviceIoControl(radio, 0x41000C, ref address, 8, IntPtr.Zero, 0, out _, IntPtr.Zero);   // IOCTL_BTH_DISCONNECT_DEVICE
            CloseHandle(radio);
        }
    }

    // The sound side: a Bluetooth headset's driver can be told to connect or disconnect, which is
    // what the button on Windows' own Sound page does.
    internal static partial class Audio
    {
        [ComImport, Guid("2A07407E-6497-4A18-9787-32F79BD0D98F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IDeviceTopology
        {
            [PreserveSig] int GetConnectorCount(out uint count);
            [PreserveSig] int GetConnector(uint index, out IConnector connector);
        }

        [ComImport, Guid("9C2C4058-23F5-41DE-877A-DF3AF236A09E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IConnector
        {
            void P1(); void P2(); void P3(); void P4(); void P5(); void P6(); void P7();   // never called
            [PreserveSig] int GetDeviceIdConnectedTo([MarshalAs(UnmanagedType.LPWStr)] out string id);
        }

        [StructLayout(LayoutKind.Sequential)] private struct KsProperty { public Guid Set; public uint Id, Flags; }

        [ComImport, Guid("28F54685-06FD-11D2-B27A-00A0C9223196"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IKsControl
        {
            [PreserveSig] int Property(ref KsProperty property, uint length, IntPtr data, uint dataLength, out uint returned);
        }

        // The Bluetooth sound devices, and whether each can play or record right now.
        public static Dictionary<Guid, bool> BluetoothSound()
        {
            try { return BluetoothEndpoints().GroupBy(e => e.Container).ToDictionary(g => g.Key, g => g.Any(e => e.Active)); }
            catch { return new Dictionary<Guid, bool>(); }
        }

        // True if Windows took the request, which doesn't mean the device has answered.
        public static bool AskBluetooth(Guid container, bool connect)
        {
            var asked = false;
            try
            {
                var e = (IMMDeviceEnumerator)new Enumerator();
                // Music and calls are separate drivers, so ask each one.
                foreach (var driver in BluetoothEndpoints().Where(b => b.Container == container).Select(b => b.Driver).Distinct())
                {
                    try
                    {
                        e.GetDevice(driver, out var device);
                        var iid = typeof(IKsControl).GUID;
                        device.Activate(ref iid, 23, IntPtr.Zero, out var control);
                        var property = new KsProperty { Set = new Guid("7FA06C40-B8F6-4C7E-8556-E8C33A12E54D"), Id = connect ? 0u : 1u, Flags = 1 };
                        asked |= ((IKsControl)control).Property(ref property, (uint)Marshal.SizeOf<KsProperty>(), IntPtr.Zero, 0, out _) == 0;
                    }
                    catch { /* this half of the device doesn't offer it */ }
                }
            }
            catch { }
            return asked;
        }

        // Every Bluetooth speaker or microphone, connected or not, with the driver behind it.
        private static List<(Guid Container, string Driver, bool Active)> BluetoothEndpoints()
        {
            var found = new List<(Guid, string, bool)>();
            var e = (IMMDeviceEnumerator)new Enumerator();
            e.EnumAudioEndpoints(2, 1 | 4 | 8, out var devices);   // both directions; active, missing or unplugged
            devices.GetCount(out var count);
            for (int i = 0; i < count; i++)
            {
                try
                {
                    devices.Item(i, out var device);
                    var iid = typeof(IDeviceTopology).GUID;
                    device.Activate(ref iid, 23, IntPtr.Zero, out var topology);
                    if (((IDeviceTopology)topology).GetConnector(0, out var connector) != 0) continue;
                    if (connector.GetDeviceIdConnectedTo(out var driver) != 0 || driver == null) continue;
                    if (!driver.Contains("bthenum", StringComparison.OrdinalIgnoreCase) && !driver.Contains("bthhfenum", StringComparison.OrdinalIgnoreCase)) continue;
                    device.GetState(out var state);
                    if (ContainerOf(device) is Guid container) found.Add((container, driver, state == 1));
                }
                catch { /* it went away while we were looking */ }
            }
            return found;
        }

        private static Guid? ContainerOf(IMMDevice device)
        {
            device.OpenPropertyStore(0, out var store);
            var key = new PropertyKey { Format = new Guid("8C7ED206-3F8A-4827-B3AB-AE9E1FAEFC6C"), Id = 2 };
            store.GetValue(ref key, out var value);
            try { return value.Type == 72 && value.Value != IntPtr.Zero ? Marshal.PtrToStructure<Guid>(value.Value) : null; }
            finally { PropVariantClear(ref value); }
        }
    }

    internal sealed partial class Overlay
    {
        // The list behind the small button on the Bluetooth control.
        public void OpenBluetooth()
        {
            var body = OpenSheet("Bluetooth", 440);
            var list = new StackPanel();
            body.Children.Add(list);
            list.Children.Add(Paragraph("Looking for devices\u2026"));
            var settings = Ui.Pill(190, 40, Centered(Ui.Label("Bluetooth settings", 14)), () => { Dismiss(); Shell.Open("ms-settings:bluetooth"); });
            settings.HorizontalAlignment = HorizontalAlignment.Right;
            settings.Margin = new Thickness(0, 10, 0, 0);
            body.Children.Add(settings);

            var shown = "";
            var failed = new HashSet<Guid>();
            var updating = false;
            bool Closed() => !body.IsDescendantOf(sheet);

            async void Update()
            {
                if (updating) return;
                updating = true;
                try
                {
                    var radios = (await Radios.All()).Where(r => r.Kind == RadioKind.Bluetooth).ToList();
                    var on = radios.Any(r => r.State == RadioState.On);
                    var devices = on ? await BluetoothDevices.All() : new List<BluetoothItem>();
                    if (Closed()) return;
                    var now = on + string.Join("|", devices) + string.Join(",", BluetoothDevices.Changing.Keys) + "/" + string.Join(",", failed);
                    if (now == shown) return;   // rebuilding under the mouse would lose a click
                    shown = now;
                    list.Children.Clear();
                    if (devices.Count == 0)
                        list.Children.Add(Paragraph(radios.Count == 0 ? "This PC has no Bluetooth." : !on ? "Bluetooth is off." : "No devices are paired yet."));
                    foreach (var d in devices) list.Children.Add(Row(d));
                }
                finally { updating = false; }
            }

            UIElement Row(BluetoothItem d)
            {
                var busyNow = BluetoothDevices.Changing.TryGetValue(d.Container, out var connecting);
                var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                text.Children.Add(Ui.Label(d.Name, 14));
                text.Children.Add(Ui.Label(busyNow ? (connecting ? "Connecting\u2026" : "Disconnecting\u2026")
                    : failed.Contains(d.Container) ? (d.Connected ? "Couldn't disconnect" : "Couldn't connect. Is it switched on?")
                    : d.Connected ? "Connected" : d.CanConnect ? "Not connected" : "Not connected. Connects by itself when switched on.",
                    12, Ui.Dim, FontWeights.Normal));
                var row = new DockPanel { Height = 52, LastChildFill = true };
                if (d.CanConnect && !busyNow)
                {
                    var button = Ui.Pill(110, 34, Centered(Ui.Label(d.Connected ? "Disconnect" : "Connect", 13)), async () =>
                    {
                        failed.Remove(d.Container);
                        var change = BluetoothDevices.Set(d, !d.Connected);
                        Update();
                        if (!await change) failed.Add(d.Container);
                        Update();
                    });
                    if (!d.Connected) button.Background = Ui.Brush("#0A84FF");
                    DockPanel.SetDock(button, Dock.Right);
                    row.Children.Add(button);
                }
                row.Children.Add(text);
                return row;
            }

            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            timer.Tick += (_, _) => { if (Closed()) timer.Stop(); else Update(); };
            timer.Start();
            Update();
        }
    }
}
