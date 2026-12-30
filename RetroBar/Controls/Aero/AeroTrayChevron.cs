#nullable enable
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace RetroBar.Controls.Aero
{
    /// <summary>TrayNotify button. The dock edge determines the direction even while the flyout is open.</summary>
    public sealed class AeroTrayChevron : FrameworkElement
    {
        public enum ButtonState { Normal, Hot, Pressed }

        public static readonly DependencyProperty EdgeProperty = DependencyProperty.Register(
            nameof(Edge), typeof(Dock), typeof(AeroTrayChevron),
            new FrameworkPropertyMetadata(Dock.Bottom, FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty StateProperty = DependencyProperty.Register(
            nameof(State), typeof(ButtonState), typeof(AeroTrayChevron),
            new FrameworkPropertyMetadata(ButtonState.Normal, FrameworkPropertyMetadataOptions.AffectsRender));

        public Dock Edge { get => (Dock)GetValue(EdgeProperty); set => SetValue(EdgeProperty, value); }
        public ButtonState State { get => (ButtonState)GetValue(StateProperty); set => SetValue(StateProperty, value); }

        protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
        {
            base.OnDpiChanged(oldDpi, newDpi);
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            // Preserve the whole toggle's hit target, including the transparent normal frame.
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
            double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
            var image = ReferenceArt.Chevron(Edge, (int)State, scale);
            bool contrast = SystemParameters.HighContrast;
            double factor = image == null ? scale : Math.Max(1, scale / 1.5);
            double w = Math.Round((image?.PixelWidth ?? 21) * factor);
            double h = Math.Round((image?.PixelHeight ?? 20) * factor);
            var face = new Rect(Math.Floor((ActualWidth * scale - w) / 2) / scale,
                Math.Floor((ActualHeight * scale - h) / 2) / scale, w / scale, h / scale);
            if (image != null && !contrast)
            {
                dc.DrawImage(image, face);
                return;
            }

            bool active = State != ButtonState.Normal;
            if (active)
            {
                Brush fill = contrast ? SystemColors.HighlightBrush : new LinearGradientBrush(
                    Color.FromArgb(State == ButtonState.Pressed ? (byte)110 : (byte)165, 255, 255, 255),
                    Color.FromArgb(50, 174, 212, 247), 90);
                face.Inflate(-.5, -.5);
                dc.DrawRoundedRectangle(fill, new Pen(contrast ? SystemColors.WindowTextBrush :
                    new SolidColorBrush(Color.FromArgb(130, 0, 0, 0)), 1), face, 2, 2);
            }
            var ink = contrast ? active ? SystemColors.HighlightTextBrush : SystemColors.WindowTextBrush : Brushes.White;
            dc.PushTransform(new TranslateTransform(face.Left + face.Width / 2, face.Top + face.Height / 2));
            dc.PushTransform(new RotateTransform(Edge switch { Dock.Top => 180, Dock.Left => 90, Dock.Right => -90, _ => 0 }));
            dc.DrawGeometry(ink, contrast ? null : new Pen(new SolidColorBrush(Color.FromArgb(128, 0, 0, 30)), 1),
                Geometry.Parse("M -4,2 L 0,-2 4,2 Z"));
            dc.Pop();
            dc.Pop();
        }
    }
}
