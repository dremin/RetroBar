#nullable enable
using ManagedShell;
using ManagedShell.Common.Helpers;
using ManagedShell.Interop;
using ManagedShell.WindowsTasks;
using RetroBar.Utilities;
using RetroBar.Utilities.Superbar;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;

namespace RetroBar.Controls.Superbar
{
    /// <summary>One adapter per monitor. ManagedShell retains ownership of the task windows.</summary>
    internal sealed class SuperbarTaskAdapter : IDisposable
    {
        public SuperbarTaskStrip Strip { get; }
        private nint _peekTarget;

        private readonly Taskbar _host;
        private readonly ObservableCollection<ApplicationWindow> _windows;
        private readonly Dictionary<nint, Subscription> _tracked = new();
        private long _overlaySequence;
        private int _queued;
        private volatile bool _disposed;

        internal SuperbarTaskAdapter(Taskbar host, ShellManager shell)
        {
            _host = host;
            Strip = new SuperbarTaskStrip
            {
                Peek = PeekWindow,
                ThumbnailButtons = ((App)System.Windows.Application.Current).Toolbars.Get
            };
            try
            {
                Strip.LastActiveClick = Microsoft.Win32.Registry.GetValue(
                    @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced",
                    "LastActiveClick", 0) is int value && value != 0;
            }
            catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or System.IO.IOException) { }
            // TasksService.Windows is internal. Its public view exposes the same unfiltered collection,
            // including items that might become visible after a ShowInTaskbar or HMonitor change.
            _windows = (ObservableCollection<ApplicationWindow>)shell.Tasks.GroupedWindows.SourceCollection;
            _windows.CollectionChanged += CollectionChanged;
            Settings.Instance.PropertyChanged += SettingsChanged;
            host.hotkeyManager.TaskbarHotkeyPressed += HotkeyPressed;
            host.LocationChanged += LocationChanged;
            Refresh();
        }

