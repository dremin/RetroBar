#nullable enable
using RetroBar.Utilities;
using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RetroBar.Controls.Aero
{
    /// <summary>Win7 TaskbandExtendedUI part 12. Draw the complete button, including its hit area.</summary>
    internal sealed class PickerCloseButton : Button
    {
        private const int Metric = 14;
        private static readonly Dictionary<(int State, int Pixels, int Glyph), BitmapSource> Frames = new();
        private static readonly ControlTemplate EmptyTemplate = new(typeof(Button))
        {
            VisualTree = new FrameworkElementFactory(typeof(ContentPresenter))
        };

        internal PickerCloseButton()
        {
            Template = EmptyTemplate;
            Width = Height = Metric;
            UseLayoutRounding = SnapsToDevicePixels = true;
            ToolTip = LocalizedText.Get("superbar_close_window");
        }

        // Compose at the final device resolution. The single middle scanline in the
        // 13 px background stretches while the 5 px top and 7 px bottom stay intact.
        internal static BitmapSource? Frame(int state, double scale)
        {
            int pixels = Math.Max(1, (int)Math.Round(Metric * scale, MidpointRounding.AwayFromZero));
            int part = scale switch { < 1.25 => 12, < 1.5 => 13, < 2 => 14, _ => 15 };
            var key = (state, pixels, part);
            if (Frames.TryGetValue(key, out var cached)) return cached;
            if (ReferenceArt.PickerCloseBackground(state) is not { } background ||
                ReferenceArt.Picker(part, state) is not { } glyph) return null;

            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                TaskSkin.DrawSliced(dc, background, new Rect(0, 0, pixels, pixels), 2, 2, 5, 7);
                int x = (pixels - glyph.PixelWidth) / 2, y = (pixels - glyph.PixelHeight) / 2;
                dc.DrawImage(glyph, new Rect(x, y, glyph.PixelWidth, glyph.PixelHeight));
            }
            var bitmap = new RenderTargetBitmap(pixels, pixels, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            bitmap.Freeze();
            return Frames[key] = bitmap;
        }

        protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
        {
            base.OnPropertyChanged(e);
            if (e.Property == IsPressedProperty || e.Property == IsMouseOverProperty ||
                e.Property == IsKeyboardFocusedProperty || e.Property == IsEnabledProperty)
                InvalidateVisual();
        }

        protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
        {
            base.OnDpiChanged(oldDpi, newDpi);
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            var bounds = new Rect(RenderSize);
            int state = !IsEnabled ? 3 : IsPressed ? 2 : IsMouseOver || IsKeyboardFocused ? 1 : 0;
            if (Frame(state, VisualTreeHelper.GetDpi(this).DpiScaleX) is { } image)
            {
                dc.DrawImage(image, bounds);
                return;
            }
            var fill = state switch { 1 => Brushes.OrangeRed, 2 => Brushes.DarkRed, 3 => Brushes.Gray, _ => Brushes.Firebrick };
            dc.DrawRoundedRectangle(fill, new Pen(Brushes.WhiteSmoke, 1), bounds, 2, 2);
            var pen = new Pen(Brushes.White, 1.5);
            dc.DrawLine(pen, new Point(4, 4), new Point(10, 10));
            dc.DrawLine(pen, new Point(4, 10), new Point(10, 4));
        }
    }
}
