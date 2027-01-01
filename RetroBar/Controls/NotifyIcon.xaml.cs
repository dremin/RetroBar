using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ManagedShell.Common.Helpers;
using ManagedShell.Interop;
using ManagedShell.WindowsTray;
using RetroBar.Extensions;
using RetroBar.Utilities;

namespace RetroBar.Controls
{
    /// <summary>
    /// Interaction logic for NotifyIcon.xaml
    /// </summary>
    public partial class NotifyIcon : UserControl
    {
        private bool isLoaded;
        private ManagedShell.WindowsTray.NotifyIcon TrayIcon;

        public static DependencyProperty HostProperty = DependencyProperty.Register(nameof(Host), typeof(Taskbar), typeof(NotifyIcon));

        public Taskbar Host
        {
            get { return (Taskbar)GetValue(HostProperty); }
            set { SetValue(HostProperty, value); }
        }

        public NotifyIcon()
        {
            InitializeComponent();
        }

        private void applyEffects()
        {
            if (TrayIcon == null || Settings.Instance.InvertIconsMode == InvertIconsOption.Never)
            {
                return;
            }

            if (!TrayIcon.CanInvert())
            {
                return;
            }

            bool invertByTheme = Application.Current.FindResource("InvertSystemNotifyIcons") as bool? ?? false;
            bool performInvert = invertByTheme || Settings.Instance.InvertIconsMode == InvertIconsOption.Always;

            if (NotifyIconImage.Effect == null != performInvert)
            {
                return;
            }

            if (performInvert)
            {
                NotifyIconImage.Effect = new InvertEffect();
            }
            else
            {
                NotifyIconImage.Effect = null;
            }
        }

        private void NotifyIcon_OnLoaded(object sender, RoutedEventArgs e)
        {
            if (!isLoaded)
            {
                TrayIcon = DataContext as ManagedShell.WindowsTray.NotifyIcon;

                if (TrayIcon == null)
                {
                    return;
                }

                applyEffects();

                TrayIcon.NotificationBalloonShown += TrayIcon_NotificationBalloonShown;

                // If a notification was received before we started listening, it will be here. Show the first one that is not expired.
                NotificationBalloon firstUnexpiredNotification = TrayIcon.MissedNotifications.FirstOrDefault(balloon => balloon.Received.AddMilliseconds(balloon.Timeout) > DateTime.Now);

                if (firstUnexpiredNotification != null && Host != null && Host.Screen.Primary)
                {
                    BalloonControl.Show(firstUnexpiredNotification, NotifyIconBorder);
                    TrayIcon.MissedNotifications.Remove(firstUnexpiredNotification);
                }

                isLoaded = true;
            }
        }

        private void NotifyIcon_OnUnloaded(object sender, RoutedEventArgs e)
        {
            if (TrayIcon != null)
            {
                TrayIcon.NotificationBalloonShown -= TrayIcon_NotificationBalloonShown;
            }
            isLoaded = false;
        }

        private void TrayIcon_NotificationBalloonShown(object sender, NotificationBalloonEventArgs e)
        {
            if (Host == null || !Host.Screen.Primary)
            {
                return;
            }

            if (TrayIcon == null || TrayIcon.GetBehavior() == NotifyIconBehavior.AlwaysHide || TrayIcon.GetBehavior() == NotifyIconBehavior.Remove)
            {
                return;
            }

            if (NotifyIconBorder.DataContext != e.Balloon.NotifyIcon)
            {
                return;
            }

            BalloonControl.Show(e.Balloon, NotifyIconBorder);
            e.Handled = true;
        }

        private void NotifyIcon_OnMouseDown(object sender, MouseButtonEventArgs e)
        {
            e.Handled = true;
            Host?.SetTrayHost();
            if (e.ChangedButton != MouseButton.Left)
            {
                TrayIcon?.IconMouseDown(e.ChangedButton, MouseHelper.GetCursorPositionParam(), System.Windows.Forms.SystemInformation.DoubleClickTime);
            }
        }

        private async void NotifyIcon_OnMouseUp(object sender, MouseButtonEventArgs e)
        {
            e.Handled = true;
            if (e.ChangedButton == MouseButton.Left)
            {
                if (Settings.Instance.UseClassicVolumeFlyout && TrayIcon?.GUID.ToString() == NotificationArea.VOLUME_GUID && Host != null)
                {
                    Point topLeft = NotifyIconBorder.PointToScreen(new Point(0, 0));
                    Point bottomRight = NotifyIconBorder.PointToScreen(new Point(NotifyIconBorder.ActualWidth, NotifyIconBorder.ActualHeight));
                    NativeMethods.Rect icon = new((int)topLeft.X, (int)topLeft.Y, (int)bottomRight.X, (int)bottomRight.Y);
                    if (await ClassicVolumeFlyout.ToggleAsync(icon, Host.AppBarEdge)) return;
                }

                TrayIcon?.IconMouseDown(e.ChangedButton, MouseHelper.GetCursorPositionParam(), System.Windows.Forms.SystemInformation.DoubleClickTime);
            }
            TrayIcon?.IconMouseUp(e.ChangedButton, MouseHelper.GetCursorPositionParam(), System.Windows.Forms.SystemInformation.DoubleClickTime);
        }

