using System;
using System.Collections.Generic;
using System.Drawing.Imaging;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Draw = System.Drawing;
using Forms = System.Windows.Forms;

namespace ControlCentre
{
    internal sealed partial class Overlay : Window, IHost
    {
        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr h);

        private readonly Config config;
        private readonly Image backdrop = new Image { Stretch = Stretch.Fill };
        private readonly Grid root = new Grid { Background = Brushes.Black, ClipToBounds = true };
        private readonly StackPanel panel = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        private readonly Canvas board = new Canvas { Width = Ui.Size(Config.Columns) };
        private readonly StackPanel toolbar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 26, 0, 0) };
        private readonly Grid sheet = new Grid { Visibility = Visibility.Collapsed };
        private readonly ScaleTransform zoom = new ScaleTransform(1, 1);
        private readonly ScaleTransform pop = new ScaleTransform(1, 1);
        private readonly DispatcherTimer tick = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        private readonly List<TileView> views = new List<TileView>();
        private Size screenSize = new Size(1920, 1080);
        private bool closing, busy;
        private long lostFocusAt;   // when clicking elsewhere last closed the overlay
        private Snapshot glass;   // lightly blurred copy that the tiles refract

        public bool Editing { get; private set; }
        public System.Drawing.Point MonitorPoint { get; private set; }

        public Overlay(Config config)
        {
            this.config = config;
            Title = "Control Centre";
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            Topmost = true;
            Background = Brushes.Black;
            UseLayoutRounding = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);

            var dim = new Border { Background = Ui.Brush("#14000000") };
            var scaled = new Grid { LayoutTransform = zoom, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            panel.RenderTransform = pop;
            panel.RenderTransformOrigin = new Point(0.5, 0.5);
            panel.Children.Add(board);
            panel.Children.Add(toolbar);
            scaled.Children.Add(panel);
            mixer.RenderTransform = pop;
            mixer.RenderTransformOrigin = new Point(0.5, 0.5);
            scaled.Children.Add(mixer);
            root.Children.Add(backdrop);
            root.Children.Add(dim);
            root.Children.Add(scaled);
            root.Children.Add(sheet);
            Content = root;

            root.MouseLeftButtonUp += (_, e) =>
            {
                if (e.OriginalSource != dim) return;
                if (MixerOpen) CloseMixer(); else if (Editing) SetEditing(false); else Dismiss();
            };
            root.MouseRightButtonUp += (_, e) => { if (e.OriginalSource == dim && !MixerOpen) SetEditing(!Editing); };
            KeyDown += (_, e) =>
            {
                if (e.Key != Key.Escape) return;
                if (sheet.Visibility == Visibility.Visible) CloseSheet();
                else if (MixerOpen) CloseMixer();
                else if (Editing) SetEditing(false);
                else Dismiss();
            };
            Deactivated += (_, _) =>
            {
                if (busy || Editing || closing || !IsVisible) return;
                lostFocusAt = Environment.TickCount64;
                Dismiss();
            };
            // Alt+F4 would destroy the window for good. Quitting the app ignores Cancel.
            Closing += (_, e) => { e.Cancel = true; Dismiss(); };
            tick.Tick += (_, _) => { if (MixerOpen) RefreshMixer(); else foreach (var v in views) v.Refresh(); };
        }

        public void Toggle() { if (IsVisible && !closing) Dismiss(); else Open(); }

        // For the tray icon and taskbar pin on another screen: the click itself takes the focus and
        // so has already closed the overlay by the time it gets here. Don't open it straight back up.
        public void ToggleFromClick(int withinMs)
        {
            var closedByClick = lostFocusAt != 0 && Environment.TickCount64 - lostFocusAt < withinMs;
            lostFocusAt = 0;
            if (!closedByClick) Toggle();
        }

        public void Open()
        {
            closing = false;
            var cursor = Forms.Cursor.Position;
            var bounds = Forms.Screen.FromPoint(cursor).Bounds;
            MonitorPoint = Middle(bounds);

            // Capture before showing, so we don't photograph ourselves.
            StopLive();
            if (!IsVisible) using (var shot = Capture(bounds)) Photograph(shot);
            else backdrop.Source = still;   // the live picture may be about to be thrown away

            var hwnd = new WindowInteropHelper(this).EnsureHandle();
            SetWindowPos(hwnd, (IntPtr)(-1), bounds.X, bounds.Y, bounds.Width, bounds.Height, 0x0010);
            root.BeginAnimation(OpacityProperty, null);
            root.Opacity = 0;
            Show();
            SetWindowPos(hwnd, (IntPtr)(-1), bounds.X, bounds.Y, bounds.Width, bounds.Height, 0);

            var dpi = VisualTreeHelper.GetDpi(this);
            screenSize = new Size(bounds.Width / dpi.DpiScaleX, bounds.Height / dpi.DpiScaleY);
            Editing = false;
            CloseSheet();
            CloseMixer();
            Rebuild();
            Activate();
            SetForegroundWindow(hwnd);
            Focus();
            Animate(true, null);
            tick.Start();
            StartLive(hwnd, bounds);
        }

        public void Dismiss()
        {
            if (!IsVisible || closing) return;
            closing = true;
            tick.Stop();
            Editing = false;
            Animate(false, () =>
            {
                if (!closing) return;
                StopLive();
                // Some PCs capture nothing but black if a window is already left out when it is shown,
                // so start each opening without it. StartLive sets it again.
                SetWindowDisplayAffinity(new WindowInteropHelper(this).Handle, 0);
                Hide();
                closing = false;   // after Hide, which also takes the focus away
                CloseSheet();
                backdrop.Source = null;
                glass = null;
                board.Children.Clear();
                views.Clear();
            });
        }

        private void Animate(bool opening, Action done)
        {
            var time = TimeSpan.FromMilliseconds(opening ? 260 : 150);
            var fade = new DoubleAnimation(opening ? 1 : 0, time);
            if (done != null) fade.Completed += (_, _) => done();
            var scale = new DoubleAnimation(opening ? 0.86 : 1, opening ? 1 : 0.94, time)
            {
                EasingFunction = new BackEase { Amplitude = opening ? 0.45 : 0, EasingMode = EasingMode.EaseOut },
            };
            pop.BeginAnimation(ScaleTransform.ScaleXProperty, scale);
            pop.BeginAnimation(ScaleTransform.ScaleYProperty, scale);
            root.BeginAnimation(OpacityProperty, fade);
        }

        // ---- layout -------------------------------------------------------------
        private int RowsShown()
        {
            var used = config.Tiles.Count == 0 ? 1 : config.Tiles.Max(t => t.Row + t.H);
            return Editing ? Math.Min(config.Tiles.Count == 0 ? 3 : used + 1, Config.MaxRows) : used;
        }

        // Keeps the panel to the middle of the screen whatever the resolution or Windows scaling.
        private void FitToScreen()
        {
            var width = Ui.Size(Config.Columns);
            var height = Ui.Size(Math.Max(5, RowsShown())) + (Editing ? 90 : 0);
            var fit = Math.Min(screenSize.Width * 0.37 / width, screenSize.Height * 0.53 / height) * config.Scale;
            var limit = Math.Min(screenSize.Width * 0.94 / width, screenSize.Height * 0.92 / height);
            zoom.ScaleX = zoom.ScaleY = Math.Min(fit, limit);
        }

        private void Rebuild()
        {
            board.Children.Clear();
            views.Clear();
            board.Height = Ui.Size(RowsShown());

            if (Editing)
                for (int r = 0; r < RowsShown(); r++)
                    for (int c = 0; c < Config.Columns; c++)
                        if (!config.Tiles.Any(t => t.Overlaps(new TileConfig { Col = c, Row = r })))
                        Place(new Border
                        {
                            Width = Ui.Cell, Height = Ui.Cell, CornerRadius = new CornerRadius(Ui.Cell / 2),
                            BorderBrush = Ui.Brush("#26FFFFFF"), BorderThickness = new Thickness(1.5), IsHitTestVisible = false,
                        }, c, r);

            foreach (var t in config.Tiles)
            {
                var view = new TileView(t, this);
                views.Add(view);
                Place(Editing ? EditWrapper(view) : Wrap(view), t.Col, t.Row);
            }
            BuildToolbar();
            FitToScreen();
            ApplyGlass();
            ApplyMixerGlass();
        }

        // Worked out from the layout rather than asked of WPF, so the open animation can't skew it.
        private void ApplyGlass()
        {
            if (glass == null || showingLive) return;
            panel.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var s = zoom.ScaleX;
            var left = (screenSize.Width - board.Width * s) / 2;
            var top = (screenSize.Height - panel.DesiredSize.Height * s) / 2;
            var density = VisualTreeHelper.GetDpi(this).DpiScaleX;
            foreach (var view in views)
            {
                var t = view.Config;
                var area = new Rect(left + t.Col * (Ui.Cell + Ui.Gap) * s, top + t.Row * (Ui.Cell + Ui.Gap) * s,
                    view.Width * s, view.Height * s);
                view.SetLens(glass.Lens(area, screenSize, Ui.Corner(t.W, t.H) * s, Ui.Bevel * s, density));
            }
        }

        private void Place(FrameworkElement e, int col, int row)
        {
            Canvas.SetLeft(e, col * (Ui.Cell + Ui.Gap));
            Canvas.SetTop(e, row * (Ui.Cell + Ui.Gap));
            board.Children.Add(e);
        }

        private FrameworkElement Wrap(TileView view)
        {
            var g = new Grid { Children = { view } };
            g.MouseRightButtonUp += (_, e) => { e.Handled = true; SetEditing(true); };
            return g;
        }

        private void SetEditing(bool value)
        {
            if (Editing == value) return;
            Editing = value;
            if (!value) { config.Save(); CloseSheet(); }
            Rebuild();
        }

        private Draw.Bitmap Capture(Draw.Rectangle b)
        {
            var bmp = new Draw.Bitmap(b.Width, b.Height, Draw.Imaging.PixelFormat.Format32bppArgb);
            try
            {
                using var g = Draw.Graphics.FromImage(bmp);
                g.CopyFromScreen(b.Location, Draw.Point.Empty, b.Size);
            }
            catch
            {
                // The secure desktop refuses capture; fall back to a plain backdrop.
                using var g = Draw.Graphics.FromImage(bmp);
                g.Clear(Draw.Color.FromArgb(40, 40, 52));
            }
            return bmp;
        }

        private void Photograph(Draw.Bitmap shot)
        {
            var radius = Math.Max(1, (int)Math.Round(3 * config.Blur));
            backdrop.Source = still = Snapshot.Make(shot, 4, radius, 1.25, 0.76, 6).ToImage();
            glass = Snapshot.Make(shot, 2, Math.Max(1, (int)Math.Round(3 * config.Blur)), 1.6, 0.74, 30);
        }

        // Draws the panel to a PNG without showing a window, over a made-up wallpaper.
        public void RenderPreview(string path, int width, int height, bool editing, string sheetName)
        {
            var wall = new Draw.Bitmap(width, height);
            using (var g = Draw.Graphics.FromImage(wall))
            {
                using var bg = new Draw.Drawing2D.LinearGradientBrush(new Draw.Rectangle(0, 0, width, height),
                    Draw.Color.FromArgb(30, 60, 160), Draw.Color.FromArgb(200, 70, 120), 35f);
                g.FillRectangle(bg, 0, 0, width, height);
                var rnd = new Random(4);
                for (int i = 0; i < 40; i++)
                {
                    using var br = new Draw.SolidBrush(Draw.Color.FromArgb(rnd.Next(256), rnd.Next(256), rnd.Next(256)));
                    g.FillEllipse(br, rnd.Next(width), rnd.Next(height), rnd.Next(80, 500), rnd.Next(80, 400));
                }
                using var stripe = new Draw.Pen(Draw.Color.FromArgb(235, 240, 245), 14);
                for (int x = -height; x < width; x += 150) g.DrawLine(stripe, x, height, x + height, 0);
            }
            Photograph(wall);
            wall.Dispose();
            screenSize = new Size(width, height);
            MonitorPoint = new Draw.Point(10, 10);
            Editing = editing;
            Rebuild();
            if (sheetName == "gallery") ShowGallery();
            if (sheetName == "mixer") OpenMixer();
            if (sheetName == "bluetooth") OpenBluetooth();
            if (sheetName == "editor") ShowTileOptions(config.Tiles.First(t => t.Type == "custom"));

            Content = null;
            void Settle()
            {
                root.Measure(new Size(width, height));
                root.Arrange(new Rect(0, 0, width, height));
                root.UpdateLayout();
            }
            Settle();
            // Let async tiles (radios, media, brightness) finish before the snapshot.
            var frame = new DispatcherFrame();
            var wait = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            wait.Tick += (_, _) => { wait.Stop(); frame.Continue = false; };
            wait.Start();
            Dispatcher.PushFrame(frame);
            foreach (var v in views) v.Refresh();
            Settle();

            var target = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            target.Render(root);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(target));
            using var file = System.IO.File.Create(path);
            png.Save(file);
        }
    }
}
