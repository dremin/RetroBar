using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using ManagedShell.AppBar;
using static ManagedShell.Interop.NativeMethods;
using Rect = ManagedShell.Interop.NativeMethods.Rect;
using Screen = System.Windows.Forms.Screen;
using Win32Point = ManagedShell.Interop.NativeMethods.POINT;

namespace RetroBar.Utilities
{
    internal static class ClassicVolumeFlyout
    {
        private static IntPtr _window;
        private static uint _processId;
        private static bool _opening;
        private static bool _activated;
        private static Rect _icon;
        private static Rect _taskbar;
        private static AppBarEdge _edge;
        private static TaskCompletionSource<bool> _shown;

        private const uint WM_CLOSE = 0x0010;

        // These two WinEvent identifiers are not exposed by ManagedShell.Interop.NativeMethods.
        private const uint EVENT_OBJECT_DESTROY = 0x8001;
        private const uint EVENT_SYSTEM_FOREGROUND = 0x0003;

        private delegate void WinEventProc(IntPtr hook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint thread, uint time);

        [DllImport("user32.dll")]
        private static extern IntPtr SetWinEventHook(uint eventMin, uint eventMax, IntPtr module, WinEventProc proc, uint processId, uint threadId, uint flags);

        [DllImport("user32.dll")]
        private static extern bool UnhookWinEvent(IntPtr hook);

        // Kept in a field so the delegate is not collected while the hooks are installed.
        private static readonly WinEventProc EventProc = OnWinEvent;
        private static IntPtr _destroyShowHook;
        private static IntPtr _locationHook;
        private static IntPtr _foregroundHook;

