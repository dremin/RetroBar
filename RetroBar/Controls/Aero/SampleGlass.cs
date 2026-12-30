#nullable enable
using System;
using System.Linq;
using System.Numerics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RetroBar.Controls.Aero
{
    /// <summary>Static glass sample for the settings miniature. Only reads the bundled desktop image.</summary>
    internal static class SampleGlass
    {
        internal const int Radius = 7;
        private static readonly float[] Weights = Gaussian();
        private readonly record struct Sample(int Low, int High, float Fraction);

        private static float[] Gaussian()
        {
            const double sigma = 3;
            var weights = new double[Radius + 1];
            for (int i = 0; i <= Radius; i++)
                weights[i] = Math.Exp(-i * i / (2 * sigma * sigma));
            double sum = 2 * weights.Sum() - weights[0];
            return Array.ConvertAll(weights, value => (float)(value / sum));
        }

        // Map pixel centres, clamping at the monitor before mapping through a cropped wallpaper.
        private static Sample[] Map(int count, double origin, double min, double max,
            double offset, double extent, int pixels, out int first, out int length)
        {
            first = pixels;
            int last = -1;
            var map = new Sample[checked(count + 2 * Radius)];
            for (int i = 0; i < map.Length; i++)
            {
                var centre = Math.Clamp(origin + i - Radius + .5, min + .5, max - .5) - offset;
                double p = Math.Clamp(centre * pixels / extent - .5, 0, pixels - 1);
                first = Math.Min(first, (int)p);
                last = Math.Max(last, (int)Math.Ceiling(p));
                map[i] = new((int)p, (int)Math.Ceiling(p), (float)(p - (int)p));
            }
            length = Math.Max(0, last - first + 1);
            if (first != 0)
                for (int i = 0; i < map.Length; ++i)
                    map[i] = new(map[i].Low - first, map[i].High - first, map[i].Fraction);
            return map;
        }

        private static Vector3 Blur(Vector3[] row, int centre, int stride)
        {
            var sum = row[centre] * Weights[0];
            for (int k = 1; k <= Radius; k++)
                sum += (row[centre - k * stride] + row[centre + k * stride]) * Weights[k];
            return sum;
        }

        internal static BlurredStrip BlurStrip(BitmapSource image, Rect destination, Rect area, Rect monitor)
        {
            if (destination.Width <= 0 || destination.Height <= 0) throw new ArgumentOutOfRangeException(nameof(destination));
            if (monitor.Width < 1 || monitor.Height < 1) throw new ArgumentOutOfRangeException(nameof(monitor));
            int width = checked((int)Math.Round(area.Width)), height = checked((int)Math.Round(area.Height));
            if (width < 1 || height < 1) throw new ArgumentOutOfRangeException(nameof(area));
            var format = image.Format;
            bool premultiplied = format == PixelFormats.Pbgra32;
            if (!premultiplied && format != PixelFormats.Bgra32 && format != PixelFormats.Bgr32 && format != PixelFormats.Bgr24)
                throw new NotSupportedException($"Unsupported sample pixel format {format}");

            var xs = Map(width, area.Left, monitor.Left, monitor.Right,
                destination.Left, destination.Width, image.PixelWidth, out int left, out int cw);
            var ys = Map(height, area.Top, monitor.Top, monitor.Bottom,
                destination.Top, destination.Height, image.PixelHeight, out int top, out int ch);
            var crop = new Int32Rect(left, top, cw, ch);
            int bpp = format.BitsPerPixel / 8, stride = checked(crop.Width * bpp);
            var source = new byte[checked(crop.Height * stride)];
            image.CopyPixels(crop, source, stride, 0);

            Vector3 Pixel(int i)
            {
                var rgb = new Vector3(source[i + 2], source[i + 1], source[i]);
                if (!premultiplied || source[i + 3] == 255) return rgb;
                return source[i + 3] == 0 ? Vector3.Zero : rgb * (255f / source[i + 3]);
            }

            Vector3 Interpolate(Sample x, int row)
            {
                var a = Pixel(row + x.Low * bpp);
                return x.Low == x.High ? a : Vector3.Lerp(a, Pixel(row + x.High * bpp), x.Fraction);
            }

            // Resample one padded scanline at a time. Keep only the requested columns after pass one.
            var scanline = new Vector3[xs.Length];
            var horizontal = new Vector3[checked(width * ys.Length)];
            for (int y = 0; y < ys.Length; y++)
            {
                var sy = ys[y];
                for (int x = 0; x < xs.Length; x++)
                {
                    var a = Interpolate(xs[x], sy.Low * stride);
                    scanline[x] = sy.Low == sy.High ? a : Vector3.Lerp(a, Interpolate(xs[x], sy.High * stride), sy.Fraction);
                }
                for (int x = 0; x < width; x++)
                    horizontal[y * width + x] = Blur(scanline, x + Radius, 1);
            }

            // The first input to each vertical sample is i itself. Once consumed,
            // that cell is never read again, so reuse it for the filtered result.
            for (int i = 0; i < checked(width * height); i++)
                horizontal[i] = Blur(horizontal, i + Radius * width, width);
            return new BlurredStrip(width, height, horizontal);
        }

        // Retain only the blurred band, never the full decoded wallpaper. A color
        // change can now update it without disk access or repeating either blur pass.
        internal sealed class BlurredStrip(int width, int height, Vector3[] pixels)
        {
            internal BitmapSource Colorize(AeroPalette palette)
            {
                var matrix = AeroColor.Matrix(palette);
                static byte Channel(float value) => (byte)Math.Clamp(MathF.Round(value), 0, 255);
                var output = new byte[checked(width * height * 4)];
                for (int i = 0; i < width * height; i++)
                {
                    var rgb = pixels[i];
                    var resultColor = matrix.Red * rgb.X + matrix.Green * rgb.Y + matrix.Blue * rgb.Z + matrix.Offset * 255;
                    output[4 * i] = Channel(resultColor.Z);
                    output[4 * i + 1] = Channel(resultColor.Y);
                    output[4 * i + 2] = Channel(resultColor.X);
                    output[4 * i + 3] = 255;
                }
                var result = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, output, width * 4);
                result.Freeze();
                return result;
            }
        }
    }
}
