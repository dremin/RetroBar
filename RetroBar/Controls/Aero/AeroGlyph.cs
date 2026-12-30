#nullable enable
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;

namespace RetroBar.Controls.Aero
{
    /// <summary>Visuals only. The host button keeps its existing click, drag, menu and Peek behavior.</summary>
    public sealed class AeroGlyph : Grid
    {
        private const FrameworkPropertyMetadataOptions Layout = FrameworkPropertyMetadataOptions.AffectsMeasure |
            FrameworkPropertyMetadataOptions.AffectsRender;

        public static readonly DependencyProperty IsDesktopProperty = DependencyProperty.Register(
            nameof(IsDesktop), typeof(bool), typeof(AeroGlyph),
            new FrameworkPropertyMetadata(false, Layout, (o, _) => ((AeroGlyph)o).Update(reset: true)));

        public bool IsDesktop
        {
            get => (bool)GetValue(IsDesktopProperty);
            set => SetValue(IsDesktopProperty, value);
        }

        public static readonly DependencyProperty VerticalProperty = DependencyProperty.Register(
            nameof(Vertical), typeof(bool), typeof(AeroGlyph),
            new FrameworkPropertyMetadata(false, Layout));

        public bool Vertical
        {
            get => (bool)GetValue(VerticalProperty);
            set => SetValue(VerticalProperty, value);
        }

        public static readonly DependencyProperty EdgeProperty = DependencyProperty.Register(
            nameof(Edge), typeof(Dock), typeof(AeroGlyph),
            new FrameworkPropertyMetadata(Dock.Bottom, FrameworkPropertyMetadataOptions.AffectsRender));

        public Dock Edge
        {
            get => (Dock)GetValue(EdgeProperty);
            set => SetValue(EdgeProperty, value);
        }

        // The complete horizontal bar can be taller than this button in multi-row layouts.
        public static readonly DependencyProperty BandHeightProperty = DependencyProperty.Register(
            nameof(BandHeight), typeof(double), typeof(AeroGlyph),
            new FrameworkPropertyMetadata(double.NaN, FrameworkPropertyMetadataOptions.AffectsRender));

        public double BandHeight
        {
            get => (double)GetValue(BandHeightProperty);
            set => SetValue(BandHeightProperty, value);
        }

        private static DependencyProperty StateProperty(string name) =>
            DependencyProperty.Register(name, typeof(bool), typeof(AeroGlyph),
                new PropertyMetadata(false, (o, _) => ((AeroGlyph)o).Update()));

        private static readonly DependencyProperty HotProperty = StateProperty("Hot");
        private static readonly DependencyProperty DownProperty = StateProperty("Down");
        private static readonly DependencyProperty SelectedProperty = StateProperty("Selected");
        internal static readonly DependencyProperty HotFractionProperty = DependencyProperty.Register(
            "HotFraction", typeof(double), typeof(AeroGlyph),
            new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));

        private int _state;
        private OrbBlend? _blend;

