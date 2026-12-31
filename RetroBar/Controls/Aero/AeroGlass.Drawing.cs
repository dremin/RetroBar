#nullable enable
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RetroBar.Controls.Aero
{
    internal sealed partial class AeroGlass
    {
        private static readonly Color BasicColor = Color.FromRgb(129, 148, 170);

        // Match the miniature's uniform Viewbox and wallpaper alignment. Keep the blur
        // between slider changes so only the tint and reflection have to be repainted.
        internal static Func<Brush> SampleRenderer(BitmapSource? wallpaper, Size desktop, Size band, Dock edge, double dpi,
            Rect taskBand)
        {
            double fit = Math.Min(desktop.Width / band.Width, desktop.Height / band.Height);
            int width = Math.Max(1, (int)Math.Round(band.Width * fit * dpi));
            int height = Math.Max(1, (int)Math.Round(band.Height * fit * dpi));
            taskBand.Scale(width / band.Width, height / band.Height);
            var area = new Rect(0, 0, width, height);
            double w = Math.Round(desktop.Width * dpi), h = Math.Round(desktop.Height * dpi);
            var display = new Rect(edge switch { Dock.Left => 0, Dock.Right => width - w, _ => (width - w) / 2 },
                edge switch { Dock.Top => 0, Dock.Bottom => height - h, _ => (height - h) / 2 }, w, h);
            if (wallpaper == null) return () => Paint(area, display, edge, AeroPalette.Current, false, taskBand: taskBand);

            double scale = Math.Max(w / wallpaper.PixelWidth, h / wallpaper.PixelHeight);
            var dest = new Rect(display.Left + (w - wallpaper.PixelWidth * scale) / 2,
                display.Top + (h - wallpaper.PixelHeight * scale) / 2, wallpaper.PixelWidth * scale, wallpaper.PixelHeight * scale);
            if (edge == Dock.Top) dest.Y = display.Top;
            if (edge == Dock.Bottom) dest.Y = display.Bottom - dest.Height;
            SampleGlass.BlurredStrip? blurred = null;
            return () =>
            {
                if (SystemParameters.HighContrast) return SystemColors.WindowBrush;
                var palette = AeroPalette.Current;
                bool transparent = palette.UseTransparency;
                if (transparent) blurred ??= SampleGlass.BlurStrip(wallpaper, dest, area, display);
                return Paint(area, display, edge, palette, false,
                    sample: transparent ? blurred!.Colorize(palette) : null, taskBand: taskBand);
            };
        }

        // Both rectangles are in device pixels relative to the surface. The artwork stays
        // aligned to the display during a drag and the two thin edges remain pixel-aligned.
        internal static Brush Paint(Rect area, Rect display, Dock? edge, AeroPalette palette, bool live,
            BitmapSource? sample = null, bool mirror = false, Rect? taskBand = null, int radius = 5)
        {
            bool basic = !live && sample == null && palette.Transparent;
            var drawing = new DrawingGroup { ClipGeometry = new RectangleGeometry(area) };
            // RTL panels mirror their brushes. Undo that transform for screen-aligned artwork.
            if (mirror) drawing.Transform = new ScaleTransform(-1, 1, area.Width / 2, 0);
            using (var dc = drawing.Open())
            {
                if (!edge.HasValue) dc.PushClip(new RectangleGeometry(area, radius, radius));
                if (basic)
                    dc.DrawRectangle(new SolidColorBrush(BasicColor), null, area);
                else if (!palette.Transparent)
                    dc.DrawRectangle(new SolidColorBrush(AeroColor.Opaque(palette)), null, area);
                else
                {
                    if (sample != null) dc.DrawImage(sample, area);
                    // Keep the WPF foreground hit-testable over the DComp window.
                    else dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)), null, area);
                    DrawReflection(dc, display);
                }
                if (edge.HasValue) DrawFrame(dc, area, edge.Value, taskBand, basic);
                else dc.Pop();
            }
            var brush = new DrawingBrush(drawing) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = area };
            brush.Freeze();
            return brush;
        }

        private static void DrawReflection(DrawingContext dc, Rect display)
        {
            if (ReferenceArt.Reflection is not { } reflection) return;
            dc.PushOpacity(AeroColor.ReflectionOpacity);
            dc.DrawImage(reflection, display);
            dc.Pop();
        }

        // TaskBar2 and TaskBar2Composited are 1x3 strips. Their first two
        // colors face the desktop. The last fills the body outside TaskBand2.
        private static void DrawFrame(DrawingContext dc, Rect area, Dock edge, Rect? taskBand, bool basic)
        {
            bool horizontal = edge is Dock.Top or Dock.Bottom;
            double thickness = horizontal ? area.Height : area.Width;
            void Line(Color color, int offset)
            {
                double start = edge is Dock.Top or Dock.Left ? thickness - offset - 1 : offset;
                var box = horizontal ? new Rect(0, start, area.Width, 1) : new Rect(start, 0, 1, area.Height);
                dc.DrawRectangle(new SolidColorBrush(color), null, box);
            }
            if (thickness > 2)
            {
                double length = horizontal ? area.Width : area.Height;
                double cross = edge is Dock.Top or Dock.Left ? 0 : 2;
                Rect Segment(double from, double to) => horizontal
                    ? new Rect(from, cross, to - from, thickness - 2)
                    : new Rect(cross, from, thickness - 2, to - from);
                double start = 0, end = 0;
                if (taskBand is { IsEmpty: false } bounds)
                {
                    start = Math.Clamp(Math.Round(horizontal ? bounds.Left : bounds.Top), 0, length);
                    end = Math.Clamp(Math.Round(horizontal ? bounds.Right : bounds.Bottom), start, length);
                }
                // TaskBand2 replaces TaskBar2 inside the task list. Stacking the two
                // would darken the list twice and lose the contrast with TrayNotify.
                if (start > 0) DrawBody(dc, Segment(0, start), basic);
                if (end < length) DrawBody(dc, Segment(end, length), basic);
                if (end > start) DrawTaskBand(dc, Segment(start, end), horizontal, basic);
            }
            Line(basic ? Color.FromRgb(67, 77, 88) : Color.FromArgb(153, 0, 0, 0), 0);
            if (thickness > 1) Line(basic ? Color.FromRgb(202, 217, 234) : Color.FromArgb(102, 255, 255, 255), 1);
        }

        private static void DrawBody(DrawingContext dc, Rect rect, bool basic)
        {
            // The opaque Basic background already fills the entire area.
            if (!basic) dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(58, 0, 0, 0)), null, rect);
        }

        private static void DrawTaskBand(DrawingContext dc, Rect rect, bool horizontal, bool basic)
        {
            // TaskBand2 (1010/1012) and TaskBand2Composited (1028/1030) have 39px caps.
            var fade = basic
                ? horizontal ? ReferenceArt.BasicHorizontalBand : ReferenceArt.BasicVerticalBand
                : horizontal ? ReferenceArt.HorizontalBand : ReferenceArt.VerticalBand;
            if (fade != null)
            {
                int cap = horizontal ? 39 : 0;
                TaskSkin.DrawSliced(dc, fade, rect, cap, cap, horizontal ? 0 : 39);
            }
            else DrawBody(dc, rect, basic);
        }
    }
}
