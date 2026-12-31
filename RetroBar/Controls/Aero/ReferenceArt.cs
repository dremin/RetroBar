#nullable enable
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RetroBar.Controls.Aero
{
    /// <summary>Windows 7 Aero artwork from the installed Resources directory.</summary>
    internal static class ReferenceArt
    {
        internal enum OrbStyle { Bottom, Middle, Top }

        // Strip size and height remaining after removal of the top and bottom glow.
        private static readonly (int Pixels, int Height, double Scale)[] OrbSizes =
            [(54, 40, 1), (66, 46, 1.25), (81, 53, 1.5), (106, 68, 2)];
        private static readonly Strip[,] Orbs = new Strip[3, 4];
        private static readonly Strip[,] Chevrons = new Strip[4, 3];
        private static readonly Strip Buttons = new("Taskbar/button", 60, 40, 10);
        private static readonly Strip VerticalButtons = new("Taskbar/buttonvertical", 60, 46, 10);
        private static readonly Strip Stacks = new("Taskbar/stack", 8, 40, 3);
        private static readonly Strip ActiveStacks = new("Taskbar/stackactive", 8, 40, 3);
        private static readonly Strip[] ProgressFrames =
        [
            new("Taskbar/progress", 42, 5), new("Taskbar/marquee", 42, 5),
            new("Taskbar/error", 42, 5), new("Taskbar/paused", 42, 5)
        ];
        private static readonly Strip Desktops = new("Tray/showdesktop", 17, 40, 3);
        private static readonly Strip VerticalDesktops = new("Tray/showdesktopvertical", 64, 15, 3);
        private static readonly Strip Clocks = new("Tray/clock", 55, 29, 3);
        private static readonly Strip TrayIcons = new("Tray/icon", 31, 29, 3);
        private static readonly Strip?[] PickerFrames = new Strip[16];
        private static readonly Strip PickerCloseFrames = new("Preview/close", 13, 13, 8);
        private static readonly Strip ScrollFaces = new("Preview/scrollbutton", 5, 5, 24);
        private static readonly Strip ScrollGlyphs = new("Preview/scrollglyph", 9, 7, 24);
        private static readonly Strip VerticalPicker = new("Preview/framevertical", 13, 13);

        internal static readonly BitmapSource? Reflection = Load("reflection", 802, 604);
        internal static readonly BitmapSource? BasicHorizontalBand = Load("Taskbar/basicband", 79, 1);
        internal static readonly BitmapSource? BasicVerticalBand = Vertical(BasicHorizontalBand);
        internal static readonly BitmapSource? HorizontalBand = Load("Taskbar/band", 79, 1);
        internal static readonly BitmapSource? VerticalBand = Vertical(HorizontalBand);
        internal static readonly Lazy<BitmapSource?> SampleDesktop = new(() => Load("desktop", 666, 416));

        static ReferenceArt()
        {
            // TaskbandExtendedUI parts for the flyout, a window button and its thumbnail border.
            PickerFrames[1] = new("Preview/frame", 13, 169);
            PickerFrames[3] = new("Preview/button", 7, 14, 5);
            PickerFrames[5] = new("Preview/thumbnail", 6, 6);

            for (int i = 0; i < OrbSizes.Length; i++)
            {
                int dpi = (int)(96 * OrbSizes[i].Scale), pixels = OrbSizes[i].Pixels;
                foreach (var style in Enum.GetValues<OrbStyle>())
                    Orbs[(int)style, i] = new($"Start/{style.ToString().ToLowerInvariant()}{dpi}", pixels, pixels, 3);

                int size = dpi / 12;
                PickerFrames[12 + i] = new($"Preview/closeglyph{dpi}", size, size, 8);
                if (i >= Chevrons.GetLength(1)) continue;
                foreach (var edge in Enum.GetValues<Dock>())
                    Chevrons[(int)edge, i] = new($"Tray/chevron{edge.ToString().ToLowerInvariant()}{dpi}", 21 + 4 * i, 20 + 4 * i, 3);
            }
        }

        private static int OrbIndex(double scale) => scale switch { < 1.25 => 0, < 1.5 => 1, < 2 => 2, _ => 3 };
        internal static (int Pixels, int Height, double Scale) OrbSize(double scale) => OrbSizes[OrbIndex(scale)];
        internal static BitmapSource? Orb(int state, double scale = 1, OrbStyle style = OrbStyle.Middle) =>
            Orbs[(int)style, OrbIndex(scale)][state];
        internal static BitmapSource? Chevron(Dock edge, int state, double scale) =>
            Chevrons[(int)edge, scale < 1.25 ? 0 : scale < 1.5 ? 1 : 2][state];
        internal static BitmapSource? PickerCloseBackground(int state) => PickerCloseFrames[state];
        internal static BitmapSource? PickerScrollFace(int state) => ScrollFaces[state];
        internal static BitmapSource? PickerScrollGlyph(int state) => ScrollGlyphs[state];
        internal static BitmapSource? VerticalPickerFrame => VerticalPicker[0];
        internal static BitmapSource? Picker(int part, int frame = 0) =>
            (uint)part < PickerFrames.Length ? PickerFrames[part]?[frame] : null;
        internal static BitmapSource? Button(int state) => Buttons[state];
        internal static BitmapSource? VerticalButton(int state) => VerticalButtons[state];
        internal static BitmapSource? Desktop(int state) => Desktops[state];
        internal static BitmapSource? VerticalDesktop(int state) => VerticalDesktops[state];
        internal static BitmapSource? Clock(int state) => Clocks[state];
        internal static BitmapSource? TrayIcon(int state) => TrayIcons[state];
        internal static BitmapSource? Progress(int part) => part is >= 9 and <= 12 ? ProgressFrames[part - 9][0] : null;
        internal static BitmapSource? Stack(int state, bool active) => (active ? ActiveStacks : Stacks)[state];

        private static BitmapSource? Vertical(BitmapSource? band)
        {
            if (band == null) return null;
            var image = new TransformedBitmap(band, new RotateTransform(90));
            image.Freeze();
            return image;
        }

        private static BitmapSource? Load(string name, int width, int height)
        {
            try
            {
                string path = Path.Combine(AppContext.BaseDirectory, "Resources", "Aero", name + ".png");
                using var stream = File.OpenRead(path);
                var frame = new PngBitmapDecoder(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
                if (frame.PixelWidth != width || frame.PixelHeight != height) return null;

                // The Start animation blends premultiplied pixels directly.
                BitmapSource image = frame.Format == PixelFormats.Pbgra32 ? frame
                    : new FormatConvertedBitmap(frame, PixelFormats.Pbgra32, null, 0);
                image.Freeze();
                return image;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException
                                   or InvalidOperationException or NotSupportedException or ArgumentException or COMException)
            {
                // The control can draw a fallback if its PNG is missing or damaged.
                return null;
            }
        }

        // Decode only the orientations and DPI variants that are actually displayed.
        private sealed class Strip(string name, int width, int height, int count = 1)
        {
            private readonly Lazy<BitmapSource[]?> _frames = new(() =>
            {
                var strip = Load(name, width, height * count);
                if (strip == null) return null;
                if (count == 1) return [strip];

                var frames = new BitmapSource[count];
                for (int i = 0; i < count; i++)
                {
                    frames[i] = new CroppedBitmap(strip, new Int32Rect(0, i * height, width, height));
                    frames[i].Freeze();
                }
                return frames;
            });

            public BitmapSource? this[int state] =>
                _frames.Value is { } frames && (uint)state < frames.Length ? frames[state] : null;
        }
    }
}