        static ClassicVolumeFlyout()
        {
            Application.Current.Exit += (_, _) => Close();
            Settings.Instance.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(Settings.UseClassicVolumeFlyout) && !Settings.Instance.UseClassicVolumeFlyout) Close();
            };
        }

        internal static async Task<bool> ToggleAsync(Rect icon, Rect taskbar, AppBarEdge edge)
        {
            if (_opening) return true;
            if (IsOwnedWindow())
            {
                Close();
                return true;
            }

            StopWatching();
            _opening = true;
            Process process = null;
            try
            {
                // Match the native launch convention: MAKELONG(cursor.x, cursor.y), as a DWORD.
                if (!GetCursorPos(out Win32Point cursor)) return false;
                uint coordinates = unchecked(((uint)cursor.y & 0xffff) << 16 | ((uint)cursor.x & 0xffff));
                process = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "sndvol.exe"), "-f " + coordinates)
                {
                    UseShellExecute = false
                });
                if (process == null) return false;

                _processId = (uint)process.Id;
                _icon = icon;
                _taskbar = taskbar;
                _edge = edge;
                _shown = new TaskCompletionSource<bool>();

                // Use two narrow hooks instead of one wide range so we only receive the
                // events we actually handle (DESTROY, SHOW, and LOCATIONCHANGE).
                // Out-of-context events are delivered through this thread's message loop.
                _destroyShowHook = SetWinEventHook(EVENT_OBJECT_DESTROY, (uint)EVENT_OBJECT_SHOW, IntPtr.Zero,
                    EventProc, _processId, 0, (uint)WINEVENT_OUTOFCONTEXT);
                _locationHook = SetWinEventHook((uint)EVENT_OBJECT_LOCATIONCHANGE, (uint)EVENT_OBJECT_LOCATIONCHANGE, IntPtr.Zero,
                    EventProc, _processId, 0, (uint)WINEVENT_OUTOFCONTEXT);
                if (_destroyShowHook == IntPtr.Zero || _locationHook == IntPtr.Zero)
                {
                    StopWatching();
                    return false;
                }

                // The window may already be visible if sndvol was faster than the hook.
                IntPtr existing = FindSliderWindow(_processId);
                if (existing != IntPtr.Zero) Attach(existing);

                // Upper bound only: gives up if sndvol never shows its dialog.
                await Task.WhenAny(_shown.Task, Task.Delay(5000));

                if (!IsOwnedWindow())
                {
                    StopWatching();
                    return false;
                }

                // Install the foreground hook before changing focus so we don't miss the event.
                _foregroundHook = SetWinEventHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND, IntPtr.Zero,
                    EventProc, 0, 0, (uint)WINEVENT_OUTOFCONTEXT);
                SetForegroundWindow(_window);
                _activated = GetForegroundWindow() == _window;
                return true;
            }
            catch (Win32Exception)
            {
                return false;
            }
            catch (InvalidOperationException)
            {
                return false;
            }
            finally
            {
                process?.Dispose();
                _opening = false;
            }
        }

        private static void OnWinEvent(IntPtr hook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
        {
            if (eventType == EVENT_SYSTEM_FOREGROUND)
            {
                GetWindowThreadProcessId(hwnd, out uint foregroundProcessId);
                if (foregroundProcessId == _processId) _activated = true;
                else if (_activated) Close();
                return;
            }

            // Only events about a window itself, not its child objects.
            if (idObject != 0 || idChild != 0 || hwnd == IntPtr.Zero) return;

            if (eventType == EVENT_OBJECT_SHOW && _window == IntPtr.Zero && IsSliderWindow(hwnd))
            {
                Attach(hwnd);
            }
            else if (eventType == EVENT_OBJECT_LOCATIONCHANGE && hwnd == _window)
            {
                // sndvol can finish its layout after the window is shown.
                Position(_icon, _taskbar, _edge);
            }
            else if (eventType == EVENT_OBJECT_DESTROY && hwnd == _window)
            {
                StopWatching();
            }
        }

        private static void Attach(IntPtr window)
        {
            _window = window;
            Position(_icon, _taskbar, _edge);
            _shown?.TrySetResult(true);
        }

        private static bool IsSliderWindow(IntPtr window)
        {
            if (!IsWindowVisible(window)) return false;
            var className = new System.Text.StringBuilder(256);
            GetClassName(window, className, className.Capacity);
            return className.ToString() == "#32770"
                && GetWindowRect(window, out Rect rect) && rect.Right > rect.Left && rect.Bottom > rect.Top;
        }

        private static IntPtr FindSliderWindow(uint processId)
        {
            IntPtr slider = IntPtr.Zero;
            EnumWindows((IntPtr window, int lParam) =>
            {
                GetWindowThreadProcessId(window, out uint ownerId);
                if (ownerId != processId || !IsSliderWindow(window)) return true;
                slider = window;
                return false;
            }, 0);
            return slider;
        }

        private static void Position(Rect icon, Rect taskbar, AppBarEdge edge)
        {
            // sndvol.exe opens its dialog at the top-left corner of the primary screen
            // instead of near the tray icon. Some Windows builds position it correctly,
            // but on others (observed on Windows 11 24H2 and some Windhawk mods) the
            // flyout lands at (0,0). We reposition it here to keep it aligned with
            // the volume icon regardless of the system's default placement.
            if (!GetWindowRect(_window, out Rect rect)) return;
            var area = Screen.FromRectangle(new System.Drawing.Rectangle(icon.Left, icon.Top,
                Math.Max(1, icon.Right - icon.Left), Math.Max(1, icon.Bottom - icon.Top))).WorkingArea;
            int width = rect.Right - rect.Left;
            int height = rect.Bottom - rect.Top;
            // Align the flyout with the icon along the taskbar's long axis,
            // and with the taskbar edge along its short axis.
            const int margin = 7;
            int x = icon.Left + ((icon.Right - icon.Left) - width) / 2;
            int y = taskbar.Top - height - margin;
            switch (edge)
            {
                case AppBarEdge.Top:
                    y = taskbar.Bottom + margin;
                    break;
                case AppBarEdge.Left:
                    x = taskbar.Right + margin;
                    y = icon.Top + ((icon.Bottom - icon.Top) - height) / 2;
                    break;
                case AppBarEdge.Right:
                    x = taskbar.Left - width - margin;
                    y = icon.Top + ((icon.Bottom - icon.Top) - height) / 2;
                    break;
            }
            x = Math.Max(area.Left, Math.Min(x, area.Right - width));
            y = Math.Max(area.Top, Math.Min(y, area.Bottom - height));
            // Avoid reacting to the location change caused by our own move.
            if (rect.Left == x && rect.Top == y) return;
            SetWindowPos(_window, IntPtr.Zero, x, y, 0, 0,
                (int)(SetWindowPosFlags.SWP_NOSIZE | SetWindowPosFlags.SWP_NOZORDER));
        }

        private static bool IsOwnedWindow()
        {
            if (_window == IntPtr.Zero || !IsWindow(_window)) return false;
            GetWindowThreadProcessId(_window, out uint processId);
            return processId == _processId;
        }

        private static void Close()
        {
            if (IsOwnedWindow()) PostMessage(_window, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
            StopWatching();
        }

        private static void StopWatching()
        {
            if (_destroyShowHook != IntPtr.Zero) UnhookWinEvent(_destroyShowHook);
            if (_locationHook != IntPtr.Zero) UnhookWinEvent(_locationHook);
            if (_foregroundHook != IntPtr.Zero) UnhookWinEvent(_foregroundHook);
            _destroyShowHook = IntPtr.Zero;
            _locationHook = IntPtr.Zero;
            _foregroundHook = IntPtr.Zero;
            _shown?.TrySetResult(false);
            _window = IntPtr.Zero;
            _processId = 0;
            _activated = false;
        }
    }
}