        private void CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e) => Schedule();
        private void LocationChanged(object? sender, EventArgs e) => Schedule();

        private void PeekWindow(nint target)
        {
            if (_peekTarget == target) return;
            if (target != 0 && (_disposed || !_tracked.ContainsKey(target))) return;
            try
            {
                WindowHelper.PeekWindow(target != 0, target == 0 ? _peekTarget : target, _host.Handle);
                _peekTarget = target;
            }
            catch (Exception e) when (e is EntryPointNotFoundException or DllNotFoundException) { }
        }

        private void SettingsChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName is nameof(Settings.CurrentMultiMonMode) or nameof(Settings.CurrentMultiMon)
                or nameof(Settings.ShowTaskBadges) or nameof(Settings.ShowSuperbarThumbnails) or nameof(Settings.Edge)
                or nameof(Settings.SuperbarSmallIcons) or nameof(Settings.SuperbarCombineMode) or nameof(Settings.TaskbarScale)
                or nameof(Settings.SuperbarSlideButtons) or nameof(Settings.TaskMiddleClickAction)
                or nameof(Settings.TaskWheelAction) or nameof(Settings.ShowEndTaskButton))
                Schedule();
        }

        private void HotkeyPressed(object? sender, HotkeyManager.TaskbarHotkeyEventArgs e)
        {
            if (_host.Screen.Primary && Settings.Instance.CurrentWinNumHotkeysAction == WinNumHotkeysOption.SwitchTasks)
                Strip.InvokeIndex(e.index, e.isShiftPressed, e.isControlPressed);
        }

        private void EndTask(WindowSnapshot target)
        {
            if (_disposed || !Settings.Instance.ShowEndTaskButton || target.ProcessId == 0 ||
                target.ProcessId == Environment.ProcessId || !_tracked.TryGetValue(target.Handle, out var entry) ||
                entry.Window.ProcId != target.ProcessId || !_host.ShowsTask(entry.Window)) return;
            if (GetWindowThreadProcessId(target.Handle, out var livePid) == 0 || livePid != target.ProcessId) return;
            TaskButton.ForceEndTask(entry.Window);
        }

        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint hwnd, out uint processId);

        private void Schedule()
        {
            // Icon notifications can come from a worker thread. Merge bursts into one UI pass.
            if (!_disposed && Interlocked.Exchange(ref _queued, 1) == 0)
                _host.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(Refresh));
        }

        private void Refresh()
        {
            Interlocked.Exchange(ref _queued, 0);
            if (_disposed) return;
            var settings = Settings.Instance;
            Strip.HoverEnabled = settings.ShowSuperbarThumbnails;
            Strip.SmallIcons = settings.SuperbarSmallIcons;
            Strip.CombineMode = (SuperbarCombineMode)settings.SuperbarCombineMode;
            Strip.TaskScale = settings.TaskbarScale;
            Strip.SlideButtons = settings.SuperbarSlideButtons;
            Strip.MiddleAction = (SuperbarMiddleAction)settings.TaskMiddleClickAction;
            Strip.WheelSwitch = settings.TaskWheelAction == TaskWheelActionOption.ShowHideWindow;
            Strip.EndTaskRequested = settings.ShowEndTaskButton ? EndTask : null;
            bool vertical = _host.Orientation == Orientation.Vertical;
            if (Strip.Vertical != vertical) Strip.Vertical = vertical;

            var visible = new List<WindowSnapshot>();
            var seen = new HashSet<nint>();
            foreach (var window in _windows.ToArray())
            {
                if (window.Handle == IntPtr.Zero || !seen.Add(window.Handle)) continue;
                // An HWND can be reused between coalesced remove/add events or a shell restart.
                if (!_tracked.TryGetValue(window.Handle, out var entry) || !ReferenceEquals(window, entry.Window))
                {
                    entry?.Dispose();
                    _tracked[window.Handle] = entry = new Subscription(this, window);
                }
                if (_host.ShowsTask(window) && window.ProcId != Environment.ProcessId)
                    visible.Add(entry.Snapshot());
            }
            foreach (var handle in _tracked.Keys.Where(h => !seen.Contains(h)).ToArray())
            {
                _tracked[handle].Dispose();
                _tracked.Remove(handle);
            }
            Strip.SetWindows(visible, Appearance);
        }

        private TaskAppearance? Appearance(TaskGroup group)
        {
            if (group.Windows.Count == 0) return null;
            ImageSource? image = null, overlay = null;
            bool flashing = false;
            long newest = -1;
            int priority = 0, value = 0;
            var state = TaskbarItemProgressState.None;
            foreach (var snapshot in group.Windows)
            {
                if (!_tracked.TryGetValue(snapshot.Handle, out var entry)) continue;
                var window = entry.Window;
                flashing |= window.State == ApplicationWindow.WindowState.Flashing;
                if ((image == null || snapshot.IsActive) && window.Icon is { } icon && icon.CheckAccess())
                    image = icon;
                // Keep older overlays on their respective windows so removal reveals the previous one.
                var stamp = Interlocked.Read(ref entry.OverlayStamp);
                if (Settings.Instance.ShowTaskBadges && stamp > newest &&
                    window.OverlayIcon is { } badge && badge.CheckAccess())
                {
                    overlay = badge;
                    newest = stamp;
                }

                var (rank, candidate) = window.ProgressState switch
                {
                    NativeMethods.TBPFLAG.TBPF_ERROR => (4, TaskbarItemProgressState.Error),
                    NativeMethods.TBPFLAG.TBPF_PAUSED => (3, TaskbarItemProgressState.Paused),
                    NativeMethods.TBPFLAG.TBPF_NORMAL => (2, TaskbarItemProgressState.Normal),
                    NativeMethods.TBPFLAG.TBPF_INDETERMINATE => (1, TaskbarItemProgressState.Indeterminate),
                    _ => (0, TaskbarItemProgressState.None)
                };
                int raw = rank == 1 ? 0 : window.ProgressValue;
                if (rank == 0 || raw is < 0 or >= 65535) continue;
                if (rank > priority || (rank == priority && raw < value))
                    (priority, state, value) = (rank, candidate, raw);
            }
            double? progress = priority == 0 ? null : Math.Max(0, value - 1) / 65534.0;
            return new TaskAppearance(image, overlay, flashing, progress, state);
        }

        private sealed class Subscription : IDisposable
        {
            private readonly SuperbarTaskAdapter _owner;
            internal readonly ApplicationWindow Window;
            internal long OverlayStamp;
            private string? _appId;
            private bool _readIdentity = true;

            internal Subscription(SuperbarTaskAdapter owner, ApplicationWindow window)
            {
                _owner = owner;
                Window = window;
                if (window.OverlayIcon != null) OverlayStamp = Interlocked.Increment(ref owner._overlaySequence);
                window.PropertyChanged += Changed;
                window.GetButtonRect += GetButtonRect;
            }

            private void Changed(object? sender, PropertyChangedEventArgs e)
            {
                if (e.PropertyName == nameof(Window.OverlayIcon))
                    Interlocked.Exchange(ref OverlayStamp, Interlocked.Increment(ref _owner._overlaySequence));
                if (e.PropertyName is nameof(Window.AppUserModelID) or nameof(Window.ShowInTaskbar) or nameof(Window.State))
                    _readIdentity = true;
                _owner.Schedule();
            }

            internal WindowSnapshot Snapshot()
            {
                if (_readIdentity)
                {
                    _readIdentity = false;
                    try
                    {
                        var id = Window.AppUserModelID;
                        if (string.IsNullOrWhiteSpace(id)) id = ShellHelper.GetAppUserModelIdForHandle(Window.Handle);
                        _appId = string.IsNullOrWhiteSpace(id) ? null : id;
                    }
                    catch (COMException) { _appId = null; }
                }
                var path = Window.IsUWP || string.IsNullOrWhiteSpace(Window.WinFileName) ? null : Window.WinFileName;
                return new WindowSnapshot(Window.Handle, Window.Title, _appId, path,
                    Window.State == ApplicationWindow.WindowState.Active, Window.ProcId ?? 0);
            }

            private void GetButtonRect(ref NativeMethods.ShortRect rect)
            {
                // When a button is duplicated on several screens, only the primary supplies its target.
                if (_owner._disposed || !_owner._host.Dispatcher.CheckAccess() ||
                    (!_owner._host.Screen.Primary && Settings.Instance.CurrentMultiMonMode != MultiMonOption.SameAsWindow) ||
                    !_owner._host.ShowsTask(Window) || _owner.Strip.GetScreenRect(Window.Handle) is not { } bounds)
                    return;
                static short Pixel(double n) => (short)Math.Clamp(Math.Round(n), short.MinValue, short.MaxValue);
                rect = new NativeMethods.ShortRect(Pixel(bounds.Left), Pixel(bounds.Top), Pixel(bounds.Right), Pixel(bounds.Bottom));
            }

            public void Dispose()
            {
                Window.PropertyChanged -= Changed;
                Window.GetButtonRect -= GetButtonRect;
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            PeekWindow(0);
            _windows.CollectionChanged -= CollectionChanged;
            Settings.Instance.PropertyChanged -= SettingsChanged;
            _host.hotkeyManager.TaskbarHotkeyPressed -= HotkeyPressed;
            _host.LocationChanged -= LocationChanged;
            foreach (var item in _tracked.Values) item.Dispose();
            _tracked.Clear();
        }
    }
}
