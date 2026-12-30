#nullable enable
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace RetroBar.Controls.Aero
{
    /// <summary>TrayNotify::Clock part 1. Keep the host clock's bindings, mouse handling and locale.</summary>
    public sealed class AeroClockFace : Border
    {
        internal const double DateWidth = 72;
        private static readonly DependencyPropertyKey NarrowKey = DependencyProperty.RegisterReadOnly(
            nameof(Narrow), typeof(bool), typeof(AeroClockFace), new PropertyMetadata(false));
        public static readonly DependencyProperty NarrowProperty = NarrowKey.DependencyProperty;
        public bool Narrow => (bool)GetValue(NarrowProperty);

        private bool _pressed;
        private UIElement? _host;

        public AeroClockFace()
        {
            Background = Brushes.Transparent;
            SizeChanged += (_, e) => SetValue(NarrowKey, e.NewSize.Width < DateWidth);
            Loaded += (_, _) =>
            {
                _host = TemplatedParent as UIElement ?? this;
                _host.IsKeyboardFocusWithinChanged += FocusChanged;
                InvalidateVisual();
            };
            Unloaded += (_, _) =>
            {
                if (_host != null) _host.IsKeyboardFocusWithinChanged -= FocusChanged;
                _host = null;
                _pressed = false;
            };
            IsEnabledChanged += (_, _) => Release();
            MouseEnter += (_, _) => InvalidateVisual();
            MouseLeave += (_, _) => Release();
            LostMouseCapture += (_, _) => Release();
        }

        private void FocusChanged(object sender, DependencyPropertyChangedEventArgs e) => InvalidateVisual();

        private void Release()
        {
            _pressed = false;
            InvalidateVisual();
        }

        protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            _pressed = IsEnabled;
            InvalidateVisual();
            base.OnPreviewMouseLeftButtonDown(e);
        }

        protected override void OnPreviewMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            Release();
            base.OnPreviewMouseLeftButtonUp(e);
        }

        protected override void OnRender(DrawingContext dc)
        {
            base.OnRender(dc);
            if (RenderSize.Width <= 0 || RenderSize.Height <= 0) return;
            // CClockCtl::_DoPaint selects the current frame, with no cross-fade.
            bool keyboard = _host?.IsKeyboardFocusWithin == true &&
                InputManager.Current.MostRecentInputDevice is KeyboardDevice;
            int state = !IsEnabled ? 0 : _pressed ? 2 : IsMouseOver || keyboard ? 1 : 0;
            var rect = new Rect(RenderSize);
            if (ReferenceArt.Clock(state) is { } image)
                TaskSkin.DrawSliced(dc, image, rect, 2, 2, 14);
            else if (state != 0)
                dc.DrawRoundedRectangle(new SolidColorBrush(state == 2 ? Color.FromArgb(68, 5, 29, 53)
                    : Color.FromArgb(45, 255, 255, 255)), null, rect, 3, 3);
        }
    }
}
