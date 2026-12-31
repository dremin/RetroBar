#nullable enable
using RetroBar.Controls.Superbar;
using RetroBar.Utilities;
using RetroBar.Utilities.Superbar;
using System;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shell;

namespace RetroBar.Controls.Aero
{
    /// <summary>One TaskBand2 button. All dimensions are 96-DPI units.</summary>
    internal sealed class TaskFace : FrameworkElement
    {
        private static DependencyProperty Animated(string name, double initial = 0) =>
            DependencyProperty.Register(name, typeof(double), typeof(TaskFace),
                new FrameworkPropertyMetadata(initial, FrameworkPropertyMetadataOptions.AffectsRender));

        private static readonly DependencyProperty Heat = Animated("Heat");
        private static readonly DependencyProperty LightOffset = Animated("LightOffset", 30);
        private static readonly DependencyProperty Flash = Animated("Flash", 1);
        private static readonly DependencyProperty Sweep = Animated("Sweep", .5);

        private int _depth, _count, _progressPart;
        private double _progress;
        private Point _pointer;
        private bool _active, _flashing, _hover, _pressed, _keyboard;
        private ImageSource? _icon, _overlay;
        private FormattedText? _initial, _caption, _shadow;
        private string _letter = "", _title = "";
        private Color _dominant = Colors.Cyan;
        private TaskSkin.HotLight? _light;

        internal string Status { get; private set; } = "";
        private double FaceWidth => Width - (_depth switch { 0 => 0, 1 => 5, _ => 8 });
        private double PixelScale => TaskScale * VisualTreeHelper.GetDpi(this).DpiScaleX;
        // HandleMouseMove (0x44748) measures along the bar from a one-pixel
        // expanded hit rectangle. Keyboard focus uses _ComputeHotTrackGlowOffset.
        private double PointerOffset => Math.Clamp(Vertical ? _pointer.Y : _pointer.X, 0, Vertical ? Height : Width)
            + 1 / PixelScale;
        private double RestOffset => Vertical ? Height : Math.Floor(FaceWidth * PixelScale / 2) / PixelScale;
        internal bool Vertical { get; private set; }
        internal bool SmallIcons { get; private set; }
        internal bool ShowLabel { get; private set; }
        internal double TaskScale { get; private set; } = 1;
        private int IconSize => SmallIcons ? 16 : 32;
        internal int IconPixels(double dpi) => (int)Math.Clamp(Math.Round(IconSize * TaskScale * dpi), 1, 512);

        internal void Configure(bool vertical, bool smallIcons, bool showLabel, double width, double taskScale)
        {
            Vertical = vertical;
            SmallIcons = smallIcons;
            ShowLabel = showLabel;
            TaskScale = taskScale;
            Width = width;
            Height = smallIcons ? 30 : vertical ? 46 : 40;
            ResetLight();
            SampleIcon();
            FormatTitle();
            InvalidateVisual();
        }

        internal TaskFace()
        {
            Width = 60;
            Height = 40;
            ClipToBounds = true;
            IsHitTestVisible = false;
            IsVisibleChanged += (_, _) => RefreshLoops();
        }

        internal void Update(int windows, bool isActive, ImageSource? image, string fallback, TaskAppearance? appearance,
            string windowTitle = "")
        {
            bool attention = windows > 0 && appearance?.Flashing == true;
            var badge = windows > 0 ? appearance?.Overlay : null;
            var value = appearance?.Progress;
            int part = windows == 0 || value == null || !double.IsFinite(value.Value) ? 0 :
                appearance!.State switch
                {
                    TaskbarItemProgressState.Normal => 9,
                    TaskbarItemProgressState.Indeterminate => 10,
                    TaskbarItemProgressState.Error => 11,
                    TaskbarItemProgressState.Paused => 12,
                    _ => 0
                };
            double fraction = part == 0 ? 0 : Math.Clamp(value!.Value, 0, 1);
            if (windows == _count && isActive == _active && _icon == image && fallback == _letter && _title == windowTitle &&
                attention == _flashing && _overlay == badge && part == _progressPart && fraction == _progress)
                return;

            bool loopsChanged = _flashing != attention || _progressPart != part;
            bool rebuildLight = _count != windows || _flashing != attention;
            _count = windows;
            _depth = Math.Clamp(_count - 1, 0, 2);
            _active = isActive;
            _flashing = attention;
            _overlay = badge;
            _progressPart = part;
            _progress = fraction;
            if (_icon != image || _letter != fallback)
            {
                _icon = image;
                _letter = fallback;
                SampleIcon();
            }
            if (_title != windowTitle || rebuildLight)
            {
                _title = windowTitle;
                FormatTitle();
            }
            if (rebuildLight) ResetLight();
            if (loopsChanged) RefreshLoops();

            Status = windows == 0 ? LocalizedText.Get("superbar_pinned_idle") : LocalizedText.Format("superbar_windows", windows) +
                (_active ? LocalizedText.Get("superbar_active") : "") + (_flashing ? LocalizedText.Get("superbar_flashing") : "") +
                (part switch { 9 => LocalizedText.Format("superbar_progress", _progress), 10 => LocalizedText.Get("superbar_working"),
                    11 => LocalizedText.Format("superbar_error", _progress), 12 => LocalizedText.Format("superbar_paused", _progress), _ => "" });
            InvalidateVisual();
        }

        protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
        {
            base.OnDpiChanged(oldDpi, newDpi);
            ResetLight();
            SampleIcon();
            FormatTitle();
            InvalidateVisual();
        }

        private void SampleIcon()
        {
            var dpi = VisualTreeHelper.GetDpi(this);
            _dominant = _icon == null ? Colors.Cyan : TaskIcon.Sample(_icon, IconPixels(dpi.DpiScaleX) / 32d) ?? Colors.Cyan;
            _initial = _letter.Length == 0 ? null : new FormattedText(_letter, CultureInfo.CurrentUICulture,
                FlowDirection.LeftToRight, new Typeface("Segoe UI"), SmallIcons ? 12 : 19, Brushes.White, dpi.PixelsPerDip);
            _light = null;
        }

        private void ResetLight()
        {
            _light = null;
            Transition(LightOffset, _hover ? PointerOffset : RestOffset, 0);
        }

        private void FormatTitle()
        {
            _caption = _shadow = null;
            double available = FaceWidth - IconSize - 18;
            if (!ShowLabel || _title.Length == 0 || available <= 0) return;
            double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            var font = new Typeface("Segoe UI, Microsoft YaHei UI");
            FormattedText Line(Brush brush) => new(_title, CultureInfo.CurrentUICulture, FlowDirection, font, 12, brush, dpi)
            {
                MaxLineCount = 1, MaxTextWidth = available, Trimming = TextTrimming.CharacterEllipsis
            };
            _caption = Line(SystemParameters.HighContrast ? SystemColors.WindowTextBrush : Brushes.White);
            if (!SystemParameters.HighContrast) _shadow = Line(Brushes.Black);
        }

        internal void SetInput(bool over, bool down, bool focused)
        {
            bool wasHot = _hover || _keyboard;
            _hover = over;
            _pressed = down;
            _keyboard = focused;
            bool hot = _hover || _keyboard;
            // g_animData slots 8/9/10: enter, return to centre, leave.
            if (hot != wasHot) Transition(Heat, hot ? 1 : 0, hot ? 200 : 300);
            if (_hover) Transition(LightOffset, PointerOffset, 0);
            else if (_keyboard) Transition(LightOffset, RestOffset, 200);
            // HandleGroupHotTrackOut (0x4533c) cancels slot 9 before fading.
            else if (wasHot) Transition(LightOffset, (double)GetValue(LightOffset), 0);
            InvalidateVisual();
        }

        internal void Track(Point point)
        {
            _pointer = point;
            if (_hover) SetValue(LightOffset, PointerOffset);
        }

        private void Transition(DependencyProperty property, double value, int ms)
        {
            double current = (double)GetValue(property);
            SetValue(property, value);
            BeginAnimation(property, ms > 0 && IsVisible && SystemParameters.ClientAreaAnimation
                ? new DoubleAnimation(current, value, TimeSpan.FromMilliseconds(ms)) { FillBehavior = FillBehavior.Stop }
                : null);
        }

