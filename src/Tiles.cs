using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Windows.Devices.Radios;
using Windows.Media.Control;

namespace ControlCentre
{
    public sealed record TileDef(string Type, string Name, string Glyph, string Color, (int W, int H)[] Sizes)
    {
        public bool IsButton => Sizes[0] == (1, 1);
    }

    public static class Catalog
    {
        private static readonly (int, int)[] Button = { (1, 1), (2, 1) };

        public static readonly TileDef[] All =
        {
            new("connectivity", "Connectivity", "\uE701", "#0A84FF", new[] { (2, 2) }),
            new("media",        "Now Playing",  "\uE8D6", "#FF2D55", new[] { (2, 2), (4, 2) }),
            new("volume",       "Volume",       "\uE767", "#FFFFFF", new[] { (1, 2), (1, 3) }),
            new("brightness",   "Brightness",   "\uE706", "#FFFFFF", new[] { (1, 2), (1, 3) }),
            new("clock",        "Clock",        "\uE917", "#FF9F0A", new[] { (2, 2), (2, 1) }),
            new("calendar",     "Calendar",     "\uE787", "#FF453A", new[] { (2, 2) }),
            new("system",       "System",       "\uE9D9", "#30D158", new[] { (2, 2), (4, 2) }),
            new("custom",       "My button",    "\uE710", "#0A84FF", Button),
            new("mixer",        "Volume mixer", "\uE9E9", "#0A84FF", Button),
            new("mute",         "Mute",         "\uE74F", "#FF453A", Button),
            new("mic",          "Mic off",      "\uE720", "#FF9F0A", Button),
            new("darkmode",     "Dark mode",    "\uE793", "#5E5CE6", Button),
            new("awake",        "Keep awake",   "\uEC32", "#FF9F0A", Button),
            new("battery",      "Battery and power", "\uE83F", "#30D158", new[] { (2, 2) }),
            new("hdr",          "HDR",          "HDR",    "#5E5CE6", Button),
            new("nightlight",   "Night light",  "\uF08C", "#FF9F0A", Button),
            new("focus",        "Do not disturb","\uE708", "#5E5CE6", Button),
            new("screenshot",   "Snip",         "\uE8C6", "#0A84FF", Button),
            new("camera",       "Camera",       "\uE722", "#8E8E93", Button),
            new("calculator",   "Calculator",   "\uE8EF", "#FF9F0A", Button),
            new("timer",        "Timer",        "\uE916", "#FF9F0A", Button),
            new("settings",     "Settings",     "\uE713", "#8E8E93", Button),
            new("explorer",     "Files",        "\uE8B7", "#0A84FF", Button),
            new("taskmgr",      "Task Manager", "\uE9D9", "#30D158", Button),
            new("project",      "Project",      "\uE7F4", "#0A84FF", Button),
            new("cast",         "Cast",         "\uEC15", "#0A84FF", Button),
            new("lock",         "Lock",         "\uE72E", "#0A84FF", Button),
            new("sleep",        "Sleep",        "\uEC46", "#5E5CE6", Button),
            new("restart",      "Restart",      "\uE777", "#FF9F0A", Button),
            new("shutdown",     "Shut down",    "\uE7E8", "#FF453A", Button),
        };

        public static TileDef Find(string type) => All.FirstOrDefault(d => d.Type == type);
    }

    internal static class Ui
    {
        public const double Cell = 84, Gap = 16, WidgetRadius = 44, Bevel = 20;
        // SF Pro can't be shipped with the app, so it is read from the settings folder
        // (or an installed copy) when present, with the bundled Inter as the fallback.
        private static FontFamily Font(string apple, string bundled)
        {
            var own = System.IO.Path.Combine(ControlCentre.Config.Folder, "fonts");
            if (System.IO.File.Exists(System.IO.Path.Combine(own, apple.Replace(' ', '-') + "-Regular.otf")))
                return new FontFamily(new Uri(own + "\\"), "./#" + apple);
            return new FontFamily(new Uri("pack://application:,,,/ControlCentre;component/"), apple + ", ./fonts/#" + bundled + ", Segoe UI");
        }
        public static readonly FontFamily Text = Font("SF Pro Text", "Inter");
        public static readonly FontFamily Display = Font("SF Pro Display", "Inter Display");