        public AeroGlyph()
        {
            Background = Brushes.Transparent;
            ClipToBounds = true;
            Focusable = false;
            FlowDirection = FlowDirection.LeftToRight;
            SnapsToDevicePixels = true;
            RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
            IsEnabledChanged += (_, _) => Update(reset: true);
            Unloaded += (_, _) => BeginAnimation(HotFractionProperty, null);
            // These bindings work both in a loose ControlTemplate and as ordinary button content.
            var button = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(ButtonBase), 1);
            SetBinding(HotProperty, new Binding(nameof(IsMouseOver)) { RelativeSource = button });
            SetBinding(DownProperty, new Binding(nameof(ButtonBase.IsPressed)) { RelativeSource = button });
            SetBinding(SelectedProperty, new Binding
            {
                RelativeSource = button, Path = new PropertyPath(ToggleButton.IsCheckedProperty), TargetNullValue = false
            });
        }

        protected override Size MeasureOverride(Size availableSize)
        {
            var normal = !IsDesktop ? new Size(54, 40) : Vertical ? new Size(64, 15) : new Size(17, 40);
            return new Size(Math.Min(normal.Width, availableSize.Width), Math.Min(normal.Height, availableSize.Height));
        }

        protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
        {
            base.OnDpiChanged(oldDpi, newDpi);
            InvalidateVisual();
        }

        // Explorer compares the tray window height (physical pixels) with the
        // unglowed button height. Equality and both vertical edges use StartMiddle.
        internal static ReferenceArt.OrbStyle OrbStyle(Dock edge, double bandHeight, double scale)
        {
            if (Math.Round(bandHeight * scale) >= ReferenceArt.OrbSize(scale).Height)
                return ReferenceArt.OrbStyle.Middle;
            return edge switch
            {
                Dock.Top => ReferenceArt.OrbStyle.Top,
                Dock.Bottom => ReferenceArt.OrbStyle.Bottom,
                _ => ReferenceArt.OrbStyle.Middle
            };
        }

        // Only the glow extends beyond the normal row. Small taskbars scale the
        // complete artwork uniformly. Additional rows never enlarge the start orb.
        internal static Rect OrbBounds(Size size, double scale = 1)
        {
            var art = ReferenceArt.OrbSize(scale);
            double diameter = art.Pixels / art.Scale * Math.Min(1, Math.Min(size.Width, size.Height) / 40);
            return new Rect((size.Width - diameter) / 2, (size.Height - diameter) / 2, diameter, diameter);
        }

        protected override void OnRender(DrawingContext dc)
        {
            base.OnRender(dc);
            if (RenderSize.Width < 1 || RenderSize.Height < 1) return;
            if (!IsDesktop)
            {
                double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
                var style = OrbStyle(Edge, BandHeight > 0 ? BandHeight : RenderSize.Height, scale);
                dc.DrawImage(OrbFrame(scale, style), OrbBounds(RenderSize, scale));
                return;
            }

            // CShowDesktopButton::_Paint draws the current state directly.
            var strip = Vertical ? ReferenceArt.VerticalDesktop(_state) : ReferenceArt.Desktop(_state);
            if (strip != null)
                TaskSkin.DrawSliced(dc, strip, new Rect(RenderSize), 2, 2, Vertical ? 2 : 15, 2);
            else if (Vertical)
            {
                dc.PushTransform(new MatrixTransform(0, 1, -1, 0, RenderSize.Width, 0));
                dc.DrawImage(Fallback(_state, true), new Rect(0, 0, RenderSize.Height, RenderSize.Width));
                dc.Pop();
            }
            else dc.DrawImage(Fallback(_state, true), new Rect(RenderSize));
        }

        private ImageSource OrbFrame(double scale, ReferenceArt.OrbStyle style)
        {
            double hot = (double)GetValue(HotFractionProperty);
            if (_state == 2 || hot <= 0 || hot >= 1)
                return (ImageSource?)ReferenceArt.Orb(_state == 2 ? 2 : hot >= 1 ? 1 : 0, scale, style)
                    ?? Fallback(_state, false, hot);
            if (ReferenceArt.Orb(0, scale, style) is not { } idle ||
                ReferenceArt.Orb(1, scale, style) is not { } hover)
                return Fallback(_state, false, hot);

            if (_blend == null || _blend.Idle != idle)
                _blend = new OrbBlend(idle, hover);
            return _blend.Frame(hot, leaving: _state == 0);
        }

        // CStartButton::StartAnimation reverses a running fade at the same speed.
        // Only normal <-> hot fades. Press, release and Show Desktop are immediate.
        internal static double FadeMilliseconds(int previous, int next, double hot, bool desktop) =>
            desktop || previous == 2 || next == 2 || previous == next ? 0 : 300 * Math.Abs(next - hot);

        private void Update(bool reset = false)
        {
            int next = !IsEnabled ? 0 : (bool)GetValue(DownProperty) || (bool)GetValue(SelectedProperty) ? 2
                : (bool)GetValue(HotProperty) ? 1 : 0;
            if (next == _state && !reset) return;
            double from = (double)GetValue(HotFractionProperty), to = next == 1 ? 1 : 0;
            double ms = reset ? 0 : FadeMilliseconds(_state, next, from, IsDesktop);
            _state = next;
            SetValue(HotFractionProperty, to);
            BeginAnimation(HotFractionProperty, ms > 0 && IsVisible && SystemParameters.ClientAreaAnimation &&
                !SystemParameters.HighContrast
                ? new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(ms)) { FillBehavior = FillBehavior.Stop }
                : null);
            InvalidateVisual();
        }

        // Both frames are premultiplied BGRA. Interpolate all four channels on
        // one surface. Two source-over layers at 50% would leave only 75% coverage.
        internal sealed class OrbBlend
        {
            internal BitmapSource Idle { get; }
            private readonly byte[] _a, _b, _pixels;
            private readonly WriteableBitmap _output;
            private readonly int _stride;
            private int _lastAlpha = -1;

            internal OrbBlend(BitmapSource idle, BitmapSource hover)
            {
                Idle = idle;
                _stride = idle.PixelWidth * 4;
                int length = _stride * idle.PixelHeight;
                _a = new byte[length];
                _b = new byte[length];
                _pixels = new byte[length];
                idle.CopyPixels(_a, _stride, 0);
                hover.CopyPixels(_b, _stride, 0);
                _output = new WriteableBitmap(idle.PixelWidth, idle.PixelHeight, 96, 96, PixelFormats.Pbgra32, null);
            }

            internal BitmapSource Frame(double hot, bool leaving = false)
            {
                // MulDiv rounds the transition's elapsed fraction. At 150 ms the
                // hot weight is 128 on entry and 127 on exit.
                int elapsed = (int)Math.Round((leaving ? 1 - hot : hot) * 255, MidpointRounding.AwayFromZero);
                int alpha = leaving ? 255 - elapsed : elapsed;
                if (alpha == _lastAlpha) return _output;
                for (int i = 0; i < _pixels.Length; i++)
                    _pixels[i] = (byte)((_a[i] * (255 - alpha) + _b[i] * alpha + 127) / 255);
                _output.WritePixels(new Int32Rect(0, 0, _output.PixelWidth, _output.PixelHeight), _pixels, _stride, 0);
                _lastAlpha = alpha;
                return _output;
            }
        }

        // Vector fallback if the requested image strip is unavailable.
        private static ImageSource Fallback(int state, bool desktop, double hot = 0)
        {
            var drawing = new DrawingGroup();
            using (var dc = drawing.Open())
            {
                if (desktop)
                {
                    var top = Color.FromArgb(state == 1 ? (byte)190 : (byte)94, 214, 241, 255);
                    var bottom = Color.FromArgb(90, 59, 115, 160);
                    var glass = new LinearGradientBrush(top, bottom, state == 2 ? 270 : 90);
                    dc.DrawRectangle(glass, new Pen(Brushes.MidnightBlue, 1), new Rect(.5, .5, 16, 39));
                    dc.DrawLine(new Pen(Brushes.LightBlue, 1), new Point(1.5, 1), new Point(1.5, 39));
                }
                else
                {
                    dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, 54, 54));
                    var center = new Point(27, 27);
                    var centerColor = Color.FromRgb((byte)Math.Round(224 * hot), (byte)Math.Round(191 + 64 * hot), 255);
                    var blue = new RadialGradientBrush(centerColor,
                        state == 2 ? Colors.MidnightBlue : Color.FromRgb(15, 57, 100))
                    {
                        GradientOrigin = new Point(.5, state == 2 ? .2 : .83), RadiusX = .65, RadiusY = .65
                    };
                    dc.DrawEllipse(blue, new Pen(Brushes.LightSteelBlue, 1), center, 17.5, 17.5);
                    dc.PushTransform(new RotateTransform(10, 27, 27));
                    Brush[] panes = [Brushes.OrangeRed, Brushes.YellowGreen, Brushes.DodgerBlue, Brushes.Gold];
                    for (int i = 0; i < panes.Length; i++)
                        dc.DrawRoundedRectangle(panes[i], null, new Rect(18 + 10 * (i % 2), 18 + 10 * (i / 2), 8, 8), 1, 1);
                    dc.Pop();
                    var shine = new LinearGradientBrush(Color.FromArgb(170, 255, 255, 255), Colors.Transparent, 90);
                    dc.DrawEllipse(shine, null, new Point(27, 18), 13, 7);
                }
            }
            var result = new DrawingImage(drawing);
            result.Freeze();
            return result;
        }
    }
}