        private void NotifyIcon_OnMouseEnter(object sender, MouseEventArgs e)
        {
            e.Handled = true;

            if (TrayIcon != null)
            {
                // update icon position for Shell_NotifyIconGetRect
                Decorator sendingDecorator = sender as Decorator;
                Point location = sendingDecorator.PointToScreen(new Point(0, 0));
                double dpiScale = PresentationSource.FromVisual(this).CompositionTarget.TransformToDevice.M11;

                TrayIcon.Placement = new NativeMethods.Rect { Top = (int)location.Y, Left = (int)location.X, Bottom = (int)(sendingDecorator.ActualHeight * dpiScale), Right = (int)(sendingDecorator.ActualWidth * dpiScale) };
                TrayIcon.IconMouseEnter(MouseHelper.GetCursorPositionParam());
            }
        }

        private void NotifyIcon_OnMouseLeave(object sender, MouseEventArgs e)
        {
            e.Handled = true;
            TrayIcon?.IconMouseLeave(MouseHelper.GetCursorPositionParam());
        }

        private void NotifyIcon_OnMouseMove(object sender, MouseEventArgs e)
        {
            e.Handled = true;
            TrayIcon?.IconMouseMove(MouseHelper.GetCursorPositionParam());
        }

        private bool HandleNotificationIconMouseWheel(bool upOrDown)
        {
            switch (TrayIcon?.GUID.ToString())
            {
                case NotificationArea.VOLUME_GUID:
                    VolumeChanger.ChangeVolume(WindowHelper.FindWindowsTray(IntPtr.Zero), upOrDown);
                    return true;
                default:
                    return false;
            }
        }

        private void NotifyIcon_OnPreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            HandleNotificationIconMouseWheel(e.Delta > 0);
            e.Handled = true;
        }
    }
}

namespace RetroBar.Utilities
{
    using System.ComponentModel;
    using System.Diagnostics;
    using System.IO;
    using System.Runtime.InteropServices;
    using System.Threading.Tasks;
    using ManagedShell.AppBar;
    using static ManagedShell.Interop.NativeMethods;
    using Rect = ManagedShell.Interop.NativeMethods.Rect;
    using Screen = System.Windows.Forms.Screen;

    internal static class ClassicVolumeFlyout
    {
        private static IntPtr _window;
        private static uint _processId;
        private static bool _opening;
        private static bool _activated;
        private static Rect _icon;
        private static AppBarEdge _edge;
        private static LowLevelMouseHook _mouseHook;
        private static TaskCompletionSource<bool> _shown;

        private const uint EVENT_SYSTEM_FOREGROUND = 0x0003;
        private const uint EVENT_OBJECT_DESTROY = 0x8001;
        private const uint EVENT_OBJECT_SHOW = 0x8002;
        private const uint EVENT_OBJECT_LOCATIONCHANGE = 0x800B;
        private const uint WINEVENT_OUTOFCONTEXT = 0x0000;

        private delegate void WinEventProc(IntPtr hook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint thread, uint time);

        [DllImport("user32.dll")]
        private static extern IntPtr SetWinEventHook(uint eventMin, uint eventMax, IntPtr module, WinEventProc proc, uint processId, uint threadId, uint flags);

        [DllImport("user32.dll")]
        private static extern bool UnhookWinEvent(IntPtr hook);

        // Kept in a field so the delegate is not collected while the hooks are installed.
        private static readonly WinEventProc EventProc = OnWinEvent;
        private static IntPtr _objectHook;
        private static IntPtr _foregroundHook;

