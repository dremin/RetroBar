#nullable enable
using Microsoft.Win32;
using RetroBar.Utilities;
using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace RetroBar.Controls.Aero
{
    /// <summary>Window-local background. Does not install a desktop hook or change system settings.</summary>
    internal sealed partial class AeroGlass : IDisposable
    {
        private readonly Window? _window;
        private readonly FrameworkElement _surface;
        private readonly FrameworkElement? _taskBand;
        private readonly Dock? _edge;
        private readonly Brush? _original;
        private readonly DispatcherTimer _timer = new(DispatcherPriority.Background);
        private AeroPalette _palette = new();
        private Brush? _painted;
        private HwndSource? _source;
        private AeroGlassHost? _host;
        private bool _canCompose, _disposed, _refreshQueued, _tracking, _updating;
        private (Rect Area, Rect Display, Rect? Band, bool Mirror, bool Live, int Radius)? _last;

        private nint WindowHandle => _source?.Handle ?? IntPtr.Zero;

        // Both Panel and Border own the Background dependency property.
        // Popup frames have rounded corners and no dock edge.
        internal AeroGlass(Window? window, FrameworkElement surface, Dock? edge = null, FrameworkElement? taskBand = null)
        {
            _window = window;
            _surface = surface;
            _taskBand = taskBand;
            _edge = edge;
            _timer.Tick += OnLayout;
            _original = (Brush?)surface.GetValue(Panel.BackgroundProperty);
            if (window != null)
            {
                window.SourceInitialized += OnSource;
                window.LocationChanged += OnLayout;
                window.DpiChanged += OnLayout;
                window.Closed += OnClosed;
            }
            surface.SizeChanged += OnLayout;
            if (taskBand != null) taskBand.SizeChanged += OnLayout;
            surface.Loaded += OnLayout;
            surface.IsVisibleChanged += OnVisibility;
            OnSource(null, EventArgs.Empty);
            Settings.Instance.PropertyChanged += OnPaletteChanged;
        }

        private void OnSource(object? sender, EventArgs e)
        {
            // A ContextMenu lives in its own Popup HWND, separate from the taskbar.
            if (_source == null)
            {
                if (_window == null) _source = PresentationSource.FromVisual(_surface) as HwndSource;
                else
                {
                    var hwnd = new WindowInteropHelper(_window).Handle;
                    if (hwnd != IntPtr.Zero) _source = HwndSource.FromHwnd(hwnd);
                }
                _source?.AddHook(Observe);
            }
            RefreshPalette();
        }

        private nint Observe(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
        {
            if (_disposed || _refreshQueued) return 0;
            if (message == 0x0047) Update(); // WM_WINDOWPOSCHANGED
            // Rebuild after settings, display, theme or DWM composition changes.
            if (message is 0x001A or 0x007E or 0x031A or 0x031E)
            {
                _refreshQueued = true;
                _surface.Dispatcher.BeginInvoke(new Action(() =>
                {
                    _refreshQueued = false;
                    if (_disposed) return;
                    ResetHost();
                    RefreshPalette();
                }));
            }
            return 0;
        }

        private void OnPaletteChanged(object? sender, PropertyChangedEventArgs args)
        {
            if (args.PropertyName is not (nameof(Settings.AeroColorizationColor) or nameof(Settings.AeroTransparent))) return;
            if (_surface.Dispatcher.CheckAccess()) RefreshPalette();
            else _surface.Dispatcher.BeginInvoke(new Action(RefreshPalette));
        }

        private void RefreshPalette()
        {
            if (_disposed) return;
            _palette = AeroPalette.Current;
            _canCompose = _palette.UseTransparency && (_window?.AllowsTransparency ?? _source?.UsesPerPixelOpacity == true);
            _last = null;
            if (!_canCompose) ResetHost();
            Update();
        }

        private void ResetHost()
        {
            _timer.Stop();
            _host?.Dispose();
            _host = null;
        }

        private void OnLayout(object? sender, EventArgs args) => Update();
        private void OnVisibility(object sender, DependencyPropertyChangedEventArgs args) => Update();

        internal void Update()
        {
            if (_disposed || _updating) return;
            // WM_WINDOWPOSCHANGED can precede the layout that removes the
            // preview's animation margins. Mixing the new HWND with stale
            // offsets would clip the entire glass surface and destroy its host.
            if (_host != null && !_edge.HasValue && _surface.IsVisible && _surface.Opacity > 0 &&
                (!_surface.IsMeasureValid || !_surface.IsArrangeValid)) return;
            _updating = true;
            try
            {
                if (WindowHandle == 0 || !_surface.IsVisible || _surface.Opacity == 0 ||
                    _surface.ActualWidth < 1 || _surface.ActualHeight < 1 || PresentationSource.FromVisual(_surface) == null)
                {
                    ResetHost();
                    return;
                }
                Point origin = _surface.PointToScreen(new Point());
                Point end = _surface.PointToScreen(new Point(_surface.ActualWidth, _surface.ActualHeight));
                bool mirror = end.X < origin.X;
                var strip = new Rect(new Point(Math.Round(origin.X), Math.Round(origin.Y)),
                    new Point(Math.Round(end.X), Math.Round(end.Y)));
                var area = new Rect(strip.Size);
                var display = DisplayBounds(WindowHandle);
                if (display.IsEmpty) display = strip;
                display.Offset(-strip.X, -strip.Y);
                Rect? band = null;
                if (_taskBand is { IsArrangeValid: true } && _taskBand.IsDescendantOf(_surface))
                {
                    var bounds = new Rect(_taskBand.PointToScreen(new Point()),
                        _taskBand.PointToScreen(new Point(_taskBand.ActualWidth, _taskBand.ActualHeight)));
                    bounds.Offset(-strip.X, -strip.Y);
                    band = bounds;
                }

                int radius = 0;
                if (!_edge.HasValue)
                {
                    double logical = _surface is Border border ? border.CornerRadius.TopLeft : 5;
                    radius = (int)Math.Round(logical * area.Width / _surface.ActualWidth);
                }
                bool live = false;
                if (_canCompose)
                {
                    _host ??= new AeroGlassHost();
                    live = _host.TryRender(WindowHandle, strip, _palette, _surface.Opacity, radius);
                    _timer.Interval = TimeSpan.FromMilliseconds(!live ? 500 : _host.DesktopOnly ? 150 : 50);
                    _timer.IsEnabled = !_host.Unavailable && !_tracking;
                }
                var state = (area, display, band, mirror, live, radius);
                if (_last == state) return;
                _last = state;
                _painted = SystemParameters.HighContrast ? SystemColors.WindowBrush :
                    Paint(area, display, _edge, _palette, live, mirror: mirror, taskBand: band, radius: radius);
                _surface.SetCurrentValue(Panel.BackgroundProperty, _painted);
            }
            finally { _updating = false; }
        }

        internal void TrackAutoHide(bool animating)
        {
            if (_tracking) CompositionTarget.Rendering -= OnLayout;
            _tracking = animating && !_disposed;
            if (_tracking) CompositionTarget.Rendering += OnLayout;
            Update();
        }

        private void OnClosed(object? sender, EventArgs e) => Dispose();

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Settings.Instance.PropertyChanged -= OnPaletteChanged;
            TrackAutoHide(false);
            ResetHost();
            if (_window != null)
            {
                _window.SourceInitialized -= OnSource;
                _window.LocationChanged -= OnLayout;
                _window.DpiChanged -= OnLayout;
                _window.Closed -= OnClosed;
            }
            _surface.SizeChanged -= OnLayout;
            if (_taskBand != null) _taskBand.SizeChanged -= OnLayout;
            _surface.Loaded -= OnLayout;
            _surface.IsVisibleChanged -= OnVisibility;
            if (_source is { IsDisposed: false }) _source.RemoveHook(Observe);
            if (ReferenceEquals(_painted, _surface.GetValue(Panel.BackgroundProperty)))
                _surface.SetCurrentValue(Panel.BackgroundProperty, _original);
        }

        internal static Rect DisplayBounds(nint hwnd)
        {
            var screen = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
            return GetMonitorInfo(MonitorFromWindow(hwnd, 2), ref screen)
                ? new Rect(screen.Left, screen.Top, screen.Right - screen.Left, screen.Bottom - screen.Top)
                : Rect.Empty;
        }

        internal static bool TransparencyAllowed()
        {
            if (SystemParameters.HighContrast || !OperatingSystem.IsWindowsVersionAtLeast(10)) return false;
            try
            {
                return Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                    "EnableTransparency", 1) is not 0;
            }
            catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or System.IO.IOException)
            {
                return false;
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MonitorInfo
        {
            internal int Size, Left, Top, Right, Bottom, WorkLeft, WorkTop, WorkRight, WorkBottom, Flags;
        }

        [DllImport("user32.dll")]
        private static extern nint MonitorFromWindow(nint hwnd, uint flags);

        [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
        private static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);
    }
}