        // Buttons and sliders are circles and capsules; widgets are rounded squares.
        public static double Corner(int w, int h) => w >= 2 && h >= 2 ? WidgetRadius : Math.Min(Size(w), Size(h)) / 2;

        public static double Size(int cells) => cells * Cell + (cells - 1) * Gap;

        public static Color Parse(string hex, string fallback = "#0A84FF")
        {
            try { return (Color)ColorConverter.ConvertFromString(hex ?? fallback); }
            catch { return (Color)ColorConverter.ConvertFromString(fallback); }
        }

        public static SolidColorBrush Brush(string hex) { var b = new SolidColorBrush(Parse(hex)); b.Freeze(); return b; }

        public static readonly Brush Glass = Brush("#2BFFFFFF");
        // Laid over the lens bitmap, so much fainter.
        public static readonly Brush Tint = Brush("#0FFFFFFF");
        public static readonly Brush TintHover = Brush("#2EFFFFFF");
        public static readonly Brush White = Brush("#FFFFFF");
        public static readonly Brush Dim = Brush("#99FFFFFF");

        public static readonly Brush Edge = MakeEdge();
        private static Brush MakeEdge()
        {
            // The bright top-left / bottom-right rim that makes tiles read as glass.
            var g = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
            g.GradientStops.Add(new GradientStop(Parse("#66FFFFFF"), 0));
            g.GradientStops.Add(new GradientStop(Parse("#0DFFFFFF"), 0.45));
            g.GradientStops.Add(new GradientStop(Parse("#38FFFFFF"), 1));
            g.Freeze();
            return g;
        }

        public static Icon Glyph(string glyph, double size, Brush brush = null) => new Icon
        {
            Text = glyph, FontSize = size, Foreground = brush ?? White,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
        };

        public static TextBlock Label(string text, double size = 13, Brush brush = null, FontWeight? weight = null) => new TextBlock
        {
            Text = text, FontFamily = Text, FontSize = size, Foreground = brush ?? White,
            FontWeight = weight ?? FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis,
            IsHitTestVisible = false,
        };

        public static void PressEffect(FrameworkElement e, Func<bool> enabled)
        {
            var s = new ScaleTransform(1, 1);
            e.RenderTransformOrigin = new Point(0.5, 0.5);
            e.RenderTransform = s;
            void To(double v)
            {
                var a = new DoubleAnimation(v, TimeSpan.FromMilliseconds(140)) { EasingFunction = new BackEase { Amplitude = 0.4 } };
                s.BeginAnimation(ScaleTransform.ScaleXProperty, a);
                s.BeginAnimation(ScaleTransform.ScaleYProperty, a);
            }
            e.PreviewMouseLeftButtonDown += (_, _) => { if (enabled()) To(0.92); };
            e.PreviewMouseLeftButtonUp += (_, _) => To(1);
            e.MouseLeave += (_, _) => To(1);
        }

        // A round (or pill) glass button.
        public static Border Pill(double w, double h, UIElement child, Action click)
        {
            var b = new Border
            {
                Width = w, Height = h, CornerRadius = new CornerRadius(Math.Min(w, h) / 2),
                Background = Glass, BorderBrush = Edge, BorderThickness = new Thickness(1), Child = child, Cursor = Cursors.Hand,
            };
            var down = false;
            b.MouseLeftButtonDown += (_, e) => { down = true; e.Handled = true; };
            b.MouseLeftButtonUp += (_, e) => { if (down) { down = false; e.Handled = true; click(); } };
            b.MouseLeave += (_, _) => down = false;
            PressEffect(b, () => true);
            return b;
        }
    }

