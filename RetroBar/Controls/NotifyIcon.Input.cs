using ManagedShell.Interop;
using RetroBar.Utilities;
using System;
using System.Windows;
using System.Windows.Input;

namespace RetroBar.Controls
{
    public partial class NotifyIcon
    {
        private LeftPress _press;
        internal bool InOverflow
        {
            get => NotifyIconBorder.InOverflow;
            set => NotifyIconBorder.InOverflow = value;
        }

        private static Size DragThreshold => new(SystemParameters.MinimumHorizontalDragDistance,
            SystemParameters.MinimumVerticalDragDistance);

        // Left-down is delayed until release so reordering an icon never launches it.
        internal struct LeftPress
        {
            private object _target;
            private Point _start;

            internal void Begin(object icon, Point point) => (_target, _start) = (icon, point);
            internal void Cancel() => _target = null;

            internal void Move(Point point, Size threshold)
            {
                if (Math.Abs(point.X - _start.X) > threshold.Width || Math.Abs(point.Y - _start.Y) > threshold.Height)
                    Cancel();
            }

            internal bool Release(object icon, Point point, Size threshold)
            {
                Move(point, threshold);
                bool click = _target != null && ReferenceEquals(_target, icon);
                Cancel();
                return click;
            }
        }

        internal static MouseButton? KeyAction(Key key, ModifierKeys modifiers) => (key, modifiers) switch
        {
            (Key.Enter or Key.Space, ModifierKeys.None) => MouseButton.Left,
            (Key.Apps, ModifierKeys.None) or (Key.F10, ModifierKeys.Shift) => MouseButton.Right,
            _ => null
        };

        private void NotifyIcon_KeyDown(object sender, KeyEventArgs e)
        {
            if (!Settings.Instance.UsesAero || TrayIcon == null ||
                KeyAction(e.Key == Key.System ? e.SystemKey : e.Key, Keyboard.Modifiers) is not MouseButton action)
                return;

            e.Handled = true;
            if (e.IsRepeat) return;
            Host?.SetTrayHost();
            var position = UpdatePlacement();
            InvokeIcon(action, position);
        }

        private void InvokeIcon(MouseButton button, uint position)
        {
            var icon = TrayIcon;
            if (icon == null) return;
            int interval = System.Windows.Forms.SystemInformation.DoubleClickTime;
            icon.IconMouseDown(button, position, interval);
            icon.IconMouseUp(button, position, interval);
        }

        // Shell_NotifyIconGetRect expects two absolute corners. Transform both so
        // taskbar scaling, mirrored layouts and negative monitor origins are handled.
        internal static NativeMethods.Rect IconBounds(Point first, Point last)
        {
            var rect = new Rect(first, last);
            return new NativeMethods.Rect
            {
                Left = (int)Math.Round(rect.Left), Top = (int)Math.Round(rect.Top),
                Right = (int)Math.Round(rect.Right), Bottom = (int)Math.Round(rect.Bottom)
            };
        }

        internal static uint CenterParam(NativeMethods.Rect rect) => unchecked((uint)NativeMethods.MakeLParam(
            rect.Left + (rect.Right - rect.Left) / 2, rect.Top + (rect.Bottom - rect.Top) / 2));

        private uint UpdatePlacement()
        {
            var border = NotifyIconBorder;
            var rect = IconBounds(border.PointToScreen(new Point()),
                border.PointToScreen(new Point(border.ActualWidth, border.ActualHeight)));
            TrayIcon.Placement = rect;
            return CenterParam(rect);
        }
    }
}
