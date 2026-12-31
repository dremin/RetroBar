using ManagedShell.AppBar;
using RetroBar.Controls.Superbar;
using RetroBar.Utilities;
using System;
using System.Windows.Controls;
using System.Windows.Input;

namespace RetroBar
{
    public partial class Taskbar
    {
        private int _sideDragOrigin;
        private int? _sideDragWidth;
        private SuperbarTaskAdapter _superbar;

        public bool SmallIcons => UsingSuperbar && Settings.Instance.SuperbarSmallIcons;
        private bool UsingSuperbar => _superbar != null;
        private bool TaskAreaBusy { get; set; }

        private void TaskAreaInteractionChanged(object sender, EventArgs e)
        {
            // ManagedShell decides whether to start a hide animation on property
            // changes. Leaving the taskbar for an owned window is only half the trip.
            bool before = AllowAutoHide;
            TaskAreaBusy = _superbar.Strip.IsInteracting;
            if (before != AllowAutoHide) OnPropertyChanged(nameof(AllowAutoHide));
        }

        internal void UpdateMonitorControls()
        {
            UpdateStartButton();
            if (!UsingSuperbar) return;

            // A secondary taskbar keeps the clock. Detaching the other controls
            // also stops tray subscriptions and input-language polling.
            if (!Screen.Primary && TrayIcons.Parent != null)
            {
                TrayPanel.Children.Remove(TrayIcons);
                GlassSurface.Children.Remove(TrayLanguage);
            }
            else if (Screen.Primary && TrayIcons.Parent == null)
            {
                TrayPanel.Children.Insert(0, TrayIcons);
                GlassSurface.Children.Insert(GlassSurface.Children.IndexOf(TaskArea), TrayLanguage);
            }
        }

        private void CreateTaskArea()
        {
            if (Settings.Instance.UsesSuperbar)
            {
                _superbar = new SuperbarTaskAdapter(this, _shellManager);
                _superbar.Strip.InteractionChanged += TaskAreaInteractionChanged;
                TaskArea.Content = _superbar.Strip;
                return;
            }
            TaskArea.Content = new Controls.TaskList { Host = this, Tasks = _shellManager.Tasks };
        }

        private void DisposeTaskArea()
        {
            if (_superbar != null)
            {
                _superbar.Strip.InteractionChanged -= TaskAreaInteractionChanged;
                _superbar.Dispose();
                TaskAreaBusy = false;
            }
        }

        private void Taskbar_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            // Full-width task buttons also occupy the unlocked resize edge.
            if (!UsingSuperbar || Orientation != Orientation.Vertical || !IsMouseInResizeArea()) return;
            StartMouseDragHook();
            e.Handled = true;
        }

        internal static int SideDragWidth(int initial, double deltaX, AppBarEdge edge, double scale, int maximum)
        {
            double delta = (edge == AppBarEdge.Right ? -deltaX : deltaX) / scale;
            return Math.Clamp(initial + (int)Math.Round(delta), Settings.SuperbarSideMinimum, maximum);
        }

        private void ResizeSideBar(int mouseX, bool commit = false)
        {
            double delta = mouseX - _mouseDragStart.Value.X;
            int initial = _sideDragOrigin;
            if (commit) _sideDragWidth = null;

            Dispatcher.BeginInvoke(() =>
            {
                int width = SideDragWidth(initial, delta, AppBarEdge,
                    DpiScale * Settings.Instance.TaskbarScale, Settings.Instance.SuperbarSideMaximum);
                if (commit)
                {
                    // Persist the release position once, even if the last move was still queued.
                    Settings.Instance.SuperbarSideWidth = width;
                }
                else
                {
                    if (!_sideDragWidth.HasValue || _sideDragWidth == width) return;
                    _sideDragWidth = width;
                }
                RecalculateSize();
            });
        }
    }
}