    // What a tile needs from the window that hosts it.
    internal interface IHost
    {
        bool Editing { get; }
        System.Drawing.Point MonitorPoint { get; }
        void Dismiss();
        void OpenMixer();
        void OpenBluetooth();
        void Confirm(string question, string action, Action confirmed);
    }

    internal sealed class TileView : Grid, IGlass
    {
        public TileConfig Config { get; }
        public Action Refresh { get; private set; } = () => { };
        public Action<double> ShowBrightness { get; private set; }   // only on the brightness slider
        private readonly IHost host;
        private readonly TileDef def;
        private readonly Border surface;
        private readonly Border lens = new Border();

        public void SetLens(ImageSource image) => lens.Background = new ImageBrush(image);
        public void ClearLens() => lens.Background = null;
        public double CornerSize => Ui.Corner(Config.W, Config.H);

        public TileView(TileConfig config, IHost host)
        {
            Config = config;
            this.host = host;
            def = Catalog.Find(config.Type);
            Width = Ui.Size(config.W);
            Height = Ui.Size(config.H);
            surface = new Border
            {
                CornerRadius = new CornerRadius(Ui.Corner(config.W, config.H)),
                Background = Ui.Tint, BorderBrush = Ui.Edge, BorderThickness = new Thickness(1),
            };
            Children.Add(lens);
            Children.Add(surface);
            var content = config.Type switch
            {
                "connectivity" => Connectivity(),
                "media" => NowPlaying(),
                "volume" => Slider(false),
                "brightness" => Slider(true),
                "clock" => Clock(),
                "calendar" => Calendar(),
                "system" => SystemStats(),
                "battery" => BatteryAndPower(),
                _ => Button(),
            };
            Children.Add(content);
        }

        private Color Accent => Ui.Parse(Config.Color, def.Color);

        // ---- simple buttons -----------------------------------------------------
        private UIElement Button()
        {
            var custom = Config.Type == "custom";
            var name = custom ? Config.Label ?? "Button" : def.Name;
            var glyph = custom && !string.IsNullOrEmpty(Config.Glyph) ? Config.Glyph : def.Glyph;
            var icon = Ui.Glyph(glyph, Config.Type == "hdr" ? 20 : 30);   // that one is a word
            var root = new Grid { Background = Brushes.Transparent, Cursor = Cursors.Hand, ToolTip = name };
            var label = Ui.Label(name, 14);
            if (Config.W == 1) root.Children.Add(icon);
            else
            {
                label.VerticalAlignment = VerticalAlignment.Center;
                label.Margin = new Thickness(Ui.Cell, 0, 14, 0);
                label.TextWrapping = TextWrapping.Wrap;
                icon.HorizontalAlignment = HorizontalAlignment.Left;
                icon.Width = Ui.Cell;
                root.Children.Add(icon);
                root.Children.Add(label);
            }

            Func<bool> state = Config.Type switch
            {
                "mute" => () => Audio.Muted(0) == true,
                "mic" => () => Audio.Muted(1) == true,
                "darkmode" => () => SystemToggles.DarkMode,
                "awake" => () => SystemToggles.KeepAwake,
                "nightlight" => () => NightLight.State == true,
                "hdr" => () => Hdr.State(host.MonitorPoint) == true,
                "focus" => () => DoNotDisturb.State == true,
                _ => null,
            };

            Refresh = () =>
            {
                var on = state?.Invoke() == true;
                // iOS style: an active control turns white with a coloured icon.
                surface.Background = on ? Ui.White : root.IsMouseOver && !host.Editing ? Ui.TintHover : Ui.Tint;
                var fg = on || Config.Color != null ? new SolidColorBrush(Accent) : Ui.White;
                icon.Foreground = fg;
                label.Foreground = on ? Ui.Brush("#1C1C1E") : Ui.White;
                if (Config.Type == "mic") icon.Text = on ? "\uF781" : def.Glyph;
            };

            Click(root, () => { Run(); Refresh(); });
            Refresh();
            return root;
        }