        static ClassicVolumeFlyout()
        {
            Application.Current.Exit += (_, _) => Close();
            Settings.Instance.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(Settings.UseClassicVolumeFlyout) && !Settings.Instance.UseClassicVolumeFlyout) Close();
            };
        }

        internal static async Task<bool> ToggleAsync(Rect icon, AppBarEdge edge)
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
                if (!GetCursorPos(out POINT cursor)) return false;
                uint coordinates = unchecked(((uint)cursor.y & 0xffff) << 16 | ((uint)cursor.x & 0xffff));
                process = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "sndvol.exe"), "-f " + coordinates)
                {
                    UseShellExecute = false
                });
                if (process == null) return false;

                _processId = (uint)process.Id;
                _icon = icon;
                _edge = edge;
                _shown = new TaskCompletionSource<bool>();
                // Out-of-context events are delivered through this thread's message loop.
                _objectHook = SetWinEventHook(EVENT_OBJECT_DESTROY, EVENT_OBJECT_LOCATIONCHANGE, IntPtr.Zero,
                    EventProc, _processId, 0, WINEVENT_OUTOFCONTEXT);
                if (_objectHook == IntPtr.Zero)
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

                SetForegroundWindow(_window);
                _activated = GetForegroundWindow() == _window;
                _foregroundHook = SetWinEventHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND, IntPtr.Zero,
                    EventProc, 0, 0, WINEVENT_OUTOFCONTEXT);
                _mouseHook = new LowLevelMouseHook();
                _mouseHook.LowLevelMouseEvent += OnMouse;
                _mouseHook.Initialize();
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
                Position(_icon, _edge);
            }
            else if (eventType == EVENT_OBJECT_DESTROY && hwnd == _window)
            {
                StopWatching();
            }
        }

        private static void Attach(IntPtr window)
        {
            _window = window;
            Position(_icon, _edge);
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
            EnumWindows((window, _) =>
            {
                GetWindowThreadProcessId(window, out uint ownerId);
                if (ownerId != processId || !IsSliderWindow(window)) return true;
                slider = window;
                return false;
            }, 0);
            return slider;
        }

        private static void Position(Rect icon, AppBarEdge edge)
        {
            if (!GetWindowRect(_window, out Rect rect)) return;
            var area = Screen.FromRectangle(new System.Drawing.Rectangle(icon.Left, icon.Top,
                Math.Max(1, icon.Right - icon.Left), Math.Max(1, icon.Bottom - icon.Top))).WorkingArea;
            int width = rect.Right - rect.Left;
            int height = rect.Bottom - rect.Top;
            // Align the flyout's center with the clicked icon, not its right edge.
            int x = icon.Left + ((icon.Right - icon.Left) - width) / 2;
            // Match the Aero clock flyout's seven-pixel margin from the taskbar.
            const int margin = 7;
            int y = icon.Top - height - margin;
            switch (edge)
            {
                case AppBarEdge.Top: y = icon.Bottom + margin; break;
                case AppBarEdge.Left: x = icon.Right; y = icon.Top + ((icon.Bottom - icon.Top) - height) / 2; break;
                case AppBarEdge.Right: x = icon.Left - width; y = icon.Top + ((icon.Bottom - icon.Top) - height) / 2; break;
            }
            x = Math.Max(area.Left, Math.Min(x, area.Right - width));
            y = Math.Max(area.Top, Math.Min(y, area.Bottom - height));
            // Avoid reacting to the location change caused by our own move.
            if (rect.Left == x && rect.Top == y) return;
            SetWindowPos(_window, IntPtr.Zero, x, y, 0, 0,
                (int)(SetWindowPosFlags.SWP_NOSIZE | SetWindowPosFlags.SWP_NOZORDER));
        }

        private static void OnMouse(object sender, LowLevelMouseHook.LowLevelMouseEventArgs e)
        {
            if (e.Message != WM.LBUTTONDOWN && e.Message != WM.RBUTTONDOWN && e.Message != WM.MBUTTONDOWN) return;
            int x = e.HookStruct.pt.X;
            int y = e.HookStruct.pt.Y;
            // Leave the icon click to ToggleAsync; never consume another application's input.
            if (Contains(_icon, x, y)) return;
            if (GetWindowRect(_window, out Rect rect) && Contains(rect, x, y)) return;
            Application.Current.Dispatcher.BeginInvoke(new Action(Close));
        }

        private static bool Contains(Rect rect, int x, int y)
        {
            return x >= rect.Left && x < rect.Right && y >= rect.Top && y < rect.Bottom;
        }

        private static bool IsOwnedWindow()
        {
            if (_window == IntPtr.Zero || !IsWindow(_window)) return false;
            GetWindowThreadProcessId(_window, out uint processId);
            return processId == _processId;
        }

        private static void Close()
        {
            if (IsOwnedWindow()) PostMessage(_window, (uint)WM.CLOSE, IntPtr.Zero, IntPtr.Zero);
            StopWatching();
        }

        private static void StopWatching()
        {
            if (_objectHook != IntPtr.Zero) UnhookWinEvent(_objectHook);
            if (_foregroundHook != IntPtr.Zero) UnhookWinEvent(_foregroundHook);
            _objectHook = IntPtr.Zero;
            _foregroundHook = IntPtr.Zero;
            _shown?.TrySetResult(false);
            _mouseHook?.Dispose();
            _mouseHook = null;
            _window = IntPtr.Zero;
            _processId = 0;
            _activated = false;
        }
    }
}
