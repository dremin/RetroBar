using ManagedShell.AppBar;
using RetroBar.Extensions;
using RetroBar.Utilities;
using System;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using GongDragDrop = GongSolutions.Wpf.DragDrop.DragDrop;
using Tray = ManagedShell.WindowsTray;

namespace RetroBar.Controls.Aero
{
    internal partial class TrayOverflow : Popup
    {
        private readonly ToggleButton _button;
        private Taskbar _overflowHost;
        private bool _forDrag;
        private static readonly Lazy<InvertEffect> OverflowInvert = new(() => new InvertEffect());

        internal TrayOverflow(ToggleButton button)
        {
            _button = button;
            InitializeComponent();
            CustomPopupPlacementCallback = PlaceOverflow;
            // Gong's default search only checks descendants of the drop target.
            GongDragDrop.SetDropTargetScrollViewer(OverflowIcons, OverflowScroll);
        }

        internal void Open(Taskbar host, ListCollectionView icons, bool forDrag = false)
        {
            if (_overflowHost != null) return;
            if (!_button.IsVisible || (icons.IsEmpty && !forDrag) || host == null)
            {
                _button.IsChecked = false;
                return;
            }

            _overflowHost = host;
            _forDrag = forDrag;
            host.AddOpenMenu();
            host.Deactivated += OverflowHost_Deactivated;
            host.PreviewMouseDown += OverflowHost_MouseDown;
            host.PreviewKeyDown += Overflow_KeyDown;
            host.LayoutUpdated += UpdateOverflowAnchor;
            _button.IsVisibleChanged += OverflowButton_VisibilityChanged;
            try
            {
                // Popup capture would swallow the first press on a visible tray icon.
                // An active owner can dismiss the popup itself on click or deactivation.
                StaysOpen = forDrag || host.IsActive;
                // A layered window is hit-test transparent until its first frame is presented.
                // The temporary drop target must accept OLE drops immediately.
                AllowsTransparency = !forDrag;
                PlacementTarget = host;
                OverflowIcons.Tag = host;
                OverflowIcons.ItemsSource = icons;
                Resize(icons.Count);
                OverflowScroll.ScrollToTop();
                UpdateOverflowAnchor(null, EventArgs.Empty);
                IsOpen = true;
                if (forDrag) OverflowPanel.UpdateLayout();
            }
            finally
            {
                if (!IsOpen) ReleaseOverflow();
            }
        }

        internal void Resize(int count)
        {
            if (_overflowHost == null) return;
            var work = _overflowHost.Screen.WorkingArea;
            var dpi = VisualTreeHelper.GetDpi(_overflowHost);
            var size = OverflowGridSize(count, (work.Right - work.Left) / dpi.DpiScaleX,
                (work.Bottom - work.Top) / dpi.DpiScaleY);
            OverflowIcons.Width = size.Width;
            OverflowScroll.MaxHeight = size.Height;
        }

        internal static Size OverflowGridSize(int count, double width, double height)
        {
            // Leave space for the frame, scrollbar and footer. Use whole cells at either limit.
            int maxColumns = Math.Clamp((int)((width - 52) / 32), 1, 8);
            int columns = Math.Min(maxColumns, Math.Clamp((int)Math.Ceiling(Math.Sqrt(count)), 3, 8));
            int rows = Math.Clamp((int)((height - 108) / 32), 1, 10);
            return new Size(columns * 32, rows * 32);
        }

        private void UpdateOverflowAnchor(object sender, EventArgs e)
        {
            // Use a point in the owner's coordinate space. The button can move when
            // the clock changes width or a balloon promotes a hidden icon.
            var button = _button;
            if (_overflowHost == null || !button.IsVisible || PresentationSource.FromVisual(button) == null) return;
            var center = button.TranslatePoint(new Point(button.ActualWidth / 2, button.ActualHeight / 2), _overflowHost);
            var anchor = new Rect(center, new Size());
            if (PlacementRectangle != anchor) PlacementRectangle = anchor;
        }