        private void Run()
        {
            void Launch(string target, string args = null) { host.Dismiss(); Shell.Open(target, args); }
            switch (Config.Type)
            {
                case "custom": if (!string.IsNullOrWhiteSpace(Config.Target)) Launch(Config.Target, Config.Args); break;
                case "mixer": host.OpenMixer(); break;
                case "mute": Audio.ToggleMute(0); break;
                case "mic": Audio.ToggleMute(1); break;
                case "darkmode": SystemToggles.DarkMode = !SystemToggles.DarkMode; break;
                case "awake": SystemToggles.KeepAwake = !SystemToggles.KeepAwake; break;
                case "hdr": if (!Hdr.Toggle(host.MonitorPoint)) Launch("ms-settings:display"); break;
                case "nightlight": if (!NightLight.Toggle()) Launch("ms-settings:nightlight"); break;
                case "focus": if (!DoNotDisturb.Toggle()) Launch("ms-settings:notifications"); break;
                case "screenshot": Launch("ms-screenclip:"); break;
                case "camera": Launch("microsoft.windows.camera:"); break;
                case "calculator": Launch("calc.exe"); break;
                case "timer": Launch("ms-clock:"); break;
                case "settings": Launch("ms-settings:"); break;
                case "explorer": Launch("explorer.exe"); break;
                case "taskmgr": Launch("taskmgr.exe"); break;
                case "project": Launch("DisplaySwitch.exe"); break;
                case "cast": Launch("ms-settings-connectabledevices:devicediscovery"); break;
                case "lock": host.Dismiss(); SystemToggles.Lock(); break;
                case "sleep": host.Dismiss(); SystemToggles.Sleep(); break;
                case "restart": host.Confirm("Restart your PC?", "Restart", () => Launch("shutdown.exe", "/r /t 0")); break;
                case "shutdown": host.Confirm("Shut down your PC?", "Shut down", () => Launch("shutdown.exe", "/s /t 0")); break;
            }
        }

        private void Click(FrameworkElement e, Action action)
        {
            var down = false;
            e.MouseLeftButtonDown += (_, _) => down = true;
            e.MouseLeftButtonUp += (_, args) => { if (down && !host.Editing) { args.Handled = true; action(); } down = false; };
            e.MouseLeave += (_, _) => down = false;
            e.MouseEnter += (_, _) => { if (surface.Background == Ui.Tint) surface.Background = Ui.TintHover; };
            e.MouseLeave += (_, _) => { if (surface.Background == Ui.TintHover) surface.Background = Ui.Tint; };
            Ui.PressEffect(this, () => !host.Editing);
        }