        private void RefreshLoops()
        {
            bool animate = IsVisible && SystemParameters.ClientAreaAnimation;
            // No running clocks on detached buttons. The static frame is visible with motion disabled.
            BeginAnimation(Flash, animate && _flashing
                ? new DoubleAnimation(1, .3, TimeSpan.FromMilliseconds(500))
                    { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever } : null);
            // Indeterminate progress communicates ongoing work even when Windows
            // disables decorative transitions. Stop the clock as soon as it is hidden.
            BeginAnimation(Sweep, IsVisible && !SystemParameters.HighContrast && _progressPart == 10
                ? new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(1500))
                    { RepeatBehavior = RepeatBehavior.Forever } : null);
        }

        protected override void OnRender(DrawingContext dc)
        {
            double w = FaceWidth;
            var bounds = new Rect(0, 0, w, Height);
            double heat = (double)GetValue(Heat);
            TaskSkin.Stack(dc, _depth, _active, bounds);
            if (_progressPart != 0 && !SystemParameters.HighContrast) DrawProgress(dc, w);

            if (_count > 0)
            {
                int state = (_active ? 3 : 0) + (_pressed ? 2 : _hover || _keyboard ? 1 : 0);
                if (_flashing)
                {
                    dc.PushOpacity((double)GetValue(Flash));
                    TaskSkin.Button(dc, 6, bounds, Vertical);
                    dc.Pop();
                }
                // _DrawRegularButton (0x4cd0) draws the glass frame over the light.
                if (heat > 0) DrawLight(dc, heat);
                TaskSkin.Button(dc, state, bounds, Vertical);
            }
            else if (_pressed || heat > 0)
            {
                dc.PushOpacity(_pressed ? 1 : heat);
                TaskSkin.Button(dc, _pressed ? 9 : 8, bounds, Vertical);
                dc.Pop();
            }

            double size = IconSize;
            double x = _caption != null ? 6 : Math.Floor((w - size) / 2);
            double y = (Height - size) / 2 + (_pressed ? 1 : 0);
            if (_icon != null) dc.DrawImage(_icon, new Rect(x, y, size, size));
            else if (_initial != null)
                dc.DrawText(_initial, new Point(x + (size - _initial.Width) / 2, y + (size - _initial.Height) / 2));
            if (_overlay != null) dc.DrawImage(_overlay, new Rect(x + size / 2, y + size / 2, size / 2, size / 2));
            if (_caption != null)
            {
                var origin = new Point(x + size + 6, y + Math.Floor((size - _caption.Height) / 2));
                if (_shadow != null)
                {
                    dc.PushOpacity(.65);
                    dc.DrawText(_shadow, origin + new Vector(0, 1));
                    dc.Pop();
                }
                dc.DrawText(_caption, origin);
            }
            if (_keyboard)
            {
                var pen = new Pen(SystemColors.HighlightTextBrush, 1) { DashStyle = DashStyles.Dot };
                dc.DrawRectangle(null, pen, Rect.Inflate(bounds, -2.5, -2.5));
            }
        }

        private void DrawProgress(DrawingContext dc, double w)
        {
            // The shell passes a normalised fraction here. Preserve the four-pixel minimum at zero.
            if (_progressPart == 10)
            {
                dc.PushClip(new RectangleGeometry(new Rect(0, 0, w, Height)));
                double x = (double)GetValue(Sweep) * (w + 42) - 42;
                TaskSkin.Progress(dc, 10, new Rect(x, 0, 42, Height));
                dc.Pop();
            }
            else
            {
                double width = Math.Max(4, Math.Round(_progress * w, MidpointRounding.AwayFromZero));
                TaskSkin.Progress(dc, _progressPart, new Rect(0, 0, width, Height));
            }
        }

        private void DrawLight(DrawingContext dc, double heat)
        {
            // CTaskBand::_LoadSettings (0x2ded0) sets bit 2 for Always combine,
            // independent of the number of windows in the current group.
            bool alwaysCombine = !ShowLabel;
            for (var parent = VisualTreeHelper.GetParent(this); parent != null; parent = VisualTreeHelper.GetParent(parent))
            {
                if (parent is not SuperbarTaskStrip strip) continue;
                alwaysCombine = strip.CombineMode == SuperbarCombineMode.Always;
                break;
            }
            if (_light == null || _light.AlwaysCombine != alwaysCombine)
                _light = new TaskSkin.HotLight(_flashing ? Color.FromRgb(255, 229, 102) : _dominant,
                    alwaysCombine, FaceWidth, Height, PixelScale);
            _light.Draw(dc, Vertical, (double)GetValue(LightOffset), heat);
        }
    }
}