        private CustomPopupPlacement[] PlaceOverflow(Size popup, Size target, Point offset)
        {
            var host = _overflowHost;
            if (host == null || PresentationSource.FromVisual(host) == null) return [];
            // CustomPopupPlacement uses device pixels relative to the placement point.
            // Clear the entire bar, including additional rows and taskbar scaling.
            var center = host.PointToScreen(PlacementRectangle.Location);
            var bar = new Rect(host.PointToScreen(new Point()),
                host.PointToScreen(new Point(host.ActualWidth, host.ActualHeight)));
            var gap = Math.Round(6 * VisualTreeHelper.GetDpi(host).DpiScaleX);
            var bounds = host.Screen.WorkingArea;
            var work = new Rect(new Point(bounds.Left, bounds.Top), new Point(bounds.Right, bounds.Bottom));
            return [CalculateOverflowPlacement(host.AppBarEdge, center, bar, work, popup, gap)];
        }

        internal static CustomPopupPlacement CalculateOverflowPlacement(
            AppBarEdge edge, Point center, Rect bar, Rect work, Size popup, double gap)
        {
            // An auto-hidden bar overlays the working area. Use its inner edge to
            // choose the opening direction and the work area only to limit travel.
            bool vertical = edge is AppBarEdge.Left or AppBarEdge.Right;
            double x = center.X - popup.Width / 2, y = center.Y - popup.Height / 2;
            if (vertical)
                x = edge == AppBarEdge.Left ? bar.Right + gap : bar.Left - popup.Width - gap;
            else
                y = edge == AppBarEdge.Top ? bar.Bottom + gap : bar.Top - popup.Height - gap;

            x = Math.Clamp(Math.Round(x), work.Left, Math.Max(work.Left, work.Right - popup.Width));
            y = Math.Clamp(Math.Round(y), work.Top, Math.Max(work.Top, work.Bottom - popup.Height));
            return new CustomPopupPlacement(new Point(x - center.X, y - center.Y),
                vertical ? PopupPrimaryAxis.Vertical : PopupPrimaryAxis.Horizontal);
        }

        private void Overflow_Opened(object sender, EventArgs e)
        {
            if (!IsOpen || _overflowHost == null || _forDrag) return;
            // StaysOpen=false dismisses on an outside press. Avoid letting the same
            // press toggle the button again as the popup releases mouse capture.
            if (!StaysOpen) _button.IsHitTestVisible = false;
            // First also considers the root itself, so the frame is not a tab stop.
            if (!OverflowPanel.MoveFocus(new TraversalRequest(FocusNavigationDirection.First)))
                OverflowPanel.Focus();
        }

        private void Overflow_Closed(object sender, EventArgs e)
        {
            if (!IsOpen) ReleaseOverflow();
        }

        private void OverflowHost_Deactivated(object sender, EventArgs e) => Close();

        private void OverflowHost_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (!OverflowPanel.IsMouseOver && !_button.IsMouseOver) Close();
        }

        private void OverflowButton_VisibilityChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            // A hidden host is still loaded. Its popup has a separate window and
            // would otherwise keep the appbar's auto-hide lock until the next click.
            if (!(bool)e.NewValue) Close();
        }

        private void Overflow_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Escape || !IsOpen) return;
            e.Handled = true;
            Close();
            _button.Focus();
        }

        private void OverflowCustomize_Click(object sender, RoutedEventArgs e)
        {
            var host = _overflowHost;
            Close();
            host?.ShowCustomizeNotifications();
        }

        internal void Close()
        {
            IsOpen = false;
            ReleaseOverflow();
        }

        private void ReleaseOverflow()
        {
            _button.IsChecked = false;
            var host = _overflowHost;
            if (host == null) return;
            _overflowHost = null;
            host.Deactivated -= OverflowHost_Deactivated;
            host.PreviewMouseDown -= OverflowHost_MouseDown;
            host.PreviewKeyDown -= Overflow_KeyDown;
            host.LayoutUpdated -= UpdateOverflowAnchor;
            _button.IsVisibleChanged -= OverflowButton_VisibilityChanged;
            _button.ClearValue(IsHitTestVisibleProperty);
            OverflowIcons.ItemsSource = null;
            OverflowIcons.Tag = null;
            PlacementTarget = null;
            host.RemoveOpenMenu();
        }

        private void OverflowIcon_Loaded(object sender, RoutedEventArgs e)
        {
            if (sender is not NotifyIcon icon) return;
            icon.InOverflow = true;
            // The flyout has a light background even when the taskbar is dark.
            if (icon.DataContext is Tray.NotifyIcon trayIcon &&
                Settings.Instance.InvertIconsMode == InvertIconsOption.WhenNeededByTheme &&
                SystemColors.WindowColor.R > 128 && trayIcon.CanInvert())
                icon.NotifyIconImage.Effect = OverflowInvert.Value;
        }
    }
}