        // ---- connectivity -------------------------------------------------------
        private UIElement Connectivity()
        {
            var grid = new System.Windows.Controls.Primitives.UniformGrid { Rows = 2, Columns = 2, Margin = new Thickness(10) };
            IReadOnlyList<Radio> radios = Array.Empty<Radio>();
            IEnumerable<Radio> Of(RadioKind k) => radios.Where(r => r.Kind == k);

            Border Make(string glyph, string tip, Action click, Action more = null)
            {
                var b = Ui.Pill(68, 68, Ui.Glyph(glyph, 26), () => { if (!host.Editing) click(); });
                b.ToolTip = tip;
                var cell = new Grid { Children = { b } };
                if (more != null)
                {
                    var badge = Ui.Pill(28, 28, Ui.Glyph("\uE712", 13), () => { if (!host.Editing) more(); });
                    badge.Background = Ui.Brush("#E6636366");
                    badge.ToolTip = tip + " devices";
                    badge.HorizontalAlignment = HorizontalAlignment.Right;
                    badge.VerticalAlignment = VerticalAlignment.Bottom;
                    cell.Children.Add(badge);
                }
                grid.Children.Add(cell);
                return b;
            }
            void Paint(Border b, bool on, string color, bool available)
            {
                b.Background = on ? Ui.Brush(color) : Ui.Glass;
                b.Opacity = available ? 1 : 0.4;
            }

            Border air = null, wifi = null, bt = null;
            async void Update()
            {
                radios = await Radios.All();
                bool Has(RadioKind k) => Of(k).Any();
                bool On(RadioKind k) => Of(k).Any(r => r.State == RadioState.On);
                Paint(air, radios.Count > 0 && radios.All(r => r.State != RadioState.On), "#FF9F0A", radios.Count > 0);
                Paint(wifi, On(RadioKind.WiFi), "#0A84FF", Has(RadioKind.WiFi));
                Paint(bt, On(RadioKind.Bluetooth), "#0A84FF", Has(RadioKind.Bluetooth));
            }
            async void Toggle(RadioKind kind, string fallback)
            {
                var list = Of(kind).ToList();
                if (list.Count == 0) { host.Dismiss(); Shell.Open(fallback); return; }
                await Radios.Set(list, !list.Any(r => r.State == RadioState.On));
                Update();
            }

            air = Make("\uE709", "Airplane mode", async () =>
            {
                if (radios.Count == 0) { host.Dismiss(); Shell.Open("ms-settings:network-airplanemode"); return; }
                await Radios.Set(radios, radios.All(r => r.State != RadioState.On));
                Update();
            });
            wifi = Make("\uE701", "Wi-Fi", () => Toggle(RadioKind.WiFi, "ms-settings:network"));
            bt = Make("\uE702", "Bluetooth", () => Toggle(RadioKind.Bluetooth, "ms-settings:bluetooth"), () => host.OpenBluetooth());
            var net = Make("\uE839", "Network settings", () => { host.Dismiss(); Shell.Open("ms-settings:network-status"); });
            net.Background = Ui.Brush("#30D158");
            Refresh = Update;
            Update();
            return grid;
        }

        // ---- sliders ------------------------------------------------------------
        private UIElement Slider(bool brightness)
        {
            var root = new Grid { Background = Brushes.Transparent, Cursor = Cursors.Hand };
            var fill = new Rectangle { Fill = Ui.White, VerticalAlignment = VerticalAlignment.Bottom, Height = 0 };
            var icon = Ui.Glyph(def.Glyph, 28);
            icon.VerticalAlignment = VerticalAlignment.Bottom;
            icon.Margin = new Thickness(0, 0, 0, 22);
            var clip = new Grid { Clip = new RectangleGeometry(new Rect(0, 0, Width, Height), surface.CornerRadius.TopLeft, surface.CornerRadius.TopLeft) };
            clip.Children.Add(fill);
            root.Children.Add(clip);
            root.Children.Add(icon);

            var level = 0.0;
            var available = true;
            bool known = false, touched = false;
            void Show()
            {
                fill.Height = level * Height;
                // Flip the icon to dark once the white fill passes under it.
                icon.Foreground = level * Height > 46 ? Ui.Brush(brightness ? "#FF9F0A" : "#0A84FF") : Ui.White;
                if (!brightness) icon.Text = level <= 0 || Audio.Muted(0) == true ? "\uE74F" : level < 0.34 ? "\uE993" : level < 0.67 ? "\uE994" : "\uE995";
            }
            void Apply(double y)
            {
                if (!available) return;
                touched = true;
                level = Math.Clamp(1 - y / Height, 0, 1);
                if (brightness) Brightness.Set(host.MonitorPoint.X, host.MonitorPoint.Y, level);
                else Audio.SetVolume(level);
                Show();
            }

            async void Update()
            {
                double? v = brightness ? await Brightness.Get(host.MonitorPoint.X, host.MonitorPoint.Y) : Audio.Volume;
                available = v != null;
                root.Opacity = available ? 1 : 0.4;
                root.ToolTip = available ? null : brightness
                    ? "This display doesn't allow brightness control. Turn on DDC/CI in the monitor's menu."
                    : "No audio output device";
                known = true;
                // A monitor can take a while to answer; don't undo a change made in the meantime.
                if (root.IsMouseCaptured || (brightness && touched && available)) return;
                level = !brightness && Audio.Muted(0) == true ? 0 : v ?? 0;
                Show();
            }

            root.MouseLeftButtonDown += (_, e) => { if (host.Editing) return; root.CaptureMouse(); Apply(e.GetPosition(root).Y); e.Handled = true; };
            root.MouseMove += (_, e) => { if (root.IsMouseCaptured) Apply(e.GetPosition(root).Y); };
            root.MouseLeftButtonUp += (_, e) => { if (root.IsMouseCaptured) { root.ReleaseMouseCapture(); e.Handled = true; } };
            root.MouseWheel += (_, e) => 
            {
                if (host.Editing) return;
                // A step from a level not read yet would start at zero and black out the screen.
                if (known || touched) Apply((1 - (level + Math.Sign(e.Delta) * 0.04)) * Height);
                e.Handled = true;
            };
            // Reading brightness talks to the monitor over its cable, so only do it on open.
            if (!brightness) Refresh = Update;
            else ShowBrightness = v =>
            {
                if (root.IsMouseCaptured) return;
                known = touched = true;
                level = v;
                Show();
            };
            Update();
            return root;
        }

