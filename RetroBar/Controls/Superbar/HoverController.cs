#nullable enable
using Microsoft.Win32;
using RetroBar.Utilities.Superbar;
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;

namespace RetroBar.Controls.Superbar
{
    /// <summary>Owns the hover delays and at most one interactive picker for one task strip.</summary>
    internal sealed class HoverController : IDisposable
    {
        private readonly Window _owner;
        private readonly List<WeakReference<TaskTile>> _tiles = new();
        private readonly DispatcherTimer _reveal = new();
        private readonly DispatcherTimer _watch = new() { Interval = TimeSpan.FromMilliseconds(75) };
        private readonly GroupSwitch _groupSwitch = new();
        private long? _leftAt;
        private readonly int _hoverDelay = ReadSetting("ExtendedUIHoverTime", 0);
        private readonly int _liveDelay = ReadSetting("ThumbnailLivePreviewHoverTime", 250);
        private TaskTile? _pending;
        private TaskTile? _current;
        private WindowPicker? _popup;
        private WindowPicker? _retiring;
        private bool _keyboardPicker;
        private Action<nint>? _peek;
        private Point _origin;
        private bool _disposed;
        private bool _enabled = true;

        internal bool IsOpen => _popup != null;
        internal Action? OpenChanged { get; init; }
        internal Action<TaskTile, WindowSnapshot>? WindowMenu { get; init; }
        internal void ShowDuringDrag(TaskTile tile) => Present(tile, passive: true);
        internal void EndDrag() => BeginLeave();
        internal Action<nint>? Peek
        {
            get => _peek;
            set
            {
                if (_peek == value) return;
                if (_popup != null) _popup.Peek = value;
                _peek = value;
            }
        }
        internal bool Enabled
        {
            get => _enabled;
            set
            {
                if (_enabled == value) return;
                _enabled = value;
                CancelReveal();
                if (!_enabled && _popup is { ShowActivated: false }) Dismiss();
                else _popup?.SetPreviewMode(_enabled, Peek);
            }
        }

        internal HoverController(Window owner)
        {
            _owner = owner;
            _reveal.Tick += Reveal;
            _watch.Tick += CheckPointer;
            owner.Closed += OwnerClosed;
            owner.PreviewKeyDown += OwnerKeyDown;
            owner.LocationChanged += OwnerMoved;
            owner.StateChanged += OwnerMoved;
        }

