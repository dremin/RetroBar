using GongSolutions.Wpf.DragDrop;
using ManagedShell.WindowsTray;
using RetroBar.Extensions;
using RetroBar.Utilities;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Threading;
using Tray = ManagedShell.WindowsTray;

namespace RetroBar.Controls
{
    /// <summary>
    /// Interaction logic for NotifyIconList.xaml
    /// </summary>
    public partial class NotifyIconList : UserControl
    {
        private bool _isLoaded;
        private ObservableCollection<Tray.NotifyIcon> promotedIcons = new ObservableCollection<Tray.NotifyIcon>();
        private ListCollectionView collectionView;
        private ListCollectionView unpinnedView;

        public static DependencyProperty NotificationAreaProperty = DependencyProperty.Register(nameof(NotificationArea), typeof(NotificationArea), typeof(NotifyIconList), new PropertyMetadata(NotificationAreaChangedCallback));

        public NotificationArea NotificationArea
        {
            get { return (NotificationArea)GetValue(NotificationAreaProperty); }
            set { SetValue(NotificationAreaProperty, value); }
        }

        public NotifyIconList()
        {
            InitializeComponent();
        }

        private bool IsCollapsed()
        {
            return Settings.Instance.CollapseNotifyIcons &&
                   (Settings.Instance.UsesAero || NotifyIconToggleButton.IsChecked != true);
        }

        private void Settings_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (!_isLoaded) return;
            if (e.PropertyName is nameof(Settings.CollapseNotifyIcons) or nameof(Settings.UsesAero))
            {
                overflow?.Close();
                if (e.PropertyName == nameof(Settings.UsesAero)) ConfigureTray();
                collectionView?.Refresh();
                unpinnedView?.Refresh();
                SetToggleVisibility();
            }
            else if (e.PropertyName is nameof(Settings.InvertIconsMode) or nameof(Settings.InvertNotifyIcons)
                or nameof(Settings.NotifyIconOrder) or nameof(Settings.NotifyIconBehaviors))
            {
                collectionView?.Refresh();
                unpinnedView?.Refresh();
            }
            else if (e.PropertyName is nameof(Settings.Edge) or nameof(Settings.TaskbarScale) or nameof(Settings.RowCount)
                or nameof(Settings.SuperbarSmallIcons) or nameof(Settings.TaskbarWidth) or nameof(Settings.SuperbarSideWidth)
                or nameof(Settings.AutoHide))
            {
                overflow?.Close();
                QueueTrayLayout();
            }
        }

        private ListCollectionView CreateView(Predicate<object> filter)
        {
            var view = new ListCollectionView(NotificationArea.TrayIcons)
            {
                CustomSort = new NotifyIconComparer(this),
                Filter = filter
            };
            view.LiveFilteringProperties.Add(nameof(Tray.NotifyIcon.IsHidden));
            view.LiveFilteringProperties.Add(nameof(Tray.NotifyIcon.IsPinned));
            view.IsLiveFiltering = true;
            return view;
        }

        private void SetNotificationAreaCollections()
        {
            if (IsLoaded && !_isLoaded && NotificationArea != null)
            {
                NotificationArea.NotificationBalloonShown += NotificationArea_NotificationBalloonShown;
                Settings.Instance.PropertyChanged += Settings_PropertyChanged;

                // The shell's UnpinnedIcons view is shared between monitors. Keep each
                // bar's filter and sort local, using the same tray objects for both views.
                collectionView = CreateView(NotifyIcons_Filter);
                unpinnedView = CreateView(UnpinnedNotifyIcons_Filter);
                ((INotifyCollectionChanged)collectionView).CollectionChanged += VisibleIcons_CollectionChanged;
                ((INotifyCollectionChanged)unpinnedView).CollectionChanged += UnpinnedIcons_CollectionChanged;
                NotifyIcons.ItemsSource = collectionView;
                ConfigureTray();
                SetToggleVisibility();
                _isLoaded = true;
            }
        }