        // ---- now playing --------------------------------------------------------
        private UIElement NowPlaying()
        {
            var root = new Grid { Margin = new Thickness(21, 20, 21, 14) };
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition());
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var art = new Border { HorizontalAlignment = HorizontalAlignment.Left, Width = 46, Height = 46, CornerRadius = new CornerRadius(10), Background = Ui.Glass, Child = Ui.Glyph("\uE8D6", 20, Ui.Dim) };
            root.Children.Add(art);

            var title = Ui.Label("Not Playing", 14);
            var artist = Ui.Label("", 12, Ui.Dim, FontWeights.Normal);
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(title);
            text.Children.Add(artist);
            SetRow(text, 1);
            root.Children.Add(text);

            var controls = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            Border Control(string glyph, double size, byte vk)
            {
                var b = Ui.Pill(48, 36, Ui.Glyph(glyph, size), () =>
                {
                    if (host.Editing) return;
                    Media.Key(vk);
                    var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
                    t.Tick += (_, _) => { t.Stop(); Refresh(); };
                    t.Start();
                });
                b.Background = Brushes.Transparent;
                controls.Children.Add(b);
                return b;
            }
            Control("\uF8AC", 18, 0xB1);
            var play = Control("\uF5B0", 24, 0xB3);
            Control("\uF8AD", 18, 0xB0);
            SetRow(controls, 2);
            root.Children.Add(controls);

            var shown = "";
            async void Update()
            {
                var s = await Media.Current();
                if (s == null)
                {
                    title.Text = "Not Playing"; artist.Text = ""; shown = "";
                    art.Background = Ui.Glass; art.Child = Ui.Glyph("\uE8D6", 20, Ui.Dim);
                    ((Icon)play.Child).Text = "\uF5B0";
                    return;
                }
                try
                {
                    var playing = s.GetPlaybackInfo().PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
                    ((Icon)play.Child).Text = playing ? "\uF8AE" : "\uF5B0";
                    var p = await s.TryGetMediaPropertiesAsync();
                    if (p == null) return;
                    title.Text = string.IsNullOrEmpty(p.Title) ? "Unknown" : p.Title;
                    artist.Text = p.Artist ?? "";
                    var key = p.Title + "|" + p.Artist;
                    if (key == shown) return;
                    if (p.Thumbnail == null)
                    {
                        // Not the last track's cover. It may still arrive, so keep looking.
                        shown = "";
                        if (art.Child == null) { art.Background = Ui.Glass; art.Child = Ui.Glyph("\uE8D6", 20, Ui.Dim); }
                        return;
                    }
                    using var stream = await p.Thumbnail.OpenReadAsync();
                    var image = new BitmapImage();
                    image.BeginInit();
                    image.CacheOption = BitmapCacheOption.OnLoad;
                    image.DecodePixelWidth = 128;
                    image.StreamSource = System.IO.WindowsRuntimeStreamExtensions.AsStreamForRead(stream);
                    image.EndInit();
                    art.Background = new ImageBrush(image) { Stretch = Stretch.UniformToFill };
                    art.Child = null;
                    shown = key;
                }
                catch { /* the player closed mid-read; the next refresh corrects it */ }
            }
            Refresh = Update;
            Update();
            return root;
        }

