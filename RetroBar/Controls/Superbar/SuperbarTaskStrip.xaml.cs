#nullable enable
using Microsoft.Win32;
using RetroBar.Utilities;
using RetroBar.Utilities.Superbar;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace RetroBar.Controls.Superbar
{
    /// <summary>Superbar task buttons for one monitor.</summary>
    internal partial class SuperbarTaskStrip : UserControl
    {
        private static event Action<IReadOnlyList<PinnedApp>>? PinsChanged;
        private static event Action<string[]>? OrderChanged;
        private readonly TaskGroupBuilder _builder = new();
        private readonly LastActiveCycle _history = new();
        private readonly Dictionary<string, TaskTile> _live = new();
        private readonly List<TaskTile> _order = [];
        private IReadOnlyList<PinnedApp> _pins = [];
        private IReadOnlyList<WindowSnapshot> _windows = [];
        private Func<TaskGroup, TaskAppearance?>? _appearance;
        private HoverController? _hover;
        private bool _hoverEnabled = true, _initialized, _writable, _dragging;
        private bool _reportedInteraction;
        private ContextMenu? _menu;
        private TaskTile? _pressed;
        private TaskGroup? _atPress;
        private (TaskTile Tile, TaskGroup Group)? _middlePress;
        private Point _start;
        private Rect _dragOrigin;
        private JumpListPull? _pull;
        private double _pullThreshold;
        private string[]? _manualOrder;
        private readonly DragDwell<TaskTile> _dragDwell = new();
        public Action<nint>? Peek { get; init; }
        public Func<WindowSnapshot, IReadOnlyList<ThumbnailCommand>>? ThumbnailButtons { get; init; }
        public bool LastActiveClick { get; set; }

        public bool IsInteracting => _hover?.IsOpen == true || _menu?.IsOpen == true || _dragging;
        public event EventHandler? InteractionChanged;

        private void InteractionUpdated()
        {
            if (_reportedInteraction == IsInteracting) return;
            // Opening a different group or its menu can close the previous picker in
            // the same input event. Hold the bar continuously through that handoff.
            if (IsLoaded && !IsInteracting) Dispatcher.InvokeAsync(ReportInteraction);
            else ReportInteraction();
        }

        private void ReportInteraction()
        {
            if (_reportedInteraction == IsInteracting) return;
            _reportedInteraction = IsInteracting;
            InteractionChanged?.Invoke(this, EventArgs.Empty);
        }

        private void SetDragging(bool value)
        {
            if (_dragging == value) return;
            _dragging = value;
            InteractionUpdated();
        }

        public bool HoverEnabled
        {
            get => _hoverEnabled;
            set { _hoverEnabled = value; if (_hover != null) _hover.Enabled = value; }
        }

        public bool Vertical
        {
            get => Buttons.Orientation == Orientation.Vertical;
            set
            {
                Buttons.Orientation = value ? Orientation.Vertical : Orientation.Horizontal;
                Buttons.VerticalAlignment = value ? VerticalAlignment.Top : VerticalAlignment.Center;
                Viewport.VerticalScrollBarVisibility = value ? ScrollBarVisibility.Hidden : ScrollBarVisibility.Disabled;
                Viewport.HorizontalScrollBarVisibility = value ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Hidden;
                ResizeStrip();
            }
        }

        public SuperbarTaskStrip()
        {
            InitializeComponent();
            SizeChanged += (_, _) => ResizeStrip();
            Loaded += (_, _) =>
            {
                if (_hover != null || Window.GetWindow(this) is not { } owner) return;
                _hover = new(owner)
                {
                    Enabled = HoverEnabled, Peek = Peek,
                    OpenChanged = InteractionUpdated,
                    WindowMenu = (tile, target) => ShowTileMenu(tile, true, target)
                };
                foreach (var tile in _order) _hover.Attach(tile);
                PinsChanged += ReceivePins;
                OrderChanged += ReceiveOrder;
                _writable = TryAction(() => _pins = Store.Load());
                Refresh();
            };
            Unloaded += (_, _) =>
            {
                PinsChanged -= ReceivePins;
                OrderChanged -= ReceiveOrder;
                _hover?.Dispose();
                _hover = null;
                if (_menu != null) _menu.IsOpen = false;
                _menu = null;
                if (_pressed != null) FinishDrag(_pressed);
                _middlePress = null;
                _dragging = false;
                ReportInteraction();
                _dragDwell.Reset();
            };
        }

        public void SetWindows(IReadOnlyList<WindowSnapshot> windows, Func<TaskGroup, TaskAppearance?>? appearance = null)
        {
            _windows = windows;
            _history.Observe(windows);
            _appearance = appearance;
            Refresh();
        }

        private void Refresh()
        {
            var groups = _builder.Build(_pins, _windows);
            if (_manualOrder != null)
            {
                var remaining = groups.ToDictionary(g => g.Key);
                var sorted = new List<TaskGroup>();
                foreach (var key in _manualOrder)
                    if (remaining.Remove(key, out var group)) sorted.Add(group);
                sorted.AddRange(remaining.Values);
                _manualOrder = sorted.Select(g => g.Key).ToArray();
                groups = sorted;
            }
            Display(groups);
        }

        internal void Display(IReadOnlyList<TaskGroup> groups)
        {
            _applications = groups;
            ResizeStrip();
        }

        private void DisplaySlots(IReadOnlyList<TaskSlot> slots, double compact, double labelWidth)
        {
            var keep = slots.Select(s => s.Button.Key).ToHashSet();
            foreach (var tile in _order.Where(t => !keep.Contains(t.Group.Key)))
            {
                _live.Remove(tile.Group.Key);
                if (_middlePress?.Tile == tile) _middlePress = null;
                if (_pressed == tile)
                {
                    FinishDrag(tile);
                }
                // Collapsing a group must not leave a duplicate button during its exit.
                if (tile.Group.Windows.Any(w => slots.Any(s => s.Button.Windows.Any(t => t.Handle == w.Handle))))
                    Buttons.Children.Remove(tile);
                else
                    tile.AnimateExit(() => Buttons.Children.Remove(tile));
            }

            _order.Clear();
            int index = 0;
            foreach (var slot in slots)
            {
                var group = slot.Button;
                bool label = HasLabel(slot);
                double width = label ? labelWidth : compact;
                var currentAppearance = _appearance?.Invoke(group);
                if (!_live.TryGetValue(group.Key, out var tile))
                {
                    tile = new TaskTile(group, (Style)FindResource("SuperbarTile"), currentAppearance,
                        Vertical, SmallIcons, label, width, TaskScale)
                        { SkipEntrance = !_initialized, SlideButtons = SlideButtons };
                    _live.Add(group.Key, tile);
                    _hover?.Attach(tile);
                    tile.Click += ClickTile;
                    tile.PreviewMouseDown += PressTile;
                    tile.PreviewMouseMove += MoveTile;
                    tile.PreviewMouseUp += ReleaseTile;
                    tile.MouseLeave += (_, _) =>
                    {
                        // WPF buttons only capture the left button.
                        if (_middlePress?.Tile == tile) _middlePress = null;
                    };
                    tile.LostMouseCapture += (_, _) =>
                    {
                        if (_pressed != tile || !_dragging) return;
                        FinishDrag(tile);
                    };
                    tile.KeyDown += (_, e) =>
                    {
                        if (e.Key == Key.Escape && _dragging && _pressed == tile)
                        {
                            FinishDrag(tile);
                            e.Handled = true;
                            return;
                        }
                        if (e.Key == Key.Apps || (e.Key == Key.F10 && Keyboard.Modifiers == ModifierKeys.Shift))
                        {
                            ShowTileMenu(tile);
                            e.Handled = true;
                        }
                    };
                }
                else
                {
                    // The first expanded document and the idle pin reuse the app's tile.
                    // Cancel capture before updating it to a different click target.
                    if (_pressed == tile && _atPress != null && !SamePressTarget(_atPress, group, slot.Application))
                        FinishDrag(tile);
                    if (_middlePress is { } down && down.Tile == tile && !SamePressTarget(down.Group, group, slot.Application))
                        _middlePress = null;
                    tile.Configure(Vertical, SmallIcons, label, width, TaskScale);
                    tile.Update(group, currentAppearance);
                }
                tile.ApplicationGroup = slot.Application;
                _order.Add(tile);
                // A closing slot remains in the panel until its width reaches zero.
                while (index < Buttons.Children.Count && ((TaskTile)Buttons.Children[index]).Exiting) index++;
                if (index >= Buttons.Children.Count || Buttons.Children[index] != tile)
                {
                    Buttons.Children.Remove(tile);
                    Buttons.Children.Insert(index, tile);
                }
                index++;
            }
            _initialized |= IsLoaded;
        }

        public Rect? GetScreenRect(nint hwnd)
        {
            var tile = _order.Find(t => t.Group.Windows.Any(w => w.Handle == hwnd));
            if (tile == null || !tile.IsVisible || PresentationSource.FromVisual(tile) == null) return null;
            var bounds = new Rect(tile.PointToScreen(new Point()), tile.PointToScreen(new Point(tile.ActualWidth, tile.ActualHeight)));
            bounds.Intersect(new Rect(Viewport.PointToScreen(new Point()),
                Viewport.PointToScreen(new Point(Viewport.ActualWidth, Viewport.ActualHeight))));
            return bounds.IsEmpty || bounds.Width <= 0 || bounds.Height <= 0 ? null : bounds;
        }

        internal enum NumberAction { Select, Launch, Cycle, Forward, Backward }

        internal static NumberAction NumberCommand(bool shift, bool control, bool lastActiveClick,
            bool expanded, bool keyboardPicker)
        {
            // Shift reverses only an existing Win+number session for this application.
            // A click-opened picker and a passive hover are not keyboard sessions.
            bool cycle = expanded || (control ^ lastActiveClick);
            if (keyboardPicker && !cycle) return shift ? NumberAction.Backward : NumberAction.Forward;
            if (shift) return NumberAction.Launch;
            return cycle ? NumberAction.Cycle : NumberAction.Select;
        }

        public void InvokeIndex(int index, bool shift, bool control = false)
        {
            if ((uint)index >= _applications.Count) return;
            var tile = _live[_applications[index].Key];
            tile.BringIntoView();
            var action = NumberCommand(shift, control || Keyboard.Modifiers.HasFlag(ModifierKeys.Control),
                LastActiveClick, tile.ApplicationGroup.Windows.Count > tile.Group.Windows.Count,
                _hover?.HasKeyboardPicker(tile) == true);
            if (action is NumberAction.Forward or NumberAction.Backward &&
                _hover?.Navigate(tile, action == NumberAction.Backward) == true) return;
            Invoke(tile, action == NumberAction.Launch, action == NumberAction.Cycle,
                application: tile.ApplicationGroup);
        }

        private void PressTile(object sender, MouseButtonEventArgs e)
        {
            var tile = (TaskTile)sender;
            if (e.ChangedButton == MouseButton.Middle)
            {
                _middlePress = (tile, tile.Group);
                e.Handled = true;
                return;
            }
            if (e.ChangedButton != MouseButton.Left) return;
            SetDragging(false);
            _pressed = tile;
            _atPress = tile.Group;
            _start = e.GetPosition(Buttons);
            _dragOrigin = LayoutInformation.GetLayoutSlot(_pressed);
        }

        private PlacementMode MenuSide()
        {
            var centre = PointToScreen(new Point(ActualWidth / 2, ActualHeight / 2));
            return TaskDrag.Placement(centre, WindowPicker.WorkAreaFor(centre), Vertical);
        }

        private void MoveTile(object sender, MouseEventArgs e)
        {
            if (_pressed != sender || e.LeftButton != MouseButtonState.Pressed || _pressed is not { } source) return;
            var delta = e.GetPosition(Buttons) - _start;
            if (!_dragging)
            {
                double dx = 2 * SystemParameters.MinimumHorizontalDragDistance;
                double dy = 2 * SystemParameters.MinimumVerticalDragDistance;
                if (Math.Abs(delta.X) <= dx && Math.Abs(delta.Y) <= dy) return;
                SetDragging(true);
                _hover?.Dismiss();
                _pullThreshold = Vertical ? dx : dy;
                if (TaskDrag.Inward(MenuSide(), delta) > _pullThreshold)
                    _pull = new JumpListPull(CreateTileMenu(source, false, null));
                else
                {
                    Panel.SetZIndex(source, 1);
                    var transform = (TranslateTransform)source.RenderTransform;
                    transform.BeginAnimation(TranslateTransform.XProperty, null);
                    transform.BeginAnimation(TranslateTransform.YProperty, null);
                }
            }
            e.Handled = true;
            if (_pull != null)
            {
                _pull.Follow(TaskDrag.Inward(_pull.Menu.Placement, delta) - _pullThreshold);
                return;
            }
            var desired = _dragOrigin;
            desired.Offset(delta.X, delta.Y);
            var current = LayoutInformation.GetLayoutSlot(source);
            int from = _order.IndexOf(source);
            TaskTile? target = null;
            for (int i = 0; i < _order.Count; i++)
            {
                var candidate = _order[i];
                if (candidate.ApplicationGroup.Key == source.ApplicationGroup.Key ||
                    !TaskDrag.Crossed(current, desired, LayoutInformation.GetLayoutSlot(candidate), i > from, Vertical))
                    continue;
                target = candidate;
                if (i < from) break;
            }
            if (target != null) Reorder(source, target);
            var offset = desired.TopLeft - LayoutInformation.GetLayoutSlot(source).TopLeft;
            var slide = (TranslateTransform)source.RenderTransform;
            slide.X = offset.X;
            slide.Y = offset.Y;
        }

        private void FinishDrag(TaskTile tile)
        {
            _pressed = null;
            _atPress = null;
            if (_pull != null)
            {
                _pull.Dispose();
                _pull = null;
            }
            else if (_dragging)
            {
                var transform = (TranslateTransform)tile.RenderTransform;
                double remaining = Vertical ? transform.Y : transform.X;
                transform.X = transform.Y = 0;
                Panel.SetZIndex(tile, 0);
                tile.AnimateOffset(remaining);
            }
            SetDragging(false);
            if (tile.IsMouseCaptured) tile.ReleaseMouseCapture();
        }

        internal void Reorder(TaskTile source, TaskTile target)
        {
            // Uncombined windows of one application travel together. The captured
            // button and its siblings stay attached throughout the move.
            var groups = _applications.ToList();
            var from = groups.FindIndex(g => g.Key == source.ApplicationGroup.Key);
            var to = groups.FindIndex(g => g.Key == target.ApplicationGroup.Key);
            if (from == to || from < 0 || to < 0) return;
            var members = _order.ToLookup(t => t.ApplicationGroup.Key);
            var others = groups.GetRange(Math.Min(from, to), Math.Abs(to - from) + 1)
                .Where(g => g.Key != source.ApplicationGroup.Key).SelectMany(g => members[g.Key]).ToArray();
            var before = others.ToDictionary(t => t, t => t.TranslatePoint(new Point(), Buttons));
            groups.RemoveAt(from);
            groups.Insert(to, source.ApplicationGroup);
            _applications = groups;
            _manualOrder = groups.Select(g => g.Key).ToArray();
            _order.Clear();
            _order.AddRange(groups.SelectMany(g => members[g.Key]));
            foreach (var t in others) Buttons.Children.Remove(t);
            var block = members[source.ApplicationGroup.Key];
            int insert = from < to ? Buttons.Children.IndexOf(block.First()) : Buttons.Children.IndexOf(block.Last()) + 1;
            foreach (var t in others) Buttons.Children.Insert(insert++, t);
            Buttons.UpdateLayout();
            foreach (var t in others)
            {
                var offset = before[t] - t.TranslatePoint(new Point(), Buttons);
                t.AnimateOffset(Vertical ? offset.Y : offset.X);
            }
        }

        private void ReleaseTile(object sender, MouseButtonEventArgs e)
        {
            var tile = (TaskTile)sender;
            if (e.ChangedButton == MouseButton.Left && _dragging)
            {
                e.Handled = true;
                if (_pull != null)
                {
                    var requested = _pull.Menu;
                    bool open = TaskDrag.Inward(requested.Placement, e.GetPosition(Buttons) - _start) > _pullThreshold;
                    FinishDrag(tile);
                    if (open) OpenMenu(requested);
                    return;
                }
                FinishDrag(tile);
                var next = _order.Select(t => t.Group.Pin).OfType<PinnedApp>().ToArray();
                if (_writable && !next.SequenceEqual(_pins)) TryAction(() => Save(next));
                if (_manualOrder != null && Settings.Instance.CurrentMultiMon &&
                    Settings.Instance.CurrentMultiMonMode == MultiMonOption.AllTaskbars)
                    OrderChanged?.Invoke(_manualOrder);
            }
            else if (e.ChangedButton == MouseButton.Middle)
            {
                e.Handled = true;
                var down = _middlePress;
                _middlePress = null;
                if (down is not { } press || press.Tile != tile ||
                    !SamePressTarget(press.Group, tile.Group, tile.ApplicationGroup)) return;
                var action = MiddleClick(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));
                if (action == SuperbarMiddleAction.Launch) Invoke(tile, launch: true, cycle: false);
                else if (action == SuperbarMiddleAction.Close && MiddleCloseTarget(press.Group, tile.Group) is { } target)
                    DesktopWindows.SystemCommand(target, 0xf060);
            }
            else if (e.ChangedButton == MouseButton.Right)
            {
                e.Handled = true;
                ShowTileMenu(tile, Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));
            }
        }

        internal SuperbarMiddleAction MiddleClick(bool shift) => !shift ? MiddleAction : MiddleAction switch
        {
            SuperbarMiddleAction.Close => SuperbarMiddleAction.Launch,
            SuperbarMiddleAction.Launch => SuperbarMiddleAction.Close,
            _ => SuperbarMiddleAction.Nothing
        };

        private static WindowSnapshot? Representative(TaskGroup group) =>
            group.Windows.FirstOrDefault(w => w.IsActive) ?? group.Windows.FirstOrDefault();

        private static bool SameWindow(WindowSnapshot a, WindowSnapshot b) =>
            a.Handle == b.Handle && a.ProcessId == b.ProcessId;

        internal static bool SamePressTarget(TaskGroup before, TaskGroup button, TaskGroup application) =>
            before.Key == button.Key && (before.Windows.Count switch
            {
                0 => button.Windows.Count == 0,
                1 => button.Windows.Count == 1 && SameWindow(before.Windows[0], button.Windows[0]),
                // A combined button targets the entire app even when members join or leave.
                _ => button.Key == application.Key && button.Windows.Count > 0 &&
                     button.Windows.Count == application.Windows.Count
            });

        internal static WindowSnapshot? MiddleCloseTarget(TaskGroup before, TaskGroup button) =>
            Representative(before) is { } target && button.Windows.Any(w => SameWindow(w, target)) ? target : null;

        private void ClickTile(object sender, RoutedEventArgs args)
        {
            var tile = (TaskTile)sender;
            var down = _pressed == tile ? _atPress : null;
            _pressed = null;
            _atPress = null;
            if (down != null && !SamePressTarget(down, tile.Group, tile.ApplicationGroup)) return;
            Invoke(tile, Keyboard.Modifiers.HasFlag(ModifierKeys.Shift),
                Keyboard.Modifiers.HasFlag(ModifierKeys.Control) ^ LastActiveClick,
                down?.Windows.Count == 1 ? down.Windows[0] : null);
        }

        private static string? LaunchPath(TaskGroup group)
        {
            if (group.Pin != null) return group.Pin.LaunchPath;
            if (JumpList.PackagedId(group) != null) return null;
            var path = group.Windows.FirstOrDefault()?.ExePath;
            return path != null && Path.IsPathFullyQualified(path) &&
                !string.Equals(Path.GetFileName(path), "ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase) &&
                path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? path : null;
        }

        private void Launch(TaskGroup group)
        {
            if (LaunchPath(group) is { } path)
                TryAction(() => Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose());
            else if (JumpList.PackagedId(group) is { } appId)
                TryAction(() => JumpList.ActivatePackage(appId));
        }

        private void Invoke(TaskTile tile, bool launch, bool cycle, WindowSnapshot? pressedWindow = null,
            TaskGroup? application = null)
        {
            var group = application ?? tile.Group;
            var list = group.Windows;
            if (launch || !cycle || list.Count < 2) _history.Reset();
            if (list.Count > 1 && !cycle && !launch) { _hover?.Open(tile, viaHotkey: application != null); return; }
            _hover?.Dismiss();
            if (launch || list.Count == 0) Launch(tile.ApplicationGroup);
            else if (list.Count == 1) DesktopWindows.Toggle(pressedWindow ?? list[0]);
            else if (_history.Next(group) is { } selected)
            {
                if (application != null && tile.Group.Windows.Count == 1)
                    _order.Find(t => t.Group.Windows.Any(w => SameWindow(w, selected)))?.BringIntoView();
                if (!DesktopWindows.Toggle(selected, minimizeActive: false)) _history.Reset();
            }
        }

        private void ShowTileMenu(TaskTile tile, bool traditional = false, WindowSnapshot? target = null) =>
            OpenMenu(CreateTileMenu(tile, traditional, target));

        private void OpenMenu(ContextMenu requested)
        {
            _hover?.Dismiss();
            if (_menu != null) _menu.IsOpen = false;
            _menu = requested;
            if (requested.CustomPopupPlacementCallback != null) requested.Placement = PlacementMode.Custom;
            _menu.IsOpen = true;
            InteractionUpdated();
        }

        private ContextMenu CreateTileMenu(TaskTile tile, bool traditional, WindowSnapshot? target)
        {
            var application = tile.ApplicationGroup;
            var group = tile.Group with { Pin = tile.ApplicationGroup.Pin };
            if (target != null) group = group with { Windows = [target] };
            var result = new ContextMenu
            {
                PlacementTarget = this,
                Placement = target != null ? PlacementMode.MousePoint : MenuSide()
            };
            if (target == null)
            {
                var origin = tile.TranslatePoint(new Point(), this);
                result.PlacementRectangle = Vertical
                    ? new Rect(0, origin.Y, ActualWidth, tile.ActualHeight)
                    : new Rect(origin.X, 0, tile.ActualWidth, ActualHeight);
            }
            if (!traditional && TryFindResource("Win7Aero") is true) Aero.AeroJumpList.Apply(result);
            result.Closed += (sender, _) =>
            {
                if (_menu != sender) return;
                _menu = null;
                InteractionUpdated();
            };
            MenuItem Add(string label, Action action, bool enabled = true, object? icon = null)
            {
                var item = new MenuItem { Header = label, IsEnabled = enabled, Icon = icon };
                item.Click += (_, _) => TryAction(action);
                result.Items.Add(item);
                return item;
            }
            void AddLaunch(string fallback)
            {
                var label = application.Pin != tile.Group.Pin ? fallback : tile.ProgramName ?? fallback;
                var item = Add(label.Replace("_", "__"), () => Launch(application), icon: tile.DisplayIcon);
                // A window can set its relaunch properties after its tile was created.
                result.Opened += (sender, args) => _ = ApplicationName.UpdateAsync(result.Dispatcher, name =>
                {
                    if (result.IsOpen) item.Header = name.Replace("_", "__");
                }, application.Pin, application.AppId, application.Windows.FirstOrDefault());
            }
            if (traditional && group.Windows.Count > 0)
            {
                void Command(string text, int message) => Add(text, () =>
                {
                    foreach (var w in group.Windows) DesktopWindows.SystemCommand(w, message);
                });
                bool multiple = group.Windows.Count > 1;
                Command(multiple ? LocalizedText.Get("superbar_restore_all") : LocalizedText.Get("restore"), 0xf120);
                if (!multiple)
                {
                    Command(LocalizedText.Get("move"), 0xf010);
                    Command(LocalizedText.Get("size"), 0xf000);
                }
                Command(multiple ? LocalizedText.Get("superbar_minimize_all") : LocalizedText.Get("minimize"), 0xf020);
                Command(multiple ? LocalizedText.Get("superbar_maximize_all") : LocalizedText.Get("maximize"), 0xf030);
            }
            else if (LaunchPath(application) is { } path)
            {
                AddLaunch(application.Pin?.DisplayName ?? (JumpList.IsExplorer(application)
                    ? LocalizedText.Get("superbar_explorer") : Path.GetFileNameWithoutExtension(path)));
                var pinIcon = result.TryFindResource(group.Pin == null ? "JumpPin" : "JumpUnpin");
                if (group.Pin is { } pin)
                    Add(LocalizedText.Get("superbar_unpin_taskbar"), () => Save(_pins.Where(p => p.Id != pin.Id).ToArray()), _writable, pinIcon);
                else
                    Add(LocalizedText.Get("superbar_pin_taskbar"), () => Pin(path, application.AppId), _writable, pinIcon);
            }
            else if (JumpList.PackagedId(application) is { } id)
                AddLaunch(id.Split('!')[0].Split('_')[0]);
            if (result.Items.Count == 0) Add(LocalizedText.Get("superbar_choose_program"), ChoosePin, _writable);
            if (group.Windows.Count > 0)
            {
                if (traditional) result.Items.Add(new Separator());
                if (group.Windows.Count == 1 && EndTaskRequested is { } end)
                    Add(LocalizedText.Get("end_task"), () => end(group.Windows[0]));
                Add(group.Windows.Count == 1 ? LocalizedText.Get("superbar_close_window") : LocalizedText.Get("superbar_close_all"), () =>
                {
                    foreach (var w in group.Windows)
                        DesktopWindows.SystemCommand(w, 0xf060);
                }, icon: result.TryFindResource("JumpClose"));
            }
            if (!traditional) JumpList.Populate(result, application);
            return result;
        }

        public void ChoosePin()
        {
            var dialog = new OpenFileDialog { Title = LocalizedText.Get("superbar_pin_program"),
                Filter = LocalizedText.Get("superbar_pin_filter"), DereferenceLinks = false };
            if (_writable && dialog.ShowDialog(Window.GetWindow(this)) == true) TryAction(() => Pin(dialog.FileName));
        }

        private void Pin(string path, string? id = null)
        {
            if (_pins.Any(p => p.LaunchPath.Equals(path, StringComparison.OrdinalIgnoreCase) && (id == null || p.AppId == id))) return;
            var app = PinStore.FromFile(path);
            Save([.._pins, app with { AppId = id ?? app.AppId }]);
        }

        private void Save(IReadOnlyList<PinnedApp> next)
        {
            if (!_writable) return;
            Store.Save(next);
            PinsChanged?.Invoke(next);
        }

        private void ReceiveOrder(string[] order)
        {
            if (ReferenceEquals(_manualOrder, order)) return;
            _manualOrder = order;
            Refresh();
        }

        private void ReceivePins(IReadOnlyList<PinnedApp> next)
        {
            if (!_order.Select(t => t.Group.Pin).OfType<PinnedApp>().SequenceEqual(next)) _manualOrder = null;
            _pins = next;
            Refresh();
        }

        private bool TryAction(Action action)
        {
            try { action(); return true; }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException
                                       or COMException or Win32Exception or ArgumentException)
            {
                MessageBox.Show(Window.GetWindow(this), ex.Message, "Superbar", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }
        }

        private static string? DroppedPath(DragEventArgs e) =>
            e.Data.GetData(DataFormats.FileDrop, false) is string[] { Length: 1 } files &&
            Path.GetExtension(files[0]).ToLowerInvariant() is ".exe" or ".lnk" ? files[0] : null;

        private void DragOverGroup(object sender, DragEventArgs e)
        {
            var tile = _order.Find(t => t.Group.Windows.Count != 0 && new Rect(t.RenderSize).Contains(e.GetPosition(t)));
            if (tile == null) _dragDwell.Reset();
            else if (_dragDwell.Ready(tile, Environment.TickCount64, (long)SystemParameters.MouseHoverTime.TotalMilliseconds))
            {
                if (tile.Group.Windows.Count > 1) _hover?.ShowDuringDrag(tile);
                else DesktopWindows.Toggle(tile.Group.Windows[0], minimizeActive: false);
            }
            e.Effects = _writable && DroppedPath(e) != null ? e.AllowedEffects & DragDropEffects.Link : DragDropEffects.None;
            e.Handled = true;
        }

        private void DragLeaveGroup(object sender, DragEventArgs e)
        {
            _dragDwell.Reset();
            _hover?.EndDrag();
        }

        private void DropGroup(object sender, DragEventArgs e)
        {
            DragLeaveGroup(sender, e);
            e.Handled = true;
            e.Effects = _writable && DroppedPath(e) != null ? e.AllowedEffects & DragDropEffects.Link : DragDropEffects.None;
            if (e.Effects == DragDropEffects.Link && DroppedPath(e) is { } path) TryAction(() => Pin(path));
        }

        private void ScrollGroups(object sender, MouseWheelEventArgs e)
        {
            if (WheelSwitch && !Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) &&
                _order.Find(t => t.IsMouseOver) is { } tile && Representative(tile.Group) is { } window)
            {
                _hover?.Dismiss();
                if (e.Delta > 0) DesktopWindows.Toggle(window, minimizeActive: false);
                else if (e.Delta < 0) DesktopWindows.SystemCommand(window, 0xf020);
            }
            else if (Vertical) Viewport.ScrollToVerticalOffset(Viewport.VerticalOffset - Math.Sign(e.Delta) * RowHeight * 2);
            else Viewport.ScrollToHorizontalOffset(Viewport.HorizontalOffset - Math.Sign(e.Delta) * CompactWidth * 2);
            e.Handled = true;
        }
    }
}
