using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using Draw = System.Drawing;

namespace ControlCentre
{
    // Runs the graphics card backdrop while the overlay is open. If anything about it fails,
    // a still picture drawn on the CPU takes its place.
    internal sealed partial class Overlay
    {
        [StructLayout(LayoutKind.Sequential)] private struct NativePoint { public int X, Y; }
        [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(NativePoint p, uint flags);
        [DllImport("user32.dll")] private static extern bool SetWindowDisplayAffinity(IntPtr h, uint affinity);
        private const uint ExcludeFromCapture = 0x11;

        private GpuBackdrop gpu;
        private bool live, capturing, showingLive;
        private double drawnAmount;
        private readonly List<GlassShape> shapes = new List<GlassShape>();
        private GlassShape[] drawn = Array.Empty<GlassShape>();

        internal int LiveFrames;
        internal bool SkipUnchanged = true;
        internal GpuBackdrop Gpu => gpu;

        // Hands the picture just taken to the graphics card, so the first frame is already the live one.
        private bool PrepareLive(IntPtr window, Draw.Rectangle bounds)
        {
            if (!config.Live) return false;
            try
            {
                var monitor = MonitorFromPoint(new NativePoint { X = bounds.X + bounds.Width / 2, Y = bounds.Y + bounds.Height / 2 }, 2);
                if (gpu == null || gpu.Monitor != monitor || gpu.Width != bounds.Width || gpu.Height != bounds.Height)
                {
                    gpu?.Dispose();
                    gpu = null;
                    gpu = new GpuBackdrop(monitor, config.Blur);
                }
                gpu.Show(shot);
                drawn = Array.Empty<GlassShape>();
                if (!gpu.Draw(default, 1, 0)) ShowStill(); else ShowLive();
                live = true;
                CompositionTarget.Rendering += LiveFrame;
                return true;
            }
            catch (Exception e) { Fail(window, e); return false; }
        }

        // The window has to be on screen before this, see FinishClosing.
        private void StartLive(IntPtr window)
        {
            if (!live) return;
            // Only capture if Windows agrees to leave this window out of it.
            if (!SetWindowDisplayAffinity(window, ExcludeFromCapture)) { StopLive(); ShowStill(); return; }
            try
            {
                gpu.Start();
                capturing = true;
            }
            catch (Exception e) { Fail(window, e); }
        }

        private void StopLive()
        {
            if (live) CompositionTarget.Rendering -= LiveFrame;
            live = capturing = showingLive = false;
            gpu?.Stop();
        }

        private void ShowLive()
        {
            showingLive = true;
            backdrop.Source = gpu.Image;
            backdrop.Opacity = 1;   // the card does the fading
            plain.Source = null;
            foreach (var (_, surface) in GlassSurfaces()) surface.ClearLens();
        }

        // The picture taken when it opened, drawn on the CPU.
        private void ShowStill()
        {
            showingLive = false;
            Photograph(shot);
            plain.Source = ToImage(shot);
            backdrop.SetBinding(OpacityProperty, new System.Windows.Data.Binding(nameof(Opacity)) { Source = front });
            ApplyGlass();
            ApplyMixerGlass();
        }

        private void Fail(IntPtr window, Exception e)
        {
            StopLive();
            try { gpu?.Dispose(); } catch { /* already lost */ }
            gpu = null;
            SetWindowDisplayAffinity(window, 0);
            ShowStill();
            try
            {
                Directory.CreateDirectory(Config.Folder);
                File.AppendAllText(Path.Combine(Config.Folder, "error.log"), $"{DateTime.Now:s} live background unavailable: {e}\n");
            }
            catch (IOException) { }
        }

        private void LiveFrame(object sender, EventArgs args)
        {
            try
            {
                var fresh = capturing && gpu.Capture();
                var amount = front.Opacity;
                var density = (float)VisualTreeHelper.GetDpi(this).DpiScaleX;
                shapes.Clear();
                foreach (var (element, surface) in GlassSurfaces())
                {
                    if (!element.IsDescendantOf(root) || element.ActualWidth == 0) continue;
                    // Where it is right now, so the glass follows the open animation and dragging.
                    var area = element.TransformToAncestor(root).TransformBounds(new Rect(0, 0, element.Width, element.Height));
                    var scale = area.Width / element.Width;
                    shapes.Add(new GlassShape((float)area.X * density, (float)area.Y * density, (float)area.Width * density, (float)area.Height * density,
                        (float)(surface.CornerSize * scale) * density, (float)(Ui.Bevel * scale) * density));
                }
                if (SkipUnchanged && !fresh && showingLive && amount == drawnAmount && shapes.SequenceEqual(drawn)) return;

                if (!gpu.Draw(CollectionsMarshal.AsSpan(shapes), density, (float)amount))
                {
                    // Leave the still picture up, and draw as soon as it works even if nothing has moved.
                    if (showingLive) ShowStill();
                    return;
                }
                if (showingLive && !shapes.SequenceEqual(drawn)) foreach (var (_, surface) in GlassSurfaces()) surface.ClearLens();
                drawn = shapes.ToArray();
                drawnAmount = amount;
                LiveFrames++;
                if (!showingLive) ShowLive();
            }
            catch (Exception e) { Fail(new System.Windows.Interop.WindowInteropHelper(this).Handle, e); }
        }
    }
}
