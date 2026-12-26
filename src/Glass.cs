using System;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Draw = System.Drawing;

namespace ControlCentre
{
    // The screen snapshot as raw BGRA pixels, plus the lens effect drawn from it.
    internal sealed class Snapshot
    {
        public int Width { get; private set; }
        public int Height { get; private set; }
        private byte[] pixels;

        // Shrinks, box blurs three times (close to Gaussian) and grades the colour.
        public static Snapshot Make(Draw.Bitmap source, int shrink, int radius, double saturation, double gain, double lift)
        {
            int w = Math.Max(1, source.Width / shrink), h = Math.Max(1, source.Height / shrink);
            using var small = new Draw.Bitmap(w, h, Draw.Imaging.PixelFormat.Format32bppArgb);
            using (var g = Draw.Graphics.FromImage(small))
            {
                g.InterpolationMode = Draw.Drawing2D.InterpolationMode.HighQualityBilinear;
                using var wrap = new ImageAttributes();
                wrap.SetWrapMode(Draw.Drawing2D.WrapMode.TileFlipXY);
                g.DrawImage(source, new Draw.Rectangle(0, 0, w, h), 0, 0, source.Width, source.Height, Draw.GraphicsUnit.Pixel, wrap);
            }

            var data = small.LockBits(new Draw.Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, Draw.Imaging.PixelFormat.Format32bppArgb);
            var px = new byte[w * h * 4];
            Marshal.Copy(data.Scan0, px, 0, px.Length);
            small.UnlockBits(data);

            var other = new byte[px.Length];
            for (int pass = 0; pass < 3; pass++)
            {
                BoxBlur(px, other, w, h, 4, w * 4, radius);   // horizontal
                BoxBlur(other, px, h, w, w * 4, 4, radius);   // vertical
            }

            for (int i = 0; i < px.Length; i += 4)
            {
                double grey = 0.114 * px[i] + 0.587 * px[i + 1] + 0.299 * px[i + 2];
                for (int c = 0; c < 3; c++)
                    px[i + c] = (byte)Math.Clamp((grey + (px[i + c] - grey) * saturation) * gain + lift, 0, 255);
                px[i + 3] = 255;
            }
            return new Snapshot { Width = w, Height = h, pixels = px };
        }

        public BitmapSource ToImage()
        {
            var image = BitmapSource.Create(Width, Height, 96, 96, PixelFormats.Bgra32, null, pixels, Width * 4);
            image.Freeze();
            return image;
        }

        private static void BoxBlur(byte[] src, byte[] dst, int length, int lines, int step, int lineStep, int radius)
        {
            int count = radius * 2 + 1;
            Parallel.For(0, lines, line =>
            {
                for (int c = 0; c < 4; c++)
                {
                    int start = line * lineStep + c, sum = 0;
                    for (int k = -radius; k <= radius; k++) sum += src[start + Math.Clamp(k, 0, length - 1) * step];
                    for (int i = 0; i < length; i++)
                    {
                        dst[start + i * step] = (byte)(sum / count);
                        sum += src[start + Math.Min(i + radius + 1, length - 1) * step] - src[start + Math.Max(i - radius, 0) * step];
                    }
                }
            });
        }

        // Bilinear read of one channel at a position in this snapshot's pixels.
        private double Sample(double x, double y, int channel)
        {
            x = Math.Clamp(x - 0.5, 0, Width - 1.001);
            y = Math.Clamp(y - 0.5, 0, Height - 1.001);
            int ix = (int)x, iy = (int)y, i = (iy * Width + ix) * 4 + channel;
            int right = Width > 1 ? 4 : 0, down = Height > 1 ? Width * 4 : 0;
            double fx = x - ix, fy = y - iy;
            double top = pixels[i] + (pixels[i + right] - pixels[i]) * fx;
            double bottom = pixels[i + down] + (pixels[i + down + right] - pixels[i + down]) * fx;
            return top + (bottom - top) * fy;
        }

        // A rounded slab of glass lying on the screen. `area` and `screen` are in the same units;
        // `density` is output pixels per unit. The background bends and splits colour near the rim,
        // and the rim catches light from the top left.
        public BitmapSource Lens(Rect area, Size screen, double radius, double bevel, double density)
        {
            int w = Math.Max(1, (int)Math.Round(area.Width * density)), h = Math.Max(1, (int)Math.Round(area.Height * density));
            double r = Math.Min(radius * density, Math.Min(w, h) / 2.0);
            double b = Math.Max(1, Math.Min(bevel * density, Math.Min(w, h) / 2.0));
            double toX = Width / screen.Width, toY = Height / screen.Height;
            var result = new byte[w * h * 4];

            Parallel.For(0, h, y =>
            {
                for (int x = 0; x < w; x++)
                {
                    // Signed distance to the rounded rectangle and the outward normal.
                    double cx = x + 0.5 - w / 2.0, cy = y + 0.5 - h / 2.0;
                    double qx = Math.Abs(cx) - (w / 2.0 - r), qy = Math.Abs(cy) - (h / 2.0 - r);
                    double d, nx, ny;
                    if (qx > 0 && qy > 0)
                    {
                        double len = Math.Sqrt(qx * qx + qy * qy);
                        d = len - r; nx = qx / len; ny = qy / len;
                    }
                    else if (qx > qy) { d = qx - r; nx = 1; ny = 0; }
                    else { d = qy - r; nx = 0; ny = 1; }
                    nx *= Math.Sign(cx); ny *= Math.Sign(cy);

                    double alpha = Math.Clamp(0.5 - d, 0, 1);
                    if (alpha <= 0) continue;
                    double depth = Math.Max(0, -d);
                    double edge = Math.Max(0, 1 - depth / b);
                    double bend = edge * edge * edge * b * 1.5;

                    double facing = Math.Abs(nx * -0.6 + ny * -0.8);
                    double rim = Math.Exp(-depth / (1.1 * density)) * (0.12 + 0.62 * facing * facing * facing);
                    double glow = edge * edge * (0.03 + 0.11 * facing);
                    double light = Math.Min(1, rim + glow);

                    int o = (y * w + x) * 4;
                    for (int c = 0; c < 3; c++)
                    {
                        double k = bend * (1 + (c - 1) * 0.12);   // blue, green, red bend by different amounts
                        double sx = area.X + (x + 0.5 + nx * k) / density, sy = area.Y + (y + 0.5 + ny * k) / density;
                        double v = Sample(sx * toX, sy * toY, c);
                        v += (255 - v) * light;
                        result[o + c] = (byte)(v * alpha);
                    }
                    result[o + 3] = (byte)(255 * alpha);
                }
            });

            var image = BitmapSource.Create(w, h, 96, 96, PixelFormats.Pbgra32, null, result, w * 4);
            image.Freeze();
            return image;
        }
    }
}