        // ---- widgets ------------------------------------------------------------
        private UIElement Clock()
        {
            var time = Ui.Label("", Config.H == 1 ? 34 : 50, weight: FontWeights.Medium);
            time.FontFamily = Ui.Display;
            var date = Ui.Label("", 14, Ui.Dim);
            time.HorizontalAlignment = date.HorizontalAlignment = HorizontalAlignment.Center;
            var s = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            s.Children.Add(time);
            if (Config.H > 1) s.Children.Add(date);
            Refresh = () => { time.Text = DateTime.Now.ToString("t"); date.Text = DateTime.Now.ToString("dddd, d MMMM"); };
            Refresh();
            return s;
        }

        private UIElement Calendar()
        {
            var root = new StackPanel { Margin = new Thickness(20, 20, 20, 8) };
            var shown = DateTime.MinValue;
            Refresh = () =>
            {
                var today = DateTime.Today;
                if (shown == today) return;
                shown = today;
                root.Children.Clear();
                root.Children.Add(Ui.Label(today.ToString("MMMM").ToUpper(), 12, Ui.Brush("#FF6961"), FontWeights.Bold));
                var grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = 7, Margin = new Thickness(0, 6, 0, 0) };
                TextBlock Day(string t, Brush b)
                {
                    var l = Ui.Label(t, 11, b);
                    l.TextTrimming = TextTrimming.None;
                    l.HorizontalAlignment = HorizontalAlignment.Center;
                    l.VerticalAlignment = VerticalAlignment.Center;
                    return l;
                }
                foreach (var d in "MTWTFSS") grid.Children.Add(new Grid { Height = 18, Children = { Day(d.ToString(), Ui.Dim) } });
                var first = new DateTime(today.Year, today.Month, 1);
                int lead = ((int)first.DayOfWeek + 6) % 7, days = DateTime.DaysInMonth(today.Year, today.Month);
                double rowHeight = 100.0 / ((lead + days + 6) / 7);
                for (int i = 0; i < lead; i++) grid.Children.Add(new Grid());
                for (int d = 1; d <= days; d++)
                {
                    var cell = new Grid { Height = rowHeight };
                    if (d == today.Day) cell.Children.Add(new Ellipse { Width = 18, Height = 18, Fill = Ui.Brush("#FF453A") });
                    cell.Children.Add(Day(d.ToString(), Ui.White));
                    grid.Children.Add(cell);
                }
                root.Children.Add(grid);
            };
            Refresh();
            return root;
        }

        private UIElement BatteryAndPower()
        {
            var root = new Grid { Margin = new Thickness(20, 20, 20, 16) };
            var icon = Ui.Glyph("", 26);
            icon.HorizontalAlignment = HorizontalAlignment.Left;
            icon.VerticalAlignment = VerticalAlignment.Top;
            var percent = Ui.Label("", 22, weight: FontWeights.Medium);
            percent.FontFamily = Ui.Display;
            percent.HorizontalAlignment = HorizontalAlignment.Right;
            var status = Ui.Label("", 12, Ui.Dim);
            status.VerticalAlignment = VerticalAlignment.Center;
            status.Margin = new Thickness(0, 0, 0, 14);
            status.TextWrapping = TextWrapping.Wrap;
            root.Children.Add(icon);
            root.Children.Add(percent);
            root.Children.Add(status);

            var row = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1, VerticalAlignment = VerticalAlignment.Bottom };
            var buttons = Power.Modes.Select(mode =>
            {
                var b = Ui.Pill(44, 44, Ui.Glyph(mode.Glyph, 19), () =>
                {
                    if (host.Editing) return;
                    if (!Power.HasModes) { host.Dismiss(); Shell.Open("ms-settings:powersleep"); return; }
                    Power.Mode = mode.Id;
                    Refresh();
                });
                row.Children.Add(b);
                return b;
            }).ToArray();
            root.Children.Add(row);

            Refresh = () =>
            {
                var (level, pluggedIn, left) = Power.Battery();
                bool usable = Power.HasModes;
                var current = usable ? Power.Mode : null;
                // Ten steps of the battery icon; the two full ones sit apart from the rest in the font.
                var step = (int)Math.Round((level ?? 0) / 10.0);
                icon.Text = level == null ? "\uE945" : step == 10 ? (pluggedIn ? "\uEA93" : "\uE83F")
                    : pluggedIn ? (step == 9 ? "\uE83E" : ((char)(0xE85A + step)).ToString()) : ((char)(0xE850 + step)).ToString();
                icon.Foreground = level <= 20 && !pluggedIn ? Ui.Brush("#FF453A") : new SolidColorBrush(Accent);
                percent.Text = level == null ? "" : level + "%";
                var mode = Power.Modes.FirstOrDefault(m => m.Id == current).Name ?? (usable ? "Custom" : "Modes need the Balanced power plan");
                var power = level == null ? null : pluggedIn ? "Plugged in" : left is { } t ? $"{(int)t.TotalHours} h {t.Minutes} min left" : "On battery";
                status.Text = usable && power != null ? power + "\n" + mode : mode;
                for (int i = 0; i < buttons.Length; i++)
                {
                    var on = Power.Modes[i].Id == current;
                    buttons[i].Background = on ? Ui.White : Ui.Glass;
                    ((Icon)buttons[i].Child).Foreground = on ? new SolidColorBrush(Accent) : Ui.White;
                    buttons[i].Opacity = usable ? 1 : 0.4;
                    buttons[i].ToolTip = usable ? Power.Modes[i].Name : "Opens the power settings";
                }
            };
            Refresh();
            return root;
        }

        private UIElement SystemStats()
        {
            var root = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(20, 0, 20, 0) };
            var barWidth = Width - 40;
            Action Row(string name, string color, Func<double> read)
            {
                var head = new Grid();
                head.Children.Add(Ui.Label(name, 13));
                var value = Ui.Label("", 13, Ui.Dim);
                value.HorizontalAlignment = HorizontalAlignment.Right;
                head.Children.Add(value);
                var fill = new Border { Height = 7, CornerRadius = new CornerRadius(3.5), Background = Ui.Brush(color), HorizontalAlignment = HorizontalAlignment.Left };
                var track = new Border { Height = 7, CornerRadius = new CornerRadius(3.5), Background = Ui.Glass, Child = fill, Margin = new Thickness(0, 5, 0, 12) };
                root.Children.Add(head);
                root.Children.Add(track);
                return () => { var v = read(); value.Text = v.ToString("P0"); fill.Width = Math.Max(7, v * barWidth); };
            }
            var rows = new[] { Row("CPU", "#30D158", Stats.Cpu), Row("Memory", "#0A84FF", Stats.Ram), Row("Disk", "#FF9F0A", Stats.Disk) };
            Refresh = () => { foreach (var r in rows) r(); };
            Refresh();
            return root;
        }
    }
}
