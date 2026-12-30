#nullable enable
using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RetroBar.Controls.Aero
{
    /// <summary>TaskBand2 strips. Preserve the theme's margins when the face is shortened for stacks.</summary>
    internal static class TaskSkin
    {
        private static readonly Dictionary<(BitmapSource, int, int, int, int), BitmapSource?[]> Slices = new();

        // Explorer 6.1.7600.16385, DrawRadialGradient (RVA 0x35e80). The tint
        // reaches the icon colour at step 30. The alpha curve changes slope at 50.
        internal static Color LightSample(Color color, bool alwaysCombine, int step)
        {
            if (step >= 100) return Color.FromArgb(0, color.R, color.G, color.B);
            float cosine = MathF.Cos(step * MathF.PI / 100);
            int alpha = step > 50 ? (int)((1 + cosine) * 64) : 64 - (int)(cosine * -191);
            byte Channel(byte c)
            {
                if (step >= 30) return c;
                int lift = alwaysCombine ? (255 - c) * 3 / 4 : (255 - c) / 2;
                return (byte)(c + (30 - step) * lift / 30);
            }
            return Color.FromArgb((byte)alpha, Channel(color.R), Channel(color.G), Channel(color.B));
        }

        internal sealed class HotLight
        {
            private readonly RadialGradientBrush _body, _rim;
            private readonly RectangleGeometry _area;
            private readonly GeometryGroup _edge = new() { FillRule = FillRule.EvenOdd };
            private readonly double _scale;
            internal bool AlwaysCombine { get; }

            internal HotLight(Color color, bool alwaysCombine, double width, double height, double scale)
            {
                AlwaysCombine = alwaysCombine;
                _scale = scale;
                // _DrawRegularButtonHotTracking (0x42418) insets a standalone face
                // by one physical pixel. Only the next two pixels receive both passes.
                double pixel = 1 / scale;
                var bounds = Rect.Inflate(new Rect(0, 0, width, height), -pixel, -pixel);
                _area = new RectangleGeometry(bounds, pixel, pixel);
                _edge.Children.Add(_area);
                _edge.Children.Add(new RectangleGeometry(Rect.Inflate(bounds, -2 * pixel, -2 * pixel)));
                _edge.Freeze();

                var stops = new GradientStopCollection(101);
                for (int i = 0; i <= 100; i++)
                    stops.Add(new GradientStop(LightSample(color, alwaysCombine, i), i / 100d));
                stops.Freeze();
                // _DrawHotTrackingLight (0x42584) passes radii, not diameters.
                int standard = (int)Math.Round(height * scale);
                int rx = 7 * Math.Max((int)Math.Round(bounds.Width * scale), standard) / 4;
                int ry = 7 * standard / 4;
                RadialGradientBrush Layer(int x, int y) => new(stops)
                {
                    MappingMode = BrushMappingMode.Absolute, RadiusX = x / scale, RadiusY = y / scale
                };
                _body = Layer(rx, ry);
                _rim = Layer(3 * rx / 2, 3 * ry / 2);
            }

            internal void Draw(DrawingContext dc, bool vertical, double offset, double opacity)
            {
                var bounds = _area.Rect;
                var center = vertical
                    ? new Point(bounds.Left + Math.Floor(bounds.Width * _scale / 2) / _scale, bounds.Top + offset)
                    : new Point(bounds.Left + offset, bounds.Bottom);
                _body.Center = _body.GradientOrigin = _rim.Center = _rim.GradientOrigin = center;
                _body.Opacity = _rim.Opacity = Math.Round(opacity * 255, MidpointRounding.AwayFromZero) / 255;
                dc.DrawGeometry(_body, null, _area);
                dc.DrawGeometry(_rim, null, _edge);
            }
        }

        internal static void Button(DrawingContext dc, int state, Rect bounds, bool vertical)
        {
            if (state < 0) return;
            var source = vertical ? ReferenceArt.VerticalButton(state) : ReferenceArt.Button(state);
            if (source != null)
            {
                DrawSliced(dc, source, bounds, 3, 3, bounds.Height == source.PixelHeight ? 0 : 3);
                return;
            }
            bool active = state is >= 3 and <= 5;
            bool down = state is 2 or 5 or 9;
            var fill = state == 6
                ? new LinearGradientBrush(Colors.Gold, Colors.DarkOrange, 90)
                : new LinearGradientBrush(Color.FromArgb(active ? (byte)185 : (byte)100, 255, 255, 255),
                    Color.FromArgb(active ? (byte)110 : (byte)28, 196, 223, 254), down ? 270 : 90);
            var edge = state is 0 or 7 ? Brushes.SlateGray : Brushes.White;
            dc.DrawRoundedRectangle(fill, new Pen(edge, 1), Rect.Inflate(bounds, -1.5, -1.5), 2, 2);
        }

        internal static void Stack(DrawingContext dc, int depth, bool active, Rect bounds)
        {
            if (depth == 0) return;
            if (ReferenceArt.Stack(depth, active) is { } image)
            {
                // The regular strip stretches a single scanline. Preserve both ends
                // when its original 39px of fixed margins exceed the small row.
                DrawSliced(dc, image, new Rect(bounds.Right, 0, 8, bounds.Height), 7, 0, 4,
                    bounds.Height < image.PixelHeight ? 4 : 35);
            }
            else
                for (int i = 0; i < depth; ++i)
                    dc.DrawRoundedRectangle(active ? Brushes.LightSteelBlue : Brushes.SteelBlue,
                        new Pen(Brushes.LightSlateGray, 1), new Rect(bounds.Right + i * 4, 2, 3, bounds.Height - 4), 1, 1);
        }

        internal static void Progress(DrawingContext dc, int part, Rect rect)
        {
            if (rect.Width <= 0) return;
            if (ReferenceArt.Progress(part) is { } image)
            {
                int left = part == 10 ? 0 : 2;
                int right = part switch { 10 => 0, 12 => 2, _ => 3 };
                DrawSliced(dc, image, rect, left, right, 2);
                return;
            }
            var light = part switch { 11 => Colors.Red, 12 => Colors.Yellow, _ => Colors.LimeGreen };
            dc.DrawRectangle(new LinearGradientBrush(Color.Multiply(light, .55f), light, 0), null, rect);
        }

        internal static void DrawSliced(DrawingContext dc, BitmapSource source, Rect rect, int left, int right,
            int top, int? bottom = null)
        {
            int lower = bottom ?? top;
            if (rect.Width == source.PixelWidth && rect.Height == source.PixelHeight ||
                rect.Width <= left + right || rect.Height <= top + lower)
            {
                dc.DrawImage(source, rect);
                return;
            }

            var key = (source, left, right, top, lower);
            if (!Slices.TryGetValue(key, out var slices))
            {
                slices = new BitmapSource?[9];
                int w = source.PixelWidth, h = source.PixelHeight;
                ReadOnlySpan<int> x = [0, left, w - right, w];
                ReadOnlySpan<int> y = [0, top, h - lower, h];
                for (int i = 0; i < 9; ++i)
                {
                    int col = i % 3, row = i / 3;
                    var src = new Int32Rect(x[col], y[row], x[col + 1] - x[col], y[row + 1] - y[row]);
                    if (src.Width == 0 || src.Height == 0) continue;
                    var crop = new CroppedBitmap(source, src);
                    crop.Freeze();
                    slices[i] = crop;
                }
                Slices[key] = slices;
            }

            ReadOnlySpan<double> xs = [rect.Left, rect.Left + left, rect.Right - right, rect.Right];
            ReadOnlySpan<double> ys = [rect.Top, rect.Top + top, rect.Bottom - lower, rect.Bottom];
            for (int i = 0; i < 9; ++i)
            {
                if (slices[i] is not { } crop) continue;
                int col = i % 3, row = i / 3;
                dc.DrawImage(crop, new Rect(xs[col], ys[row], xs[col + 1] - xs[col], ys[row + 1] - ys[row]));
            }
        }
    }
}
