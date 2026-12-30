using RetroBar.Utilities;
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace RetroBar.Controls.Aero
{
    // Keep the icon and the shell's mouse callbacks independent of the animated background.
    internal sealed class AeroTrayIcon : Border
    {
        private static readonly DependencyProperty HotProperty = Fraction("Hot");
        private static readonly DependencyProperty PressedProperty = Fraction("Pressed");
        internal bool InOverflow { get; set; }

        private static DependencyProperty Fraction(string name) => DependencyProperty.Register(
            name, typeof(double), typeof(AeroTrayIcon),
            new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));

        public AeroTrayIcon()
        {
            MouseEnter += (_, _) => SetState(true, false);
            MouseLeave += (_, _) => SetState(false, false);
            PreviewMouseLeftButtonDown += (_, _) => SetState(true, true);
            PreviewMouseLeftButtonUp += (_, _) => SetState(IsMouseOver, false);
            LostMouseCapture += (_, _) => SetState(IsMouseOver, false);
            Unloaded += (_, _) => SetState(false, false);
        }

        internal void SetState(bool hot, bool pressed)
        {
            if (!Settings.Instance.UsesAero && !HasAnimatedProperties) return;
            // TrayNotify::Toolbar inherits the 250 ms rollover from Toolbar.
            Fade(HotProperty, hot, pressed ? 0 : 250);
            Fade(PressedProperty, pressed, pressed ? 60 : 140);
        }

        private void Fade(DependencyProperty property, bool active, int duration)
        {
            double from = (double)GetValue(property), to = active ? 1 : 0;
            if ((double)GetAnimationBaseValue(property) == to && duration > 0 && IsVisible) return;
            SetValue(property, to);
            BeginAnimation(property, duration > 0 && from != to && IsVisible &&
                SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast
                ? new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(duration * Math.Abs(to - from)))
                    { FillBehavior = FillBehavior.Stop }
                : null);
        }

        protected override void OnRender(DrawingContext dc)
        {
            base.OnRender(dc);
            double hot = (double)GetValue(HotProperty);
            if (hot <= 0 || !Settings.Instance.UsesAero) return;
            double down = (double)GetValue(PressedProperty);
            var bounds = new Rect(RenderSize);
            if (SystemParameters.HighContrast)
            {
                bounds.Inflate(-1, -1);
                dc.DrawRectangle(null, new Pen(SystemColors.HighlightBrush, down > 0 ? 2 : 1), bounds);
                return;
            }

            DrawFrame(1, hot * (1 - down));
            DrawFrame(2, hot * down);

            void DrawFrame(int state, double opacity)
            {
                if (opacity <= 0) return;
                dc.PushOpacity(opacity);
                if (!InOverflow && ReferenceArt.TrayIcon(state) is { } image)
                    TaskSkin.DrawSliced(dc, image, bounds, 2, 2, 14);
                else
                {
                    var fill = state == 1 ? Color.FromRgb(229, 243, 255) : Color.FromRgb(196, 225, 252);
                    var edge = state == 1 ? Color.FromRgb(160, 201, 237) : Color.FromRgb(98, 157, 210);
                    var rect = Rect.Inflate(bounds, -.5, -.5);
                    dc.DrawRoundedRectangle(new SolidColorBrush(fill), new Pen(new SolidColorBrush(edge), 1), rect, 3, 3);
                }
                dc.Pop();
            }
        }
    }
}
