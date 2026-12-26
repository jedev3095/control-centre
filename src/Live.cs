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
    // the still picture drawn on the CPU stays in place.
    internal sealed partial class Overlay
    {
        [StructLayout(LayoutKind.Sequential)] private struct NativePoint { public int X, Y; }
        [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(NativePoint p, uint flags);
        [DllImport("user32.dll")] private static extern bool SetWindowDisplayAffinity(IntPtr h, uint affinity);
        private const uint ExcludeFromCapture = 0x11;

        private GpuBackdrop gpu;
        private bool live, showingLive;
        private ImageSource still;   // shown until the card draws, and again if it fails
        private readonly List<GlassShape> shapes = new List<GlassShape>();
        private GlassShape[] drawn = Array.Empty<GlassShape>();

        internal int LiveFrames;
        internal bool SkipUnchanged = true;
        internal GpuBackdrop Gpu => gpu;

        private void StartLive(IntPtr window, Draw.Rectangle bounds)
        {
            StopLive();
            // Only capture if Windows agrees to leave this window out of it.
            if (!SetWindowDisplayAffinity(window, config.Live ? ExcludeFromCapture : 0) || !config.Live) return;
            try
            {
                var monitor = MonitorFromPoint(new NativePoint { X = bounds.X + bounds.Width / 2, Y = bounds.Y + bounds.Height / 2 }, 2);
                if (gpu == null || gpu.Monitor != monitor || gpu.Width != bounds.Width || gpu.Height != bounds.Height)
                {
                    DropGpu();
                    gpu = new GpuBackdrop(monitor, config.Blur);
                }
                gpu.Start();
                drawn = Array.Empty<GlassShape>();
                live = true;
                CompositionTarget.Rendering += LiveFrame;
            }
            catch (Exception e) { Fail(window, e); }
        }

        private void StopLive()
        {
            if (live) CompositionTarget.Rendering -= LiveFrame;
            live = showingLive = false;
            gpu?.Stop();
        }

        private void DropGpu()
        {
            gpu?.Dispose();
            gpu = null;
        }

        private void Fail(IntPtr window, Exception e)
        {
            var wasShowing = showingLive;
            StopLive();
            try { DropGpu(); } catch { gpu = null; }
            SetWindowDisplayAffinity(window, 0);
            if (wasShowing)
            {
                backdrop.Source = still;
                Rebuild();   // gives the tiles their still glass back
            }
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
                var fresh = gpu.Capture();
                if (!gpu.HasImage) return;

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
                if (SkipUnchanged && !fresh && showingLive && shapes.SequenceEqual(drawn)) return;

                if (!gpu.Draw(CollectionsMarshal.AsSpan(shapes), density))
                {
                    // Leave the still picture up, and draw as soon as it works even if nothing has moved.
                    if (showingLive) { showingLive = false; backdrop.Source = still; ApplyGlass(); ApplyMixerGlass(); }
                    return;
                }
                if (showingLive && !shapes.SequenceEqual(drawn)) foreach (var (_, surface) in GlassSurfaces()) surface.ClearLens();
                drawn = shapes.ToArray();
                LiveFrames++;
                if (!showingLive)
                {
                    showingLive = true;
                    backdrop.Source = gpu.Image;
                    foreach (var (_, surface) in GlassSurfaces()) surface.ClearLens();
                }
            }
            catch (Exception e) { Fail(new System.Windows.Interop.WindowInteropHelper(this).Handle, e); }
        }
    }
}
