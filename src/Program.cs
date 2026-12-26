using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using Forms = System.Windows.Forms;

namespace ControlCentre
{
    internal static class Program
    {
        [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(long point, uint flags);

        private const string Id = "Local\\ControlCentre.9f2c";

        [STAThread]
        private static int Main(string[] args)
        {
            if (args.Length >= 2 && args[0] == "--render") return Render(args);
            if (args.Length == 1 && args[0] == "--selftest") return SelfTest();
            if (args.Length == 2 && args[0] == "--livetest") return LiveTest(args[1]);
            if (args.Length == 2 && args[0] == "--gputest") return GpuTest(args[1]);

            // A second launch just asks the running copy to toggle, so a taskbar pin works as a button.
            using var signal = new EventWaitHandle(false, EventResetMode.AutoReset, Id + ".toggle");
            using var mutex = new Mutex(true, Id, out var first);
            if (!first) { signal.Set(); return 0; }

            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            var config = Config.Load();
            if (!System.IO.File.Exists(Config.FilePath)) config.Save();
            var overlay = new Overlay(config);
            app.DispatcherUnhandledException += (_, e) =>
            {
                e.Handled = true;
                System.IO.File.AppendAllText(System.IO.Path.Combine(Config.Folder, "error.log"), $"{DateTime.Now:s} {e.Exception}\n");
            };

            ThreadPool.RegisterWaitForSingleObject(signal, (_, _) => app.Dispatcher.BeginInvoke(new Action(() => overlay.ToggleFromClick(1000))), null, -1, false);

            var messages = new HwndSource(new HwndSourceParameters("ControlCentreHotkey") { WindowStyle = 0 });
            messages.AddHook((IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled) =>
            {
                if (msg == 0x0312) { overlay.Toggle(); handled = true; }
                return IntPtr.Zero;
            });
            var hotkey = new Hotkey(messages.Handle);

            ShortcutWindow dialog = null;
            void ChangeShortcut()
            {
                if (dialog != null) { dialog.Activate(); return; }
                if (overlay.IsVisible) overlay.Dismiss();
                hotkey.Clear();   // so the current keys reach the window instead of opening the control centre
                var saved = false;
                dialog = new ShortcutWindow(config.Hotkey, text =>
                {
                    if (!hotkey.Set(text)) { hotkey.Clear(); return false; }
                    config.Hotkey = text;
                    config.Save();
                    return saved = true;
                });
                dialog.Closed += (_, _) => { dialog = null; if (!saved) hotkey.Set(config.Hotkey); };
                dialog.Show();
                dialog.Activate();
            }

            using var tray = Tray(app, overlay, config, ChangeShortcut);
            if (!hotkey.Set(config.Hotkey))
                tray.ShowBalloonTip(5000, "Control Centre", $"The shortcut {config.Hotkey} is unavailable. Right-click the tray icon to change it.", Forms.ToolTipIcon.Warning);

            if (!args.Contains("--background")) app.Dispatcher.BeginInvoke(new Action(overlay.Open));
            var code = app.Run();
            tray.Visible = false;
            GC.KeepAlive(mutex);
            return code;
        }

        internal static bool TryHotkey(string text, out uint mods, out uint vk)
        {
            mods = 0; vk = 0;
            foreach (var part in (text ?? "").Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            {
                switch (part.ToLowerInvariant())
                {
                    case "alt": mods |= 1; break;
                    case "ctrl": case "control": mods |= 2; break;
                    case "shift": mods |= 4; break;
                    case "win": mods |= 8; break;
                    default:
                        // Enum.TryParse also takes numbers, as raw key codes, so "1" would mean Cancel.
                        var name = part.Length == 1 && char.IsAsciiDigit(part[0]) ? "D" + part : part;
                        if (vk != 0 || !char.IsAsciiLetter(name[0]) || !Enum.TryParse<Key>(name, true, out var key)) return false;
                        vk = (uint)KeyInterop.VirtualKeyFromKey(key);
                        break;
                }
            }
            return vk != 0;
        }

        private static Forms.NotifyIcon Tray(Application app, Overlay overlay, Config config, Action changeShortcut)
        {
            var bitmap = new System.Drawing.Bitmap(32, 32);
            using (var g = System.Drawing.Graphics.FromImage(bitmap))
            {
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                using var blue = new System.Drawing.SolidBrush(System.Drawing.Color.FromArgb(10, 132, 255));
                using var white = new System.Drawing.SolidBrush(System.Drawing.Color.White);
                g.FillEllipse(blue, 1, 1, 14, 14); g.FillEllipse(white, 17, 1, 14, 14);
                g.FillEllipse(white, 1, 17, 14, 14); g.FillEllipse(white, 17, 17, 14, 14);
            }

            var menu = new Forms.ContextMenuStrip();
            menu.Items.Add("Open", null, (_, _) => overlay.Open());
            var startup = new Forms.ToolStripMenuItem("Start with Windows") { Checked = SystemToggles.StartWithWindows, CheckOnClick = true };
            startup.CheckedChanged += (_, _) => SystemToggles.StartWithWindows = startup.Checked;
            menu.Items.Add(startup);
            var live = new Forms.ToolStripMenuItem("Live background") { Checked = config.Live, CheckOnClick = true };
            live.CheckedChanged += (_, _) => { config.Live = live.Checked; config.Save(); };
            menu.Items.Add(live);
            menu.Items.Add("Settings folder", null, (_, _) => Shell.Open(Config.Folder));
            menu.Items.Add("Change shortcut\u2026", null, (_, _) => changeShortcut());
            menu.Items.Add("Quit", null, (_, _) => app.Shutdown());

            var tray = new Forms.NotifyIcon
            {
                Icon = System.Drawing.Icon.FromHandle(bitmap.GetHicon()),
                Text = "Control Centre", ContextMenuStrip = menu, Visible = true,
            };
            tray.MouseUp += (_, e) => { if (e.Button == Forms.MouseButtons.Left) overlay.ToggleFromClick(500); };
            return tray;
        }

        // --render out.png [width height] [edit|gallery|editor]
        private static int Render(string[] args)
        {
            _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext());
            int w = args.Length > 3 && int.TryParse(args[2], out var x) ? x : 1707;
            int h = args.Length > 3 && int.TryParse(args[3], out var y) ? y : 960;
            var mode = args.Length > 4 ? args[4] : "";
            new Overlay(Config.Default()).RenderPreview(args[1], w, h, mode != "", mode);
            return 0;
        }

        // Opens the overlay for a few seconds, redrawing every frame, and logs the frame rate and
        // whether screen capture really leaves the overlay out. Saves no settings.
        private static int LiveTest(string path)
        {
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            var overlay = new Overlay(Config.Load()) { SkipUnchanged = false };
            var screen = Forms.Screen.FromPoint(Forms.Cursor.Position).Bounds;
            double Brightness()
            {
                using var shot = new System.Drawing.Bitmap(screen.Width, screen.Height);
                using (var g = System.Drawing.Graphics.FromImage(shot)) g.CopyFromScreen(screen.Location, System.Drawing.Point.Empty, screen.Size);
                double sum = 0; int n = 0;
                for (int y = 0; y < shot.Height; y += 16)
                    for (int x = 0; x < shot.Width; x += 16) { sum += shot.GetPixel(x, y).GetBrightness(); n++; }
                return sum / n;
            }
            app.Dispatcher.BeginInvoke(new Action(async () =>
            {
                var before = Brightness();
                overlay.Open();
                await System.Threading.Tasks.Task.Delay(1000);
                var start = overlay.LiveFrames;
                var cpu = System.Diagnostics.Process.GetCurrentProcess().TotalProcessorTime;
                await System.Threading.Tasks.Task.Delay(4000);
                var frames = overlay.LiveFrames - start;
                var used = (System.Diagnostics.Process.GetCurrentProcess().TotalProcessorTime - cpu).TotalSeconds / 4;
                var during = Brightness();
                var seen = overlay.Gpu?.CapturedBrightness() ?? -1;
                // Then as it normally runs, redrawing only when something on screen changes.
                overlay.SkipUnchanged = true;
                var process = System.Diagnostics.Process.GetCurrentProcess();
                process.Refresh();
                var idleStart = process.TotalProcessorTime;
                start = overlay.LiveFrames;
                await System.Threading.Tasks.Task.Delay(4000);
                process.Refresh();
                var idle = (process.TotalProcessorTime - idleStart).TotalSeconds / 4;
                var idleFrames = overlay.LiveFrames - start;
                var open = overlay.IsVisible;
                overlay.Dismiss();
                System.IO.File.WriteAllText(path,
                    $"fps {frames / 4.0:F1}\ncpu {used / Environment.ProcessorCount:P1} of {Environment.ProcessorCount} threads\nwith screen as it is: fps {idleFrames / 4.0:F1} cpu {idle / Environment.ProcessorCount:P1}\ncard drawing {overlay.Gpu != null} captured brightness {seen:F3}\nstayed open {open}\nscreen brightness before {before:F3} while open {during:F3}\n");
                app.Shutdown();
            }));
            app.Run();
            return 0;
        }

        // Draws a made-up wallpaper with a few glass shapes through the graphics card shaders.
        private static int GpuTest(string path)
        {
            _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            var monitor = MonitorFromPoint(0, 1);
            using var gpu = new GpuBackdrop(monitor, 1);
            using var wall = new System.Drawing.Bitmap(gpu.Width, gpu.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (var g = System.Drawing.Graphics.FromImage(wall))
            {
                g.Clear(System.Drawing.Color.FromArgb(60, 40, 140));
                var random = new Random(4);
                for (int i = 0; i < 50; i++)
                {
                    using var b = new System.Drawing.SolidBrush(System.Drawing.Color.FromArgb(random.Next(256), random.Next(256), random.Next(256)));
                    g.FillEllipse(b, random.Next(gpu.Width), random.Next(gpu.Height), random.Next(80, 500), random.Next(80, 400));
                }
                using var stripe = new System.Drawing.Pen(System.Drawing.Color.White, 14);
                for (int x = -gpu.Height; x < gpu.Width; x += 150) g.DrawLine(stripe, x, gpu.Height, x + gpu.Height, 0);
            }
            var shapes = new[]
            {
                new GlassShape(700, 450, 260, 260, 62, 28), new GlassShape(980, 450, 260, 260, 62, 28),
                new GlassShape(700, 740, 118, 260, 59, 28), new GlassShape(842, 740, 118, 260, 59, 28),
                new GlassShape(980, 740, 118, 118, 59, 28), new GlassShape(1122, 740, 118, 118, 59, 28),
                new GlassShape(980, 882, 260, 118, 59, 28),
            };
            using var result = gpu.Preview(wall, shapes, 1.5f);
            result.Save(path, System.Drawing.Imaging.ImageFormat.Png);
            return 0;
        }

        // Layout and config rules. Writes selftest.log next to the exe; exit code = failures.
        private static int SelfTest()
        {
            var log = new System.Text.StringBuilder();
            int failed = 0;
            void Check(string name, bool ok) { log.AppendLine($"{(ok ? "PASS" : "FAIL")} {name}"); if (!ok) failed++; }
            bool Valid(Config c) =>
                c.Tiles.All(t => t.Col >= 0 && t.Row >= 0 && t.Col + t.W <= Config.Columns && t.Row + t.H <= Config.MaxRows) &&
                c.Tiles.All(a => c.Tiles.All(b => a == b || !a.Overlaps(b)));

            var cfg = Config.Default();
            Check("default layout valid", Valid(cfg));
            var count = cfg.Tiles.Count;
            var random = new Random(1);
            var ok = true;
            for (int i = 0; i < 5000 && ok; i++)
            {
                var t = cfg.Tiles[random.Next(cfg.Tiles.Count)];
                var sizes = Catalog.Find(t.Type).Sizes;
                var s = sizes[random.Next(sizes.Length)];
                Layout.Move(cfg.Tiles, t, random.Next(-3, 12), random.Next(-3, 12), s.W, s.H);
                ok = Valid(cfg) && cfg.Tiles.Count == count;
            }
            Check("5000 random moves keep tiles on the grid without overlap", ok);

            var full = new Config();
            for (int i = 0; i < Config.Columns * Config.MaxRows; i++)
                full.Tiles.Add(new TileConfig { Type = "mute", Col = i % Config.Columns, Row = i / Config.Columns });
            var first = full.Tiles[0];
            Check("growing a tile on a full board is rejected unchanged",
                !Layout.Move(full.Tiles, first, 0, 0, 2, 1) && first.W == 1 && Valid(full));

            var bad = new Config { Scale = double.NaN, Blur = 99 };
            bad.Tiles.Add(new TileConfig { Type = "nope" });
            bad.Tiles.Add(null);
            bad.Tiles.Add(new TileConfig { Type = "volume", Col = 99, Row = -5, W = 7, H = 7 });
            bad.Tiles.Add(new TileConfig { Type = "volume", Col = 7, Row = 0, W = 1, H = 2 });
            bad.Sanitise();
            Check("bad config is repaired", bad.Scale == 1 && bad.Blur == 2 && bad.Tiles.Count == 2 && Valid(bad));

            Check("hotkey parses", TryHotkey("Ctrl+Alt+C", out var m, out var k) && m == 3 && k == 'C');
            Check("pressed keys round trip", TryHotkey(Hotkey.Describe(Key.D1, ModifierKeys.Control | ModifierKeys.Shift), out m, out k) && m == 6 && k == '1');
            Check("plain keys refused", Hotkey.Describe(Key.A, ModifierKeys.None) == null && Hotkey.Describe(Key.A, ModifierKeys.Shift) == null && Hotkey.Describe(Key.F9, ModifierKeys.None) == "F9");
            Check("bad hotkey rejected", !TryHotkey("Ctrl+Banana", out _, out _) && !TryHotkey("", out _, out _));
            Check("hand-typed digit is the digit key", TryHotkey("Ctrl+Alt+1", out m, out k) && m == 3 && k == '1');
            Check("key numbers rejected", !TryHotkey("Ctrl+44", out _, out _) && !TryHotkey("Ctrl+-1", out _, out _));

            // Alt+F4 must not destroy the one overlay window: it could never be opened again.
            _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            var overlay = new Overlay(Config.Default());
            var handle = new WindowInteropHelper(overlay).EnsureHandle();
            overlay.Close();
            Check("overlay survives being closed", new WindowInteropHelper(overlay).Handle == handle);

            System.IO.File.WriteAllText(System.IO.Path.Combine(AppContext.BaseDirectory, "selftest.log"), log.ToString());
            return failed;
        }
    }
}