        private static void NotificationAreaChangedCallback(DependencyObject sender, DependencyPropertyChangedEventArgs e)
        {
            if (sender is NotifyIconList notifyIconList)
            {
                notifyIconList.ClearViews(e.OldValue as NotificationArea);
                notifyIconList.SetNotificationAreaCollections();
            }
        }

        private bool NotifyIcons_Filter(object icon)
        {
            if (icon is Tray.NotifyIcon notifyIcon)
            {
                return IsEligible(notifyIcon) && (!IsCollapsed() || notifyIcon.IsPinned)
                    && !overflowed.Contains(notifyIcon);
            }
            return false;
        }

        private static bool IsEligible(Tray.NotifyIcon icon) =>
            !icon.IsHidden && icon.GetBehavior() != NotifyIconBehavior.Remove;

        private bool UnpinnedNotifyIcons_Filter(object obj)
        {
            return obj is Tray.NotifyIcon icon && IsEligible(icon) && (overflowed.Contains(icon)
                || (!icon.IsPinned && (!Settings.Instance.UsesAero || Settings.Instance.CollapseNotifyIcons)));
        }

        private void NotificationArea_NotificationBalloonShown(object sender, NotificationBalloonEventArgs e)
        {
            // This is used to promote unpinned icons to show when the tray is collapsed.

            if (NotificationArea == null)
            {
                return;
            }

            Tray.NotifyIcon notifyIcon = e.Balloon.NotifyIcon;

            if (NotificationArea.PinnedIcons.Contains(notifyIcon))
            {
                // Do not promote pinned icons (they're already there!)
                return;
            }

            if (notifyIcon.GetBehavior() != NotifyIconBehavior.HideWhenInactive)
            {
                // Do not promote icons that are always hidden
                return;
            }

            if (promotedIcons.Contains(notifyIcon))
            {
                // Do not duplicate promoted icons
                return;
            }

            notifyIcon.IsPinned = true;
            promotedIcons.Add(notifyIcon);
            QueueTrayLayout();

            DispatcherTimer unpromoteTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(e.Balloon.Timeout + 500) // Keep it around for a few ms for the animation to complete
            };
            unpromoteTimer.Tick += (object sender, EventArgs e) =>
            {
                if (promotedIcons.Contains(notifyIcon))
                {
                    if (!(Settings.Instance.NotifyIconBehaviors.Find(setting => setting.Identifier == notifyIcon.Identifier) is NotifyIconBehaviorSetting iconSetting && iconSetting.Behavior == NotifyIconBehavior.AlwaysShow))
                    {
                        // Don't unpin if settings were changed to always show
                        notifyIcon.IsPinned = false;
                    }
                    promotedIcons.Remove(notifyIcon);
                    QueueTrayLayout();
                }
                unpromoteTimer.Stop();
            };
            unpromoteTimer.Start();
        }

        private void NotifyIconList_Loaded(object sender, RoutedEventArgs e)
        {
            SetNotificationAreaCollections();
        }

        private void NotifyIconList_OnUnloaded(object sender, RoutedEventArgs e)
        {
            ClearViews(NotificationArea);
        }

        private void ClearViews(NotificationArea area)
        {
            if (!_isLoaded) return;
            _isLoaded = false;
            ClearOverflow();
            if (area != null) area.NotificationBalloonShown -= NotificationArea_NotificationBalloonShown;
            Settings.Instance.PropertyChanged -= Settings_PropertyChanged;
            ((INotifyCollectionChanged)collectionView).CollectionChanged -= VisibleIcons_CollectionChanged;
            ((INotifyCollectionChanged)unpinnedView).CollectionChanged -= UnpinnedIcons_CollectionChanged;

            NotifyIcons.ItemsSource = null;
            collectionView.DetachFromSourceCollection();
            unpinnedView.DetachFromSourceCollection();
            collectionView = unpinnedView = null;
            NotifyIconToggleButton.Visibility = Visibility.Collapsed;
        }

        private void UnpinnedIcons_CollectionChanged(object sender, NotifyCollectionChangedEventArgs e)
        {
            SetToggleVisibility();
            QueueTrayLayout();
        }

        private void NotifyIconToggleButton_OnClick(object sender, RoutedEventArgs e)
        {
            if (!Settings.Instance.UsesAero) collectionView?.Refresh();
            else if (NotifyIconToggleButton.IsChecked == true) ShowOverflow();
            else overflow?.Close();
        }

        private void SetToggleVisibility()
        {
            if ((!Settings.Instance.UsesAero && !Settings.Instance.CollapseNotifyIcons) ||
                (unpinnedView.IsEmpty && !draggingToOverflow))
            {
                overflow?.Close();
                NotifyIconToggleButton.Visibility = Visibility.Collapsed;
                if (NotifyIconToggleButton.IsChecked == true)
                {
                    NotifyIconToggleButton.IsChecked = false;
                }
            }
            else
            {
                NotifyIconToggleButton.Visibility = Visibility.Visible;
                if (overflow?.IsOpen == true) overflow.Resize(unpinnedView.Count);
            }
        }

        public void UpdateIconOrder(IDropInfo dropInfo)
        {
            if (NotificationArea == null || collectionView == null) return;

            var visibleIcons = collectionView.Cast<Tray.NotifyIcon>().ToList();

            if (IsCollapsed())
            {
                // Do not save temporary promoted icons
                visibleIcons = visibleIcons.Where(i => !promotedIcons.Contains(i)).ToList();
            }

            // Update the dragged icon's position in the list
            if (dropInfo.Data is Tray.NotifyIcon draggedIcon)
            {
                int insertIndex = dropInfo.InsertIndex;
                if (insertIndex > 0 && visibleIcons.IndexOf(draggedIcon) < insertIndex && visibleIcons.Remove(draggedIcon))
                {
                    insertIndex--;
                }
                else
                {
                    visibleIcons.Remove(draggedIcon);
                }
                visibleIcons.Insert(Math.Clamp(insertIndex, 0, visibleIcons.Count), draggedIcon);
            }
            else
            {
                return;
            }

            SaveIconOrder(visibleIcons);
        }

        private static void SaveIconOrder(List<Tray.NotifyIcon> visibleIcons)
        {
            // Never overwrite the list to prevent clearing out settings for non-visible icons
            var oldOrder = Settings.Instance.NotifyIconOrder ?? new List<string>();
            var result = new List<string>();
            int replaceIndex = 0;
            
            foreach (var id in oldOrder)
            {
                if (visibleIcons.Find(i => i.IsEqualByIdentifier(id)) != null)
                {
                    if (replaceIndex < visibleIcons.Count)
                    {
                        result.Add(visibleIcons[replaceIndex++].Identifier);
                    }
                }
                else
                {
                    result.Add(id);
                }
            }

            while (replaceIndex < visibleIcons.Count)
            {
                result.Add(visibleIcons[replaceIndex++].Identifier);
            }

            Settings.Instance.NotifyIconOrder = result;
        }

        public class NotifyIconComparer : System.Collections.IComparer
        {
            private NotifyIconList _host;

            public NotifyIconComparer(NotifyIconList host)
            {
                _host = host;
            }

            public int Compare(object x, object y)
            {
                if (x is Tray.NotifyIcon xIcon && y is Tray.NotifyIcon yIcon && Settings.Instance.NotifyIconOrder is List<string> setting)
                {
                    if (_host.IsCollapsed())
                    {
                        bool xPromoted = _host.promotedIcons.Contains(xIcon);
                        bool yPromoted = _host.promotedIcons.Contains(yIcon);
                        if (xPromoted && !yPromoted)
                        {
                            return -1;
                        }
                        if (!xPromoted && yPromoted)
                        {
                            return 1;
                        }
                    }
                    int xIndex = setting.FindIndex(s => xIcon.IsEqualByIdentifier(s));
                    int yIndex = setting.FindIndex(s => yIcon.IsEqualByIdentifier(s));
                    return xIndex.CompareTo(yIndex);
                }
                return 0;
            }
        }
    }
}
