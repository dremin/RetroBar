using GongSolutions.Wpf.DragDrop;
using RetroBar.Extensions;
using RetroBar.Utilities;
using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using GongDragDrop = GongSolutions.Wpf.DragDrop.DragDrop;
using Tray = ManagedShell.WindowsTray;

namespace RetroBar.Controls
{
    public partial class NotifyIconList
    {
        private readonly HashSet<Tray.NotifyIcon> overflowed = new(ReferenceEqualityComparer.Instance);
        private Taskbar layoutHost;
        private bool layoutPending;
        private bool draggingToOverflow;
        private Aero.TrayOverflow overflow;

        private void ConfigureTray()
        {
            ClearOverflow();
            if (!Settings.Instance.UsesAero)
            {
                GongDragDrop.SetDragHandler(NotifyIcons, null);
                GongDragDrop.SetDropHandler(NotifyIcons, new NotifyIconDropHandler(this));
                return;
            }

            layoutHost = Window.GetWindow(this) as Taskbar;
            if (layoutHost == null) return;
            var drag = new AeroTrayDragHandler(this);
            GongDragDrop.SetDragHandler(NotifyIcons, drag);
            GongDragDrop.SetDropHandler(NotifyIcons, drag);
            // The arrow remains a drop target even when no icons are pinned.
            GongDragDrop.SetDragDropContext(NotifyIconToggleButton, "NotifyIconList");
            GongDragDrop.SetDropHandler(NotifyIconToggleButton, drag);
            GongDragDrop.SetIsDropTarget(NotifyIconToggleButton, true);
            layoutHost.SizeChanged += TrayHost_SizeChanged;
            UpdateTrayLayout();
        }

        private void ClearOverflow()
        {
            draggingToOverflow = false;
            overflow?.Close();
            overflow = null;
            GongDragDrop.SetIsDropTarget(NotifyIconToggleButton, false);
            GongDragDrop.SetDropHandler(NotifyIconToggleButton, null);
            if (layoutHost != null) layoutHost.SizeChanged -= TrayHost_SizeChanged;
            layoutHost = null;
            overflowed.Clear();
        }

        private void ShowOverflow()
        {
            if (overflow == null)
            {
                overflow = new Aero.TrayOverflow(NotifyIconToggleButton);
                var drag = new AeroTrayDragHandler(this);
                GongDragDrop.SetDragHandler(overflow.OverflowIcons, drag);
                GongDragDrop.SetDropHandler(overflow.OverflowIcons, drag);
            }
            overflow.Open(layoutHost, unpinnedView, draggingToOverflow);
        }

        private void TrayHost_SizeChanged(object sender, SizeChangedEventArgs e) => QueueTrayLayout();
        private void VisibleIcons_CollectionChanged(object sender, NotifyCollectionChangedEventArgs e) => QueueTrayLayout();

        private void QueueTrayLayout()
        {
            if (layoutHost == null || layoutPending) return;
            // Live filtering may be midway through moving an item between views.
            // Refresh only after the notification batch, never while enumerating it.
            layoutPending = true;
            Dispatcher.InvokeAsync(() =>
            {
                try { UpdateTrayLayout(); }
                finally { layoutPending = false; }
            }, DispatcherPriority.DataBind);
        }

        internal static int TrayCapacity(double length, double thickness, bool vertical, bool multipleRows,
            int count, bool hasHidden)
        {
            // The host measures this StackPanel without a limit along the bar.
            // Reserve most of that axis for the clock, start button and task list.
            double budget = length * .4;
            int lanes = vertical || multipleRows ? Math.Max(1, (int)(thickness / 24)) : 1;
            if (!hasHidden && (int)(budget / 24) * lanes >= count) return count;
            int slots = Math.Max(0, (int)((budget - (vertical ? 28 : 22)) / 24));
            return Math.Min(count, slots * lanes);
        }

