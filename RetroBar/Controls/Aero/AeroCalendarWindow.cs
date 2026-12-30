#nullable enable
using ManagedShell.Common.Helpers;
using ManagedShell.Interop;
using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Screen = System.Windows.Forms.Screen;

namespace RetroBar.Controls.Aero
{
    /// <summary>A keyboard-accessible owned window. The taskbar stays up while the calendar is open.</summary>
    internal sealed class AeroCalendarWindow : Window
    {
        internal AeroCalendar Panel { get; }
        private readonly Taskbar _bar;
        private readonly Clock _clock;
        private readonly Viewbox _fit;
        private bool _registered;

        internal AeroCalendarWindow(Taskbar bar, Clock clock, CultureInfo culture)
        {
            _bar = bar;
            _clock = clock;
            Owner = bar;
            Title = DateTime.Now.ToString("D", culture);
            ShowInTaskbar = false;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.Manual;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            SizeToContent = SizeToContent.WidthAndHeight;
            Topmost = true;
            UseLayoutRounding = true;
            Panel = new AeroCalendar(DateTime.Now, culture);
            Panel.AdjustTime += (_, _) =>
            {
                Close();
                ShellHelper.StartProcess("timedate.cpl");
            };
            _fit = new Viewbox { StretchDirection = StretchDirection.DownOnly, Child = Panel };
            Content = _fit;
            SourceInitialized += (_, _) =>
            {
                Position(initial: true);
                _ = new AeroGlass(this, Panel);
            };
            ContentRendered += (_, _) => Position();
            DpiChanged += (_, _) => Position();
            SizeChanged += (_, _) => Position();
            Loaded += (_, _) =>
            {
                if (_registered) return;
                _registered = true;
                bar.AddOpenMenu();
                bar.PreviewMouseDown += OnTaskbarClick;
                bar.LocationChanged += OnBarMoved;
                bar.SizeChanged += OnBarMoved;
                Position();
                if (!IsKeyboardFocusWithin) Focus();
            };
            Closed += (_, _) =>
            {
                if (!_registered) return;
                _registered = false;
                bar.PreviewMouseDown -= OnTaskbarClick;
                bar.LocationChanged -= OnBarMoved;
                bar.SizeChanged -= OnBarMoved;
                bar.RemoveOpenMenu();
            };
            Deactivated += (_, _) =>
            {
                // Allow the same clock's mouse-down to toggle this window off first.
                Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
                {
                    if (IsVisible && !IsActive) Close();
                }));
            };
            PreviewKeyDown += (_, e) =>
            {
                if (e.Key != Key.Escape) return;
                e.Handled = true;
                Close();
            };
        }

        private void OnBarMoved(object? sender, EventArgs e) => Position();

        private void OnTaskbarClick(object sender, MouseButtonEventArgs e)
        {
            if (!_clock.IsMouseOver || e.ChangedButton != MouseButton.Left) Close();
        }

        private void Position(bool initial = false)
        {
            nint hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == 0 || !NativeMethods.GetWindowRect(_bar.Handle, out var bounds)) return;
            var barArea = new Rect(bounds.Left, bounds.Top, bounds.Width, bounds.Height);
            var screen = Screen.FromHandle(_bar.Handle).WorkingArea;
            var work = new Rect(screen.Left, screen.Top, screen.Width, screen.Height);
            var dpi = VisualTreeHelper.GetDpi(_bar);
            double gap = Math.Round(7 * dpi.DpiScaleX);
            var edge = (Dock)_bar.AppBarEdge;
            double width = edge switch
            {
                Dock.Left => work.Right - Math.Max(work.Left, barArea.Right),
                Dock.Right => Math.Min(work.Right, barArea.Left) - work.Left,
                _ => work.Width
            };
            double height = edge switch
            {
                Dock.Top => work.Bottom - Math.Max(work.Top, barArea.Bottom),
                Dock.Bottom => Math.Min(work.Bottom, barArea.Top) - work.Top,
                _ => work.Height
            };
            _fit.MaxWidth = Math.Max(1, (width - 2 * gap) / dpi.DpiScaleX);
            _fit.MaxHeight = Math.Max(1, (height - 2 * gap) / dpi.DpiScaleY);
            Size size;
            if (!initial && NativeMethods.GetWindowRect(hwnd, out var rect) && rect.Width > 0 && rect.Height > 0)
                size = new Size(rect.Width, rect.Height);
            else
            {
                _fit.Measure(new Size(_fit.MaxWidth, _fit.MaxHeight));
                size = new Size(Math.Ceiling(_fit.DesiredSize.Width * dpi.DpiScaleX),
                    Math.Ceiling(_fit.DesiredSize.Height * dpi.DpiScaleY));
            }
            var point = AeroCalendar.Place(edge, barArea, work, size, gap);
            if (_bar.FlowDirection == FlowDirection.RightToLeft && edge is Dock.Bottom or Dock.Top)
                point.X = work.Left + gap;
            // SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE. Positions are physical
            // coordinates even on secondary monitors with negative origins.
            NativeMethods.SetWindowPos(hwnd, IntPtr.Zero, (int)Math.Round(point.X), (int)Math.Round(point.Y), 0, 0, 0x15);
        }
    }
}
