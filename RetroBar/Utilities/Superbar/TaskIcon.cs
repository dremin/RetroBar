#nullable enable
using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static ManagedShell.Interop.NativeMethods;

namespace RetroBar.Utilities.Superbar
{
    internal static class TaskIcon
    {
        // Win7 Explorer GetDominantColorFromHICON: count 3×3×3 RGB bins, ignoring
        // transparent and near-neutral samples. Equal votes favour the lowest bin.
        internal static Color? Dominant(ReadOnlySpan<byte> bgra, bool premultiplied)
        {
            Span<(int Votes, int R, int G, int B)> bins = stackalloc (int, int, int, int)[27];
            bins.Clear();
            int total = 0;
            for (int i = 0; i + 3 < bgra.Length; i += 4)
            {
                int a = bgra[i + 3];
                if (a == 0) continue;
                int r = bgra[i + 2], g = bgra[i + 1], b = bgra[i];
                if (premultiplied && a < 255)
                {
                    r = Math.Min(255, (r * 255 + a / 2) / a);
                    g = Math.Min(255, (g * 255 + a / 2) / a);
                    b = Math.Min(255, (b * 255 + a / 2) / a);
                }
                if (Math.Max(r, Math.Max(g, b)) - Math.Min(r, Math.Min(g, b)) <= 48)
                    continue;
                ref var bin = ref bins[(r / 86) * 9 + (g / 86) * 3 + b / 86];
                bin.Votes++;
                bin.R += r;
                bin.G += g;
                bin.B += b;
                total++;
            }
            if (total == 0) return null;
            var best = bins[0];
            foreach (var bin in bins)
                if (bin.Votes > best.Votes) best = bin;
            if ((100 * best.Votes + total / 2) / total < 7) return null;
            byte Mean(int sum) => (byte)((sum + best.Votes / 2) / best.Votes);
            return Color.FromRgb(Mean(best.R), Mean(best.G), Mean(best.B));
        }

        internal static Color? Sample(ImageSource icon, double dpi)
        {
            int size = (int)Math.Round(32 * dpi);
            try
            {
                BitmapSource image;
                if (icon is BitmapSource bitmap && bitmap.PixelWidth == size && bitmap.PixelHeight == size)
                {
                    image = bitmap.Format == PixelFormats.Bgra32 || bitmap.Format == PixelFormats.Pbgra32
                        ? bitmap : new FormatConvertedBitmap(bitmap, PixelFormats.Bgra32, null, 0);
                }
                else
                {
                    // Sample the displayed size even for a vector image or a large shell icon.
                    var visual = new DrawingVisual();
                    using (var dc = visual.RenderOpen())
                        dc.DrawImage(icon, new System.Windows.Rect(0, 0, size, size));
                    var pixels = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
                    pixels.Render(visual);
                    image = pixels;
                }
                var data = new byte[size * size * 4];
                image.CopyPixels(data, size * 4, 0);
                return Dominant(data, image.Format == PixelFormats.Pbgra32);
            }
            catch (Exception ex) when (ex is NotSupportedException or InvalidOperationException or COMException)
            {
                return null;
            }
        }

        internal static BitmapSource? Read(string path) => Read(path, false, out _);

        internal static BitmapSource? Read(string path, bool small, out string? name)
        {
            name = null;
            SHFILEINFO info = new();
            var flags = small ? SHGFI.Icon | SHGFI.SmallIcon | SHGFI.DisplayName : SHGFI.Icon;
            if (!ShellWorker.Local(path) ||
                SHGetFileInfo(path, 0, ref info, (uint)Marshal.SizeOf<SHFILEINFO>(), (uint)flags) == IntPtr.Zero)
                return null;
            name = info.szDisplayName;
            return FromOwnedIcon(info.hIcon);
        }

        internal static BitmapSource? FromOwnedIcon(nint icon)
        {
            if (icon == 0) return null;
            try
            {
                var bitmap = Imaging.CreateBitmapSourceFromHIcon(icon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                bitmap.Freeze();
                return bitmap;
            }
            catch (Exception e) when (e is ArgumentException or COMException) { return null; }
            finally { DestroyIcon(icon); }
        }
    }
}