        private void UpdateTrayLayout()
        {
            var host = layoutHost;
            if (host == null || !Settings.Instance.UsesAero) return;
            bool vertical = host.Orientation == Orientation.Vertical;
            double scale = Settings.Instance.TaskbarScale;
            double length = (vertical ? host.ActualHeight : host.ActualWidth) / scale;
            double thickness = (vertical ? host.ActualWidth : host.ActualHeight) / scale;
            if (length <= 0 || thickness <= 0) return;

            var eligible = NotificationArea.TrayIcons.Where(IsEligible).ToList();
            var candidates = Settings.Instance.CollapseNotifyIcons ? eligible.Where(i => i.IsPinned).ToList() : eligible;
            int capacity = TrayCapacity(length, thickness, vertical, host.Rows > 1, candidates.Count,
                eligible.Count > candidates.Count);
            var next = new HashSet<Tray.NotifyIcon>(ReferenceEqualityComparer.Instance);
            if (capacity < candidates.Count)
            {
                // Never pin, unpin or write a new order just because a display is small.
                var order = Comparer<Tray.NotifyIcon>.Create(new NotifyIconComparer(this).Compare);
                next.UnionWith(candidates.OrderByDescending(i => promotedIcons.Contains(i))
                    .ThenByDescending(i => i.IsPinned).ThenBy(i => i, order).Skip(capacity));
            }
            if (overflowed.SetEquals(next)) return;
            overflowed.Clear();
            overflowed.UnionWith(next);
            collectionView.Refresh();
            unpinnedView.Refresh();
        }

        private bool IsTemporary(Tray.NotifyIcon icon) => IsCollapsed() && promotedIcons.Contains(icon);

        internal static bool TryReorder<T>(List<T> displayed, T dragged, int insertIndex, Predicate<T> temporary)
            where T : class
        {
            int from = displayed.FindIndex(item => ReferenceEquals(item, dragged));
            if (from < 0 || insertIndex < 0 || insertIndex > displayed.Count || temporary(dragged)) return false;
            // InsertIndex includes promoted icons. Move first, then strip them
            // from the snapshot so their temporary placement is never saved.
            if (from < insertIndex) insertIndex--;
            if (from == insertIndex) return false;
            displayed.RemoveAt(from);
            displayed.Insert(insertIndex, dragged);
            displayed.RemoveAll(temporary);
            return true;
        }

        private void PinFromOverflow(Tray.NotifyIcon icon, int insertIndex)
        {
            // SetBehavior updates live filtering, so take both snapshots first.
            var visible = collectionView.Cast<Tray.NotifyIcon>().ToList();
            var extra = unpinnedView.Cast<Tray.NotifyIcon>().Where(i => overflowed.Contains(i) &&
                !ReferenceEquals(i, icon) && !IsTemporary(i)).ToList();
            int index = Math.Clamp(insertIndex, 0, visible.Count);
            if (extra.Count > 0 || overflowed.Contains(icon))
                index = Math.Min(index, Math.Max(0, visible.Count - 1));
            visible.Insert(index, icon);
            visible.RemoveAll(IsTemporary);
            visible.AddRange(extra);
            if (!icon.IsPinned) icon.SetBehavior(NotifyIconBehavior.AlwaysShow);
            SaveIconOrder(visible);
            QueueTrayLayout();
        }

        private void MoveToOverflow(Tray.NotifyIcon icon, int insertIndex)
        {
            var hidden = unpinnedView.Cast<Tray.NotifyIcon>().ToList();
            hidden.Insert(Math.Clamp(insertIndex, 0, hidden.Count), icon);
            hidden.RemoveAll(IsTemporary);
            icon.SetBehavior(NotifyIconBehavior.HideWhenInactive);
            SaveIconOrder(hidden);
            QueueTrayLayout();
        }

        // The two views share one source. Change visibility and order without
        // adding or removing the underlying ManagedShell notification icon.
        private sealed class AeroTrayDragHandler(NotifyIconList owner) : DefaultDragHandler, IDropTarget
        {
            public override bool CanStartDrag(IDragInfo dragInfo) =>
                owner.layoutHost != null && dragInfo.SourceItem is Tray.NotifyIcon icon &&
                !owner.IsTemporary(icon) && base.CanStartDrag(dragInfo);

