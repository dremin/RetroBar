#nullable enable
using ManagedShell.Interop;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;

namespace RetroBar.Controls.Aero
{
    // WPF owns the layered foreground. Keep the DirectComposition target immediately
    // behind it so the glass cannot intercept input or cover the taskbar controls.
    internal sealed partial class AeroGlassHost : IDisposable
    {
        private readonly List<Layer> _layers = [];
        private readonly List<Layer> _previous = [];
        private LiveBand? _band;
        private nint _handle;
        private Rect _area;
        private AeroPalette? _palette;
        private double _opacity;
        private int _radius;

        internal bool Unavailable { get; private set; }
        internal bool DesktopOnly { get; private set; }

        internal bool TryRender(nint owner, Rect area, AeroPalette palette, double opacity, int radius)
        {
            if (Unavailable) return false;
            try
            {
                // Auto-hide translates the panel within a stationary HWND. Clip the
                // companion to that HWND even when there is an adjacent monitor.
                if (!GetWindowRect(owner, out var bounds) || !IsWindowVisible(owner) || IsIconic(owner))
                    return Hide();
                area.Intersect(bounds.Rect);
                if (area.Width < 1 || area.Height < 1 || !CollectLayers(owner, area)) return Hide();

                if (_band == null)
                {
                    if (!NativeMethods.DwmIsCompositionEnabled()) return Hide();
                    // NOACTIVATE | NOREDIRECTIONBITMAP | TOOLWINDOW | TRANSPARENT, POPUP | DISABLED
                    _handle = CreateWindowEx(0x082000a0, "Static", "", 0x88000000, 0, 0, 1, 1, 0, 0, 0, 0);
                    if (_handle == 0) return false;
                    int enabled = 1;
                    DwmSetWindowAttribute(_handle, 3 /* DWMWA_TRANSITIONS_FORCEDISABLED */, ref enabled, sizeof(int));
                    DwmSetWindowAttribute(_handle, 12 /* DWMWA_EXCLUDED_FROM_PEEK */, ref enabled, sizeof(int));
                    _band = new LiveBand(_handle);
                }
                int width = (int)area.Width, height = (int)area.Height;
                if (radius > 0 && (area.Size != _area.Size || radius != _radius))
                {
                    nint region = CreateRoundRectRgn(0, 0, width + 1, height + 1, radius * 2, radius * 2);
                    if (region == 0) return Hide();
                    if (SetWindowRgn(_handle, region, true) == 0)
                    {
                        DeleteObject(region);
                        return Hide();
                    }
                }
                // DWM refreshes content in place. Commit only on geometry, z-order or color changes.
                if (_area != area || _palette != palette || _opacity != opacity ||
                    !CollectionsMarshal.AsSpan(_previous).SequenceEqual(CollectionsMarshal.AsSpan(_layers)))
                {
                    _band.Update(_handle, area, _layers, palette, opacity);
                    _previous.Clear();
                    _previous.AddRange(_layers);
                    _palette = palette;
                    _opacity = opacity;
                }
                if ((_area != area || GetWindow(owner, 2 /* GW_HWNDNEXT */) != _handle) &&
                    !SetWindowPos(_handle, owner, (int)area.X, (int)area.Y, width, height, 0x50))
                    return Hide();
                _radius = radius;
                _area = area;
                return true;
            }
            catch (Exception e) when (e is ExternalException or InvalidCastException or ArgumentException or
                InvalidOperationException or NotSupportedException or NotImplementedException or UnauthorizedAccessException or
                TypeLoadException or DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
            {
                // A source HWND can disappear between enumeration and the DWM call.
                // Retry transient failures, but wait for a system change for missing APIs.
                Unavailable = _band == null || e is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException;
                return Hide();
            }
        }

        private bool CollectLayers(nint owner, Rect area)
        {
            _layers.Clear();
            nint desktop = GetShellWindow();
            bool below = false;
            var name = new StringBuilder(96);
            bool Add(nint hwnd, Rect bounds, Rect visible)
            {
                if (GetWindowThreadProcessId(hwnd, out uint pid) == 0 ||
                    !GetWindowDisplayAffinity(hwnd, out uint affinity) || affinity != 0) return false;
                _layers.Add(new Layer(hwnd, pid, bounds, visible));
                return true;
            }

            // Walk front to back. The DWM frame excludes transparent resize margins.
            // A wide preview can span many independent windows. Skip covered
            // sources, but never substitute the window behind a protected one.
            bool success = EnumWindows((hwnd, _) =>
            {
                if (hwnd == owner) { below = true; return true; }
                if (!below || hwnd == _handle || hwnd == desktop || !IsWindowVisible(hwnd) || IsIconic(hwnd)
                    || !GetWindowRect(hwnd, out var rect) || !rect.Rect.IntersectsWith(area)) return true;
                if (DwmGetWindowAttribute(hwnd, 14 /* DWMWA_CLOAKED */, out int cloaked, sizeof(int)) == 0 && cloaked != 0)
                    return true;
                if (GetClassNameW(hwnd, name, name.Capacity) != 0 && name.ToString() is "Progman" or "WorkerW") return true;
                var visible = DwmFrameBounds(hwnd, 9, out var frame, 16) == 0 ? frame.Rect : rect.Rect;
                visible.Intersect(rect.Rect);
                visible.Intersect(area);
                if (visible.Width < 1 || visible.Height < 1) return true;
                foreach (var layer in _layers)
                    if (layer.Visible.Contains(visible)) return true;
                return Add(hwnd, rect.Rect, visible);
            }, 0);
            if (!success || !below) return false;
            DesktopOnly = _layers.Count == 0;
            // Project the shell's desktop through exactly the same effect as the windows.
            return desktop != 0 && IsWindowVisible(desktop) && GetWindowRect(desktop, out var screen)
                && screen.Rect.Contains(area) && Add(desktop, screen.Rect, area);
        }

        private bool Hide()
        {
            _band?.Dispose();
            _band = null;
            if (_handle != 0) DestroyWindow(_handle);
            _handle = 0;
            _area = Rect.Empty;
            _previous.Clear();
            return false;
        }

        public void Dispose() => Hide();

        private static void Check(int hr)
        {
            if (hr < 0) throw new COMException("DirectComposition operation failed", hr);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Bounds
        {
            internal int Left, Top, Right, Bottom;
            internal readonly Rect Rect => Right > Left && Bottom > Top
                ? new Rect(Left, Top, Right - Left, Bottom - Top) : Rect.Empty;
        }

        [DllImport("user32.dll", EntryPoint = "CreateWindowExW", CharSet = CharSet.Unicode)]
        private static extern nint CreateWindowEx(uint ex, string cls, string title, uint style, int x, int y,
            int width, int height, nint parent, nint menu, nint instance, nint args);
        [DllImport("user32.dll")] private static extern bool DestroyWindow(nint hwnd);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint hwnd);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(nint hwnd, out Bounds bounds);
        [DllImport("user32.dll")] private static extern bool IsIconic(nint hwnd);
        [DllImport("user32.dll")] private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int width, int height, int flags);
        [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(nint hwnd, int attribute, ref int value, int length);
        [DllImport("user32.dll")] private static extern nint GetShellWindow();
        [DllImport("user32.dll")] private static extern nint GetWindow(nint hwnd, int command);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint hwnd, out uint pid);
        [DllImport("user32.dll")] private static extern bool GetWindowDisplayAffinity(nint hwnd, out uint affinity);
        [DllImport("user32.dll")] private static extern int SetWindowRgn(nint hwnd, nint region, bool redraw);
        [DllImport("gdi32.dll")] private static extern nint CreateRoundRectRgn(int x, int y, int right, int bottom, int w, int h);
        [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint obj);
        private delegate bool Visitor(nint hwnd, nint data);
        [DllImport("user32.dll")] private static extern bool EnumWindows(Visitor callback, nint data);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int GetClassNameW(nint hwnd, StringBuilder text, int length);
        [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint hwnd, int name, out int value, int size);
        [DllImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")]
        private static extern int DwmFrameBounds(nint hwnd, int name, out Bounds value, int size);
    }
}