        internal void Attach(TaskTile tile)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(HoverController));
            _tiles.RemoveAll(weak => !weak.TryGetTarget(out _));
            if (_tiles.Exists(weak => weak.TryGetTarget(out var t) && t == tile)) return;
            _tiles.Add(new(tile));
            tile.MouseEnter += Enter;
            tile.MouseMove += Move;
            tile.MouseLeave += Leave;
            tile.AddHandler(Mouse.PreviewMouseDownEvent, new MouseButtonEventHandler(Press), handledEventsToo: true);
            tile.Unloaded += Unloaded;
            tile.ToolTipOpening += SuppressToolTip;
        }

        private void SuppressToolTip(object sender, ToolTipEventArgs e)
        {
            if (Enabled && ((TaskTile)sender).Group.Windows.Count != 0) e.Handled = true;
        }

        internal static int ReadSetting(string name, int fallback, string section = "Advanced")
        {
            try
            {
                var value = Registry.GetValue(
                    @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\" + section,
                    name, null);
                if (value is int milliseconds)
                    return milliseconds < 0 ? int.MaxValue : milliseconds;
            }
            catch (Exception ex) when (ex is SecurityException or IOException or UnauthorizedAccessException) { }
            return fallback;
        }

        // Timer 4 belongs to the currently displayed group. Crossing B on the way
        // from A to C changes the target, without granting C a new 200 ms delay.
        internal sealed class GroupSwitch
        {
            private long? _deadline;

            internal TimeSpan? Delay(bool activated, bool returning, long now)
            {
                if (activated || returning)
                {
                    Reset();
                    return null;
                }
                _deadline ??= now + 200;
                return TimeSpan.FromMilliseconds(Math.Max(0, _deadline.Value - now));
            }

            internal void Reset() => _deadline = null;
        }

        private void Enter(object sender, MouseEventArgs e)
        {
            var tile = (TaskTile)sender;
            _popup?.ClearPeek();
            if (!Enabled || tile.Group.Windows.Count == 0 || e.LeftButton == MouseButtonState.Pressed ||
                e.MiddleButton == MouseButtonState.Pressed || e.RightButton == MouseButtonState.Pressed)
            {
                CancelReveal();
                return;
            }
            _leftAt = null;
            _reveal.Stop();
            if (_popup is { IsFading: false })
            {
                var delay = _groupSwitch.Delay(_popup.ShowActivated, _current == tile, Environment.TickCount64);
                if (delay == null)
                {
                    CancelReveal();
                    return;
                }
                _reveal.Interval = delay.Value;
            }
            else
            {
                _groupSwitch.Reset();
                _reveal.Interval = _hoverDelay == 0 ? SystemParameters.MouseHoverTime : TimeSpan.FromMilliseconds(_hoverDelay);
            }
            _pending = tile;
            _origin = e.GetPosition(tile);
            _reveal.Start();
        }

        private void Move(object sender, MouseEventArgs e)
        {
            if (sender != _pending || _popup != null) return;
            var point = e.GetPosition(_pending);
            if (Math.Abs(point.X - _origin.X) * 2 < SystemParameters.MouseHoverWidth &&
                Math.Abs(point.Y - _origin.Y) * 2 < SystemParameters.MouseHoverHeight) return;
            _origin = point;
            _reveal.Stop();
            _reveal.Start();
        }

        private void Leave(object sender, MouseEventArgs e)
        {
            if (sender == _pending)
            {
                if (_popup is { ShowActivated: false, IsFading: false }) _pending = null;
                else CancelReveal();
            }
            BeginLeave();
        }

        private void Press(object sender, MouseButtonEventArgs e)
        {
            CancelReveal();
            if (_current != sender) Dismiss();
            else _popup?.ClearPeek();
        }

        private void PopupLeft(object? sender, EventArgs e)
        {
            if (_popup == sender) BeginLeave();
        }

        private void Unloaded(object sender, RoutedEventArgs e)
        {
            if (sender == _pending || sender == _current) Dismiss();
        }

        private void CancelReveal()
        {
            _reveal.Stop();
            _groupSwitch.Reset();
            _pending = null;
        }

        private void Reveal(object? sender, EventArgs e)
        {
            var tile = _pending;
            CancelReveal();
            if (tile != null && PointerOver(tile) && Mouse.Captured == null &&
                Mouse.LeftButton == MouseButtonState.Released && Mouse.MiddleButton == MouseButtonState.Released &&
                Mouse.RightButton == MouseButtonState.Released)
                Present(tile, passive: true);
            else BeginLeave();
        }

        private void BeginLeave()
        {
            if (_popup is not { ShowActivated: false } || _pending != null) return;
            _leftAt ??= Environment.TickCount64;
            _watch.Start();
        }

        // A fast crossing between two HWNDs can lose MouseLeave or leave WPF's
        // IsMouseOver cached. Verify the actual hit HWND while the picker is up.
        internal static bool PointerOver(TaskTile tile)
        {
            if (!tile.IsVisible || !tile.IsHitTestVisible ||
                PresentationSource.FromVisual(tile) is not HwndSource { IsDisposed: false } source ||
                !GetCursorPos(out var cursor) || WindowFromPoint(cursor) != source.Handle) return false;
            return new Rect(tile.RenderSize).Contains(tile.PointFromScreen(new Point(cursor.X, cursor.Y)));
        }

        [StructLayout(LayoutKind.Sequential)] private struct CursorPoint { public int X, Y; }
        [DllImport("user32.dll")] private static extern bool GetCursorPos(out CursorPoint point);
        [DllImport("user32.dll")] private static extern nint WindowFromPoint(CursorPoint point);

        private void CheckPointer(object? sender, EventArgs e)
        {
            if (_popup is not { ShowActivated: false, IsFading: false })
            {
                _watch.Stop();
                return;
            }
            if (_pending != null || _popup.PointerInside || _current != null && PointerOver(_current))
            {
                _leftAt = null;
                return;
            }
            long now = Environment.TickCount64;
            _leftAt ??= now;
            if (now - _leftAt.Value >= 300) Dismiss();
        }

        internal void Open(TaskTile tile, bool viaHotkey = false)
        {
            if (_current == tile && _popup is { ShowActivated: true, IsFading: false })
            {
                if (!viaHotkey) Dismiss();
                else
                {
                    _keyboardPicker = true;
                    _popup.BeginKeyboardSelection();
                }
            }
            else Present(tile, passive: false, viaHotkey: viaHotkey);
        }

        internal bool HasKeyboardPicker(TaskTile tile) =>
            _keyboardPicker && _current == tile && _popup is { ShowActivated: true, IsFading: false };

        internal bool Navigate(TaskTile tile, bool backwards) =>
            HasKeyboardPicker(tile) && _popup?.Navigate(backwards) == true;

        private void Present(TaskTile tile, bool passive, bool viaHotkey = false)
        {
            CancelReveal();
            _leftAt = null;
            if (_disposed || !_owner.IsVisible || !tile.IsVisible || !tile.IsHitTestVisible || tile.Group.Windows.Count == 0)
            {
                Dismiss();
                return;
            }
            if (_current == tile && _popup is { IsFading: false } && (passive || _popup.ShowActivated)) return;
            if (passive && _popup is { IsFading: false, ShowActivated: false } existing &&
                existing.ChangeGroup(tile, tile.Group.Windows))
            {
                _current = tile;
                existing.WindowMenu = target => WindowMenu?.Invoke(tile, target);
                _watch.Start();
                return;
            }
            Dismiss();
            _current = tile;
            _keyboardPicker = viaHotkey;
            var opening = _popup = new WindowPicker(_owner, tile, tile.Group.Windows, passive, _liveDelay, previewsEnabled: Enabled)
            {
                Peek = Peek,
                WindowMenu = target => WindowMenu?.Invoke(tile, target)
            };
            _popup.MouseEnter += PopupEnter;
            _popup.PointerLeft += PopupLeft;
            _popup.Closed += PopupClosed;
            // Click and keyboard popups close through selection, toggle, Escape or deactivation.
            if (passive) _watch.Start();
            OpenChanged?.Invoke();
            // The host can move or rebuild the strip when notified that auto-hide
            // should be suspended. Never show a different or already retired picker.
            if (_popup == opening && !opening.IsFading)
            {
                if (tile.IsVisible && tile.IsHitTestVisible && _owner.IsVisible) opening.Show();
                else opening.Close();
            }
        }

        private void PopupEnter(object sender, MouseEventArgs e)
        {
            CancelReveal();
            _leftAt = null;
            if (_popup is { ShowActivated: false }) _watch.Start();
        }

        private void PopupClosed(object? sender, EventArgs e)
        {
            if (sender != _popup) return;
            CancelReveal();
            _watch.Stop();
            _current = null;
            _keyboardPicker = false;
            _popup = null;
            OpenChanged?.Invoke();
        }

        private void Retired(object? sender, EventArgs e)
        {
            if (sender == _retiring) _retiring = null;
        }

        internal bool DismissIfOpen()
        {
            bool open = _popup != null;
            Dismiss();
            return open;
        }

        internal void Dismiss()
        {
            CancelReveal();
            _watch.Stop();
            _leftAt = null;
            var previous = _popup;
            if (previous == null) return;
            _current = null;
            _keyboardPicker = false;
            _popup = null;
            previous.MouseEnter -= PopupEnter;
            previous.PointerLeft -= PopupLeft;
            previous.Closed -= PopupClosed;
            OpenChanged?.Invoke();
            if (_disposed || !previous.IsVisible) previous.Close();
            else
            {
                _retiring?.Close();
                _retiring = previous;
                _retiring.Closed += Retired;
                _retiring.FadeOut();
            }
        }

        private void OwnerKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape && DismissIfOpen()) e.Handled = true;
        }

        private void OwnerClosed(object? sender, EventArgs e) => Dispose();
        private void OwnerMoved(object? sender, EventArgs e) => Dismiss();

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Dismiss();
            _retiring?.Close();
            _peek = null;
            _owner.Closed -= OwnerClosed;
            _owner.PreviewKeyDown -= OwnerKeyDown;
            _owner.LocationChanged -= OwnerMoved;
            _owner.StateChanged -= OwnerMoved;
            foreach (var weak in _tiles)
            {
                if (!weak.TryGetTarget(out var tile)) continue;
                tile.MouseEnter -= Enter;
                tile.MouseMove -= Move;
                tile.MouseLeave -= Leave;
                tile.PreviewMouseDown -= Press;
                tile.Unloaded -= Unloaded;
                tile.ToolTipOpening -= SuppressToolTip;
            }
            _tiles.Clear();
        }
    }
}
