using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace ControlCentre
{
    // Anything that sits on a slab of liquid glass.
    internal interface IGlass
    {
        double CornerSize { get; }
        void SetLens(ImageSource image);
        void ClearLens();
    }

    // One tall capsule slider.
    internal sealed class MixerSlider : Grid, IGlass
    {
        private readonly Border lens = new Border();
        private readonly Rectangle fill = new Rectangle { Fill = Ui.White, VerticalAlignment = VerticalAlignment.Bottom, Height = 0 };
        private readonly Func<(double Level, bool Muted)> read;
        private readonly double travel = Ui.Size(3);

        public double CornerSize => Ui.Cell / 2;
        public void SetLens(ImageSource image) => lens.Background = new ImageBrush(image);
        public void ClearLens() => lens.Background = null;

        public MixerSlider(UIElement icon, Func<(double, bool)> read, Action<double> write)
        {
            this.read = read;
            Width = Ui.Cell;
            Height = travel;
            Cursor = Cursors.Hand;
            Background = Brushes.Transparent;

            var radius = new CornerRadius(CornerSize);
            Children.Add(lens);
            Children.Add(new Border { CornerRadius = radius, Background = Ui.Tint, BorderBrush = Ui.Edge, BorderThickness = new Thickness(1) });
            var clip = new Grid { Clip = new RectangleGeometry(new Rect(0, 0, Width, Height), CornerSize, CornerSize) };
            clip.Children.Add(fill);
            Children.Add(clip);
            Children.Add(new Border { Child = icon, VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 22), IsHitTestVisible = false });

            void Apply(double y)
            {
                var level = Math.Clamp(1 - y / travel, 0, 1);
                write(level);
                fill.Height = level * travel;
            }
            MouseLeftButtonDown += (_, e) => { CaptureMouse(); Apply(e.GetPosition(this).Y); e.Handled = true; };
            MouseMove += (_, e) => { if (IsMouseCaptured) Apply(e.GetPosition(this).Y); };
            MouseLeftButtonUp += (_, e) => { if (IsMouseCaptured) { ReleaseMouseCapture(); e.Handled = true; } };
            MouseWheel += (_, e) => { Apply(travel - fill.Height - Math.Sign(e.Delta) * 0.04 * travel); e.Handled = true; };
            Refresh();
        }

        public void Refresh()
        {
            if (IsMouseCaptured) return;
            try
            {
                var (level, muted) = read();
                fill.Height = muted ? 0 : level * travel;
            }
            catch { /* the app has just closed; the next rebuild drops it */ }
        }
    }

    internal sealed partial class Overlay
    {
        private const int StripsPerRow = 9;
        private readonly StackPanel mixer = new StackPanel
        {
            Visibility = Visibility.Collapsed, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        };
        private readonly List<MixerSlider> sliders = new List<MixerSlider>();
        private readonly List<Action> mixerRefresh = new List<Action>();
        private readonly Dictionary<string, ImageSource> appIcons = new Dictionary<string, ImageSource>();
        private string mixerShown = "";
        private bool choosing;   // picking a device for one app

        private bool MixerOpen => mixer.Visibility == Visibility.Visible;

        public void OpenMixer()
        {
            panel.Visibility = Visibility.Collapsed;
            mixer.Visibility = Visibility.Visible;
            BuildMixer(Audio.Outputs(), Audio.Apps());
        }

        private void CloseMixer()
        {
            if (!MixerOpen) return;
            mixer.Visibility = Visibility.Collapsed;
            choosing = false;
            mixer.Children.Clear();
            sliders.Clear();
            mixerRefresh.Clear();
            panel.Visibility = Visibility.Visible;
        }

        // Includes the sessions, so an app that restarts or opens another one gets a slider that moves it.
        private static string Signature(List<AudioOutput> outputs, List<AudioApp> apps) =>
            string.Join("|", outputs.Select(o => o.Id + o.IsDefault).Concat(apps.Select(a => a.Key + ">" + a.Output + ">" + string.Join(",", a.SessionIds))));

        // Once a second: follow changes made elsewhere, and add or drop apps and devices as they come and go.
        private void RefreshMixer()
        {
            if (choosing) return;
            var outputs = Audio.Outputs();
            var apps = Audio.Apps();
            if (Signature(outputs, apps) != mixerShown && Mouse.Captured == null) BuildMixer(outputs, apps);
            else foreach (var refresh in mixerRefresh) refresh();
        }

        private void BuildMixer(List<AudioOutput> outputs, List<AudioApp> apps)
        {
            mixerShown = Signature(outputs, apps);
            choosing = false;
            mixer.Children.Clear();
            sliders.Clear();
            mixerRefresh.Clear();

            var title = Ui.Label("Volume", 26, weight: FontWeights.Bold);
            title.HorizontalAlignment = HorizontalAlignment.Center;
            title.Margin = new Thickness(0, 0, 0, 20);
            mixer.Children.Add(title);

            var devices = new WrapPanel
            {
                MaxWidth = StripsPerRow * (Ui.Cell + Ui.Gap), HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 0, 0, 14),
            };
            foreach (var output in outputs) devices.Children.Add(OutputChip(output));
            mixer.Children.Add(devices);

            var strips = new WrapPanel
            {
                MaxWidth = StripsPerRow * (Ui.Cell + Ui.Gap), HorizontalAlignment = HorizontalAlignment.Center,
            };
            mixer.Children.Add(strips);

            var speaker = Ui.Glyph("\uE767", 30, Ui.Brush("#0A84FF"));
            AddStrip(strips, "Master", speaker, () => (Audio.Volume ?? 0, Audio.Muted(0) == true), Audio.SetVolume,
                () => Audio.ToggleMute(0));
            foreach (var app in apps)
            {
                var column = AddStrip(strips, app.Name, AppIcon(app), () => (app.Level, app.Muted), app.SetLevel, app.ToggleMute);
                if (!app.SystemSounds && Audio.CanRoute) column.Children.Add(RouteButton(app, outputs));
            }

            var done = Ui.Pill(130, 42, Centered(Ui.Label("Done", 14)), CloseMixer);
            done.HorizontalAlignment = HorizontalAlignment.Center;
            done.Margin = new Thickness(0, 14, 0, 0);
            mixer.Children.Add(done);

            // Positions are needed straight away for the still glass.
            ApplyMixerGlass();
        }

        // Under an app: where it plays. Opens the list of devices.
        private UIElement RouteButton(AudioApp app, List<AudioOutput> outputs)
        {
            var pinned = outputs.FirstOrDefault(o => o.Id == app.Output);
            var label = Ui.Label(pinned == null ? "Default" : ShortName(pinned, outputs), 11);
            label.Margin = new Thickness(8, 0, 8, 0);
            var button = Ui.Pill(Ui.Cell, 26, Centered(label), () => ChooseOutput(app, outputs));
            button.Margin = new Thickness(0, 6, 0, 0);
            button.ToolTip = pinned == null ? "Plays through the default device" : "Plays through " + pinned.Name;
            return button;
        }

        // "Headphones", unless two devices are called that; then what is in the brackets.
        private static string ShortName(AudioOutput output, List<AudioOutput> all)
        {
            var parts = output.Name.Split(" (", 2);
            return parts.Length < 2 || all.Count(o => o.Name.StartsWith(parts[0] + " (")) < 2 ? parts[0] : parts[1].TrimEnd(')');
        }

        private void ChooseOutput(AudioApp app, List<AudioOutput> outputs)
        {
            choosing = true;
            mixer.Children.Clear();
            sliders.Clear();
            mixerRefresh.Clear();

            var title = Ui.Label(app.Name + " plays through", 22, weight: FontWeights.Bold);
            title.HorizontalAlignment = HorizontalAlignment.Center;
            title.Margin = new Thickness(0, 0, 0, 18);
            mixer.Children.Add(title);

            void Choice(string name, string id)
            {
                var chosen = app.Output == id;
                var label = Ui.Label(name, 14, chosen ? Brushes.Black : Ui.White);
                label.Margin = new Thickness(18, 0, 18, 0);
                var chip = Ui.Pill(420, 44, Centered(label), () =>
                {
                    Audio.Route(app, id);
                    BuildMixer(Audio.Outputs(), Audio.Apps());
                });
                chip.Margin = new Thickness(0, 4, 0, 4);
                chip.ToolTip = name;
                if (chosen) chip.Background = Ui.White;
                mixer.Children.Add(chip);
            }
            Choice("Default device", null);
            foreach (var output in outputs) Choice(output.Name, output.Id);

            var back = Ui.Pill(130, 42, Centered(Ui.Label("Back", 14)), () => BuildMixer(Audio.Outputs(), Audio.Apps()));
            back.HorizontalAlignment = HorizontalAlignment.Center;
            back.Margin = new Thickness(0, 14, 0, 0);
            mixer.Children.Add(back);
        }

        // One output device; the white one is in use.
        private UIElement OutputChip(AudioOutput output)
        {
            var label = Ui.Label(output.Name, 13, output.IsDefault ? Brushes.Black : Ui.White);
            label.MaxWidth = 240;
            label.Margin = new Thickness(16, 0, 16, 0);
            var chip = Ui.Pill(40, 38, Centered(label), () =>
            {
                if (output.IsDefault) return;
                Audio.SetOutput(output.Id);
                BuildMixer(Audio.Outputs(), Audio.Apps());
            });
            chip.Width = double.NaN;
            chip.Margin = new Thickness(4);
            chip.ToolTip = output.Name;
            if (output.IsDefault) chip.Background = Ui.White;
            return chip;
        }

        private StackPanel AddStrip(Panel strips, string name, UIElement icon, Func<(double, bool)> read, Action<double> write, Action toggleMute)
        {
            var slider = new MixerSlider(icon, read, write);
            sliders.Add(slider);

            var label = Ui.Label(name, 12);
            label.TextAlignment = TextAlignment.Center;
            label.Margin = new Thickness(0, 8, 0, 8);
            label.ToolTip = name;

            var glyph = Ui.Glyph("\uE767", 15);
            Action clicked = null;
            var mute = Ui.Pill(40, 40, glyph, () => clicked());
            mute.HorizontalAlignment = HorizontalAlignment.Center;
            void Refresh()
            {
                slider.Refresh();
                try
                {
                    var muted = read().Item2;
                    glyph.Text = muted ? "\uE74F" : "\uE767";
                    glyph.Foreground = muted ? Ui.Brush("#FF453A") : Ui.White;
                    mute.Background = muted ? Ui.White : Ui.Glass;
                }
                catch { }
            }
            // Has to go through the pill's own click: it marks the mouse event handled.
            clicked = () => { toggleMute(); Refresh(); };
            slider.LostMouseCapture += (_, _) => Refresh();
            mixerRefresh.Add(Refresh);
            Refresh();

            var column = new StackPanel { Width = Ui.Cell, Margin = new Thickness(Ui.Gap / 2, 0, Ui.Gap / 2, 18) };
            column.Children.Add(slider);
            column.Children.Add(label);
            column.Children.Add(mute);
            strips.Children.Add(column);
            return column;
        }

        private UIElement AppIcon(AudioApp app)
        {
            if (app.Path != null)
            {
                if (!appIcons.TryGetValue(app.Path, out var image))
                {
                    try
                    {
                        using var icon = System.Drawing.Icon.ExtractAssociatedIcon(app.Path);
                        image = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(icon.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                        image.Freeze();
                    }
                    catch { image = null; }
                    appIcons[app.Path] = image;
                }
                if (image != null) return new Image { Source = image, Width = 36, Height = 36 };
            }
            return Ui.Glyph(app.SystemSounds ? "\uEA8F" : "\uE71D", 28, Ui.Brush("#8E8E93"));
        }

        private void ApplyMixerGlass()
        {
            if (!MixerOpen || glass == null || showingLive) return;
            root.UpdateLayout();
            var density = VisualTreeHelper.GetDpi(this).DpiScaleX;
            foreach (var slider in sliders)
            {
                if (!slider.IsDescendantOf(root) || slider.ActualWidth == 0) continue;
                var area = slider.TransformToAncestor(root).TransformBounds(new Rect(0, 0, slider.Width, slider.Height));
                var scale = area.Width / slider.Width;
                slider.SetLens(glass.Lens(area, screenSize, slider.CornerSize * scale, Ui.Bevel * scale, density));
            }
        }

        // What the live background should draw glass under right now.
        private IEnumerable<(FrameworkElement Element, IGlass Glass)> GlassSurfaces() =>
            MixerOpen ? sliders.Select(s => ((FrameworkElement)s, (IGlass)s)) : views.Select(v => ((FrameworkElement)v, (IGlass)v));
    }
}