            public override void StartDrag(IDragInfo dragInfo)
            {
                base.StartDrag(dragInfo);
                if (dragInfo.Data == null) return;
                if (Mouse.Captured is Aero.AeroTrayIcon icon) icon.ReleaseMouseCapture();
                dragInfo.Effects = DragDropEffects.Move;
                dragInfo.DragDropHandler = (source, data, effects) =>
                {
                    var host = owner.layoutHost;
                    if (host == null) return DragDropEffects.None;
                    // Dragging runs a nested message loop. The popup can close
                    // or the bar can unload before the drop or cancellation.
                    var popup = owner.overflow;
                    bool fromTray = dragInfo.VisualSource == owner.NotifyIcons && owner.IsCollapsed();
                    bool releaseCapture = popup?.IsOpen == true && !popup.StaysOpen;
                    host.AddOpenMenu();
                    try
                    {
                        if (fromTray)
                        {
                            // Provide a drop target even after the last hidden icon was pinned.
                            owner.draggingToOverflow = true;
                            owner.SetToggleVisibility();
                            owner.NotifyIconToggleButton.UpdateLayout();
                            owner.ShowOverflow();
                        }
                        else if (releaseCapture)
                        {
                            // OLE takes mouse capture from the popup during DoDragDrop.
                            popup.StaysOpen = true;
                            owner.NotifyIconToggleButton.IsHitTestVisible = true;
                        }
                        return System.Windows.DragDrop.DoDragDrop(source, data, effects);
                    }
                    finally
                    {
                        if (fromTray && owner.draggingToOverflow)
                        {
                            owner.draggingToOverflow = false;
                            owner.overflow?.Close();
                            owner.SetToggleVisibility();
                        }
                        else if (releaseCapture)
                        {
                            if (popup.IsOpen) owner.NotifyIconToggleButton.IsHitTestVisible = false;
                            popup.StaysOpen = false;
                        }
                        host.RemoveOpenMenu();
                    }
                };
            }

            private bool Accepts(IDropInfo info)
            {
                if (owner.layoutHost == null || info.Data is not Tray.NotifyIcon icon || owner.IsTemporary(icon) ||
                    info.DragInfo?.VisualSource is not ItemsControl source || !source.Items.Contains(icon)) return false;
                if (source == owner.NotifyIcons)
                    return info.VisualTarget == source || owner.IsCollapsed() &&
                        (info.VisualTarget == owner.NotifyIconToggleButton ||
                         owner.overflow?.IsOpen == true && info.VisualTarget == owner.overflow.OverflowIcons);
                if (owner.overflow?.IsOpen != true || source != owner.overflow.OverflowIcons) return false;
                return info.VisualTarget == source || info.VisualTarget == owner.NotifyIcons ||
                    info.VisualTarget == owner.NotifyIconToggleButton;
            }

            public void DragOver(IDropInfo info)
            {
                info.Effects = Accepts(info) ? DragDropEffects.Move : DragDropEffects.None;
                if (info.Effects == DragDropEffects.Move && info.VisualTarget != owner.NotifyIconToggleButton)
                    info.DropTargetAdorner = DropTargetAdorners.Insert;
            }

            public void Drop(IDropInfo info)
            {
                if (!Accepts(info)) return;
                if (info.VisualTarget != info.DragInfo.VisualSource)
                {
                    int index = info.VisualTarget == owner.NotifyIconToggleButton ? 0 : info.InsertIndex;
                    if (info.DragInfo.VisualSource == owner.NotifyIcons)
                        owner.MoveToOverflow((Tray.NotifyIcon)info.Data, index);
                    else
                        owner.PinFromOverflow((Tray.NotifyIcon)info.Data, index);
                    info.Effects = DragDropEffects.Move;
                    return;
                }
                var view = info.VisualTarget == owner.NotifyIcons ? owner.collectionView : owner.unpinnedView;
                var icons = view.Cast<Tray.NotifyIcon>().ToList();
                if (TryReorder(icons, (Tray.NotifyIcon)info.Data, info.InsertIndex, owner.IsTemporary))
                    SaveIconOrder(icons);
            }
        }
    }
}
