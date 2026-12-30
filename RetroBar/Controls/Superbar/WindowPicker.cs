#nullable enable
using RetroBar.Controls.Aero;
using RetroBar.Utilities;
using RetroBar.Utilities.Superbar;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace RetroBar.Controls.Superbar
{
    internal sealed partial class WindowPicker : Window
    {
        private const int SlotWidth = 180, SlotHeight = 110;
        private const int CardMarginX = 18, CardMarginY = 41;
        private const int ListRowHeight = 39;
        private readonly int _thumbnailLimit = Math.Clamp(HoverController.ReadSetting("NumThumbnails", 16, "Taskband"), 1, 32);
        private FrameworkElement _anchor;
        private readonly SuperbarTaskStrip? _strip;
        private readonly List<WindowSnapshot> _targets;
        // Keep fractional card widths before, during and after a transition.
        // Per-card layout rounding shifts the last thumbnail at fractional DPI.
        private readonly Grid _glass = new() { ClipToBounds = true, Opacity = 0, UseLayoutRounding = false };
        private Border _frame = new();
        private readonly List<ThumbnailSlot> _slots = new();
        private readonly record struct PickerItem(Grid Area, Button Select, Button Close, WindowSnapshot Target,
            TextBlock Title, UIElement Active);
        private readonly List<PickerItem> _items = new();
        private readonly PeekState _live;
        private readonly Dictionary<string, ImageSource?> _icons = new(StringComparer.OrdinalIgnoreCase);
        private readonly DispatcherTimer _dwell = new();
        private readonly DispatcherTimer _scroll = new() { Interval = TimeSpan.FromMilliseconds(250) };
        private ScrollViewer? _listViewer;
        private int _scrollDirection;
        private readonly DispatcherTimer _check = new() { Interval = TimeSpan.FromMilliseconds(50) };
        private readonly bool _passive;
        private readonly MiddleGesture _middle = new();
        private Selection _selection = new(0);
        private HwndSource? _source;
        private bool _previewsEnabled, _verticalLayout, _closing, _fading, _pointerEntered;
        private bool _layoutQueued, _rebuildPending;
        private long? _deactivatedAt;
        private Rect _work;
        private int _tick;

        internal Action<nint>? Peek { get => _live.Callback; set => _live.Callback = _previewsEnabled ? value : null; }

        internal void SetPreviewMode(bool enabled, Action<nint>? peek)
        {
            if (IsFading) return;
            ClearPeek();
            _previewsEnabled = enabled;
            Peek = peek;
            QueueLayout(rebuild: true);
        }
        internal Action<WindowSnapshot>? WindowMenu { get; set; }
        private readonly DragDwell<Grid> _dragDwell = new();
        internal void ClearPeek()
        {
            _dwell.Stop();
            _live.Clear();
        }
        internal bool IsFading => _fading || _closing;
        internal event EventHandler? PointerLeft;
        internal bool PointerInside => !IsFading && IsVisible && _source is { IsDisposed: false } &&
            GetCursorPos(out var pt) && WindowFromPoint(pt) == _source.Handle;

        internal WindowPicker(Window owner, FrameworkElement anchor, IReadOnlyList<WindowSnapshot> windows,
            bool passive, int liveDelay = 250, bool previewsEnabled = true)
        {
            _anchor = anchor;
            for (DependencyObject? parent = anchor; parent != null; parent = VisualTreeHelper.GetParent(parent))
            {
                if (parent is not SuperbarTaskStrip ancestor) continue;
                _strip = ancestor;
                break;
            }
            _passive = passive;
            _previewsEnabled = previewsEnabled;
            _live = new PeekState(liveDelay);
            _scroll.Tick += (_, _) => ScrollList(_scrollDirection);
            _dwell.Interval = TimeSpan.FromMilliseconds(liveDelay);
            _dwell.Tick += (_, _) =>
            {
                _dwell.Stop();
                if (PointerInside && _live.Target is { } target && CanInvoke(target)) _live.Tick(Environment.TickCount64);
                else ClearPeek();
            };
            _targets = windows.ToList();
            Title = LocalizedText.Get("superbar_select_window");
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            ShowActivated = !passive;
            Focusable = !passive;
            SizeToContent = SizeToContent.WidthAndHeight;
            // CenterOwner reapplies the owner's centre after WPF's first SizeToContent
            // pass, overwriting even a successful native move from Loaded.
            WindowStartupLocation = WindowStartupLocation.Manual;
            UseLayoutRounding = true;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            FontFamily = new FontFamily("Segoe UI, Microsoft YaHei UI");
            FontSize = 12;
            if (new WindowInteropHelper(owner).Handle != IntPtr.Zero) Owner = owner;

            _frame.Padding = new Thickness(6);
            _glass.Children.Add(_frame);
            Content = _glass;
            BuildContent();
            SourceInitialized += (_, _) =>
            {
                // WPF may have run the initial layout and dismissed a picker for
                // a disappearing anchor before SourceInitialized is delivered.
                nint hwnd = new WindowInteropHelper(this).Handle;
                if (hwnd == 0 || IsFading) return;
                ConfigureWindow(hwnd);
                if (anchor.TryFindResource("Win7Aero") is true) _background = new AeroGlass(this, _glass);
                else _glass.Background = SystemColors.WindowBrush;
                if (!anchor.IsVisible) return;
                // Move the hidden HWND onto the anchor monitor before it can be painted.
                _glass.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                var dpi = VisualTreeHelper.GetDpi(anchor);
                PositionAtButton(new Size(Math.Ceiling(_glass.DesiredSize.Width * dpi.DpiScaleX),
                    Math.Ceiling(_glass.DesiredSize.Height * dpi.DpiScaleY)));
            };
            ContentRendered += (_, _) =>
            {
                PositionAtButton();
                RevealFrame();
            };
            SizeChanged += (_, _) => { if (!Morphing) QueueLayout(); };
            Loaded += (_, _) =>
            {
                if (!CheckTargets()) return;
                ArrangePicker();
                if (IsFading) return;
                _check.Start();
            };
            _check.Tick += (_, _) =>
            {
                // The hover popup must not take keyboard focus just to receive Escape.
                if ((passive && GetAsyncKeyState(KeyInterop.VirtualKeyFromKey(Key.Escape)) < 0) ||
                    (_deactivatedAt is long when && Environment.TickCount64 - when >= 300 && !anchor.IsMouseCaptured))
                    FadeOut();
                else
                {
                    if (++_tick % 4 == 0)
                    {
                        RevealFrame();
                        if (!CheckTargets()) return;
                        if (!_layoutQueued && !_rebuildPending && !Morphing) RefreshThumbnails(force: false);
                    }
                    // Scrolling, reordering and closing a neighbouring slot can move
                    // the button without moving its containing window.
                    if (!_layoutQueued) PositionAtButton();
                    if (_pointerEntered && !PointerInside) LeavePicker();
                    if (_live.Target is { } target)
                    {
                        if (CanInvoke(target)) _live.Tick(Environment.TickCount64);
                        else ClearPeek();
                    }
                }
            };
            MouseEnter += (_, _) => _pointerEntered = true;
            MouseLeave += (_, _) => LeavePicker();
            PreviewMouseDown += Press;
            PreviewMouseUp += ReleasePress;
            LostMouseCapture += (_, e) => { if (e.OriginalSource == this) _middle.Cancel(); };
            PreviewMouseWheel += (_, _) => ClearPeek();
            PreviewMouseMove += TrackItem;
            DpiChanged += (_, e) =>
            {
                // Image.DpiChanged bubbles while the icon is first measured. Rebuilding
                // on that event would replace the entire strip during every layout pass.
                if (IsFading || e.OriginalSource != this) return;
                // WM_DPICHANGED can run synchronously inside SetWindowPos. Rebuild after
                // WPF adopts the new DPI, outside any iteration over thumbnail slots.
                QueueLayout(rebuild: true);
            };
            PreviewKeyDown += PickerKeyDown;
            Activated += (_, _) =>
            {
                _deactivatedAt = null;
                if (IsLoaded) FocusSelection();
            };
            Deactivated += (_, _) =>
            {
                if (passive || IsFading) return;
                // On a second click, Deactivated precedes both owner activation and
                // Button.Click. Give the toggle the same grace period as mouse leave.
                if (anchor is TaskTile tile && HoverController.PointerOver(tile))
                    _deactivatedAt = Environment.TickCount64;
                else if (IsVisible) FadeOut();
            };
            Closing += (_, _) => Stop();
            Closed += (_, _) =>
            {
                Stop(); // Closing can be skipped when the owner closes.
                if (_source is { IsDisposed: false }) _source.RemoveHook(Message);
                _source = null;
                BeginAnimation(AlphaProperty, null);
            };
        }

        private void Stop()
        {
            if (_closing) return;
            _closing = true;
            EndMorph();
            CancelPress();
            ClearPeek();
            StopScrolling();
            _check.Stop();
            SetAlpha(0);
            Release();
        }

        private static bool SameTarget(WindowSnapshot a, WindowSnapshot b) =>
            a.Handle == b.Handle && a.ProcessId == b.ProcessId;

        internal sealed class MiddleGesture
        {
            private WindowSnapshot? _down;

            internal void Press(WindowSnapshot target) => _down = target;
            internal void Cancel() => _down = null;

            internal WindowSnapshot? Release(WindowSnapshot? hit)
            {
                var original = _down;
                _down = null;
                return original != null && hit != null && SameTarget(original, hit) ? original : null;
            }
        }

        private WindowSnapshot? HitItem(MouseEventArgs e) =>
            InputHitTest(e.GetPosition(this)) is Visual hit
                ? _items.Find(item => item.Area == hit || item.Area.IsAncestorOf(hit)).Target : null;

        private void Press(object sender, MouseButtonEventArgs e)
        {
            ClearPeek();
            if (e.ChangedButton != MouseButton.Middle || IsFading) return;
            e.Handled = true;
            CancelPress();
            if (HitItem(e) is { } hit && Mouse.Capture(this, CaptureMode.SubTree)) _middle.Press(hit);
        }

        private void ReleasePress(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Middle) return;
            e.Handled = true;
            var target = _middle.Release(PointerInside ? HitItem(e) : null);
            CancelPress();
            if (target != null) RequestClose(target);
        }

        private void CancelPress()
        {
            _middle.Cancel();
            if (Mouse.Captured == this) ReleaseMouseCapture();
        }

        private void TrackItem(object sender, MouseEventArgs e)
        {
            if (IsFading) return;
            // Test once per pointer move instead of clearing on an individual card's
            // MouseLeave. Adjacent cards share a live preview without a second delay.
            var item = _items.Find(x => x.Area.IsMouseOver);
            bool released = e.LeftButton == MouseButtonState.Released && e.MiddleButton == MouseButtonState.Released &&
                e.RightButton == MouseButtonState.Released;
            bool onToolbar = _toolbars.Any(bar => bar.Panel.IsMouseOver);
            if (!_passive && IsActive && released && item.Target != null && !item.Select.IsKeyboardFocused &&
                !item.Close.IsMouseOver && !onToolbar)
                item.Select.Focus();
            if (Peek == null) return;
            if (item.Target == null || item.Close.IsMouseOver || onToolbar || !released ||
                (item.Target != _live.Target && !CanInvoke(item.Target)))
            {
                ClearPeek();
                return;
            }
            if (_live.Move(item.Target, PointToScreen(e.GetPosition(this)), Environment.TickCount64))
            {
                _dwell.Stop();
                _dwell.Start();
            }
        }

        private void LeavePicker()
        {
            if (!_pointerEntered) return;
            _pointerEntered = false;
            ClearPeek();
            StopScrolling();
            PointerLeft?.Invoke(this, EventArgs.Empty);
        }

        // Timer 2006 in the Windows 7 thumbnail window controls the initial Peek delay.
        internal sealed class PeekState(int delay)
        {
            private Action<nint>? _callback;
            private bool _active;
            private Point _origin;
            private long _due;
            internal WindowSnapshot? Target { get; private set; }
            internal Action<nint>? Callback
            {
                get => _callback;
                set
                {
                    if (value == _callback) return;
                    Clear();
                    _callback = value;
                }
            }

            // True when the one-shot preview timer needs to be (re)armed.
            internal bool Move(WindowSnapshot target, Point point, long now)
            {
                if (_callback == null) return false;
                // _IgnoreCurPosHover inflates a screen point by five physical pixels.
                // PtInRect includes the left/top edges and excludes the right/bottom.
                if (target == Target && (_active ||
                    (point.X >= _origin.X - 5 && point.X < _origin.X + 5 &&
                     point.Y >= _origin.Y - 5 && point.Y < _origin.Y + 5))) return false;
                Target = target;
                _origin = point;
                _due = now + delay;
                if (_active) _callback(target.Handle);
                else Tick(now);
                return !_active && Target != null;
            }

            internal void Tick(long now)
            {
                if (_active || Target == null || _callback == null || now < _due) return;
                _active = true;
                _callback(Target.Handle);
            }

            internal void Clear()
            {
                Target = null;
                if (!_active) return;
                _active = false;
                _callback?.Invoke(0);
            }
        }

        private nint Message(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
        {
            if (msg == 0x0021 /* WM_MOUSEACTIVATE */ && (_passive || IsFading))
            {
                handled = true;
                return 3; // MA_NOACTIVATE still delivers the click to the preview.
            }
            if (msg == 0x0084 /* WM_NCHITTEST */ && IsFading)
            {
                handled = true;
                return -1; // HTTRANSPARENT for the new picker or the underlying strip.
            }
            // Native leave can arrive after a very fast exit and re-entry.
            if (msg is 0x02A3 or 0x02A2 && !PointerInside) LeavePicker();
            return 0;
        }

        private void ConfigureWindow(nint hwnd)
        {
            _source = HwndSource.FromHwnd(hwnd);
            _source?.AddHook(Message);
            DwmSetWindowAttribute(hwnd, 3 /* DWMWA_TRANSITIONS_FORCEDISABLED */, 1, sizeof(int));
            // DWM treats the picker as a separate top-level window from the AppBar.
            // Keep its live thumbnails and toolbar on screen while peeking a target.
            DwmSetWindowAttribute(hwnd, 12 /* DWMWA_EXCLUDED_FROM_PEEK */, 1, sizeof(int));
            if (_passive)
            {
                const int exStyle = -20, noActivate = 0x08000000;
                SetWindowLongW(hwnd, exStyle, GetWindowLongW(hwnd, exStyle) | noActivate);
            }
        }

        private bool CheckTargets()
        {
            if (_closing || _fading) return false;
            if (!_anchor.IsVisible || !_anchor.IsHitTestVisible)
            {
                FadeOut();
                return false;
            }
            bool changed = _targets.RemoveAll(w => !DesktopWindows.IsCurrent(w)) != 0;
            if (_anchor is TaskTile tile)
            {
                var members = tile.Group.Windows;
                changed |= _targets.RemoveAll(old => !members.Any(w =>
                    w.Handle == old.Handle && w.ProcessId == old.ProcessId)) != 0;
                foreach (var member in members)
                {
                    int index = _targets.FindIndex(w => w.Handle == member.Handle);
                    if (index < 0)
                    {
                        if (!DesktopWindows.IsCurrent(member)) continue;
                        _targets.Add(member);
                        changed = true;
                    }
                    else if (_targets[index] != member)
                    {
                        _targets[index] = member;
                        // Preserve focus, Peek state and DWM registrations on title changes.
                        if (changed || _rebuildPending) continue;
                        var item = _items[index];
                        if (item.Title.Text != member.Title)
                        {
                            item.Title.Text = member.Title;
                            AutomationProperties.SetName(item.Select, member.Title);
                            AutomationProperties.SetName(item.Close, LocalizedText.Format("superbar_close_named", member.Title));
                        }
                        item.Active.Opacity = member.IsActive ? .7 : 0;
                    }
                }
            }
            if (!changed && _targets.Count > 0)
            {
                if (!_rebuildPending && !Morphing) UpdateToolbars();
                return true;
            }
            if (_targets.Count == 0)
            {
                FadeOut();
                return false;
            }
            QueueLayout(rebuild: true);
            return true;
        }

        private bool CanInvoke(WindowSnapshot window) =>
            !IsFading && (_anchor is not TaskTile tile || tile.Group.Windows.Any(w => SameTarget(w, window))) &&
            DesktopWindows.IsCurrent(window);

        private void RequestClose(WindowSnapshot window)
        {
            ClearPeek();
            // Never infer a close target from a title, a button index or the active process.
            if (window.ProcessId != 0 && window.ProcessId != Environment.ProcessId && CanInvoke(window))
                PostMessageW(window.Handle, 0x0010 /* WM_CLOSE */, 0, 0);
        }

        private void Choose(WindowSnapshot window)
        {
            if (!CanInvoke(window)) return;
            FadeOut();
            DesktopWindows.Toggle(window, minimizeActive: false);
        }

        private (Size Slot, double Toolbar, double WorkWidth, double WorkHeight) MeasureGroup(
            IReadOnlyList<WindowSnapshot> windows, DpiScale dpi)
        {
            double width = Math.Max(1, _work.Width / dpi.DpiScaleX - 24);
            double height = Math.Max(1, _work.Height / dpi.DpiScaleY - 24);
            var bars = windows.Count(w => Commands(w).Any(b => b.Visible));
            double toolbar = ToolbarHeight * (_verticalLayout ? bars : Math.Min(1, bars));
            height -= toolbar;
            var slot = _previewsEnabled ? ThumbnailSize(windows.Count, width, height,
                _verticalLayout, _thumbnailLimit) : Size.Empty;
            return (slot, toolbar, width, height);
        }

        private void BuildContent()
        {
            CancelPress();
            if ((uint)_selection.Index < _items.Count)
                _selection = _selection.Restore(_items[_selection.Index].Target, _targets);
            ClearPeek();
            StopScrolling();
            _listViewer = null;
            Release();
            _slots.Clear();
            _items.Clear();
            _toolbars.Clear();
            _work = WorkAreaFor(TryAnchorBounds(out var bounds, out _verticalLayout) ? Center(bounds) : new Point());
            var dpi = VisualTreeHelper.GetDpi(_anchor);
            var (slotSize, _, workWidth, workHeight) = MeasureGroup(_targets, dpi);
            bool cards = !slotSize.IsEmpty;
            if (_glass.Children.Count > 1) _glass.Children.RemoveAt(0);
            _glass.Children.Insert(0, new PickerPlate(1, vertical: _verticalLayout || !cards));
            var panel = new StackPanel
            {
                Orientation = cards && !_verticalLayout ? Orientation.Horizontal : Orientation.Vertical
            };
            KeyboardNavigation.SetDirectionalNavigation(panel, KeyboardNavigationMode.Cycle);
            KeyboardNavigation.SetTabNavigation(panel, KeyboardNavigationMode.Cycle);
            foreach (var snapshot in _targets)
                panel.Children.Add(CreateItem(snapshot, slotSize));
            _frame.Child = cards ? panel : BuildList(panel, Math.Min(350, workWidth), Math.Min(500, workHeight));
        }

        // _CanShowThumbnails and _CalcThumbnailScale shrink only the content.
        // Keep the title, button, margins and spacing legible even at half size.
        internal static Size ThumbnailSize(int count, double width, double height, bool vertical, int limit = 16)
        {
            if (count < 1 || count > limit) return Size.Empty;
            double maxWidth = width / (vertical ? 1 : count) - CardMarginX;
            double maxHeight = height / (vertical ? count : 1) - CardMarginY;
            double scale = Math.Min(1, Math.Min(maxWidth / SlotWidth, maxHeight / SlotHeight));
            if (scale < .5) return Size.Empty;
            return new Size(Math.Floor(SlotWidth * scale), Math.Floor(SlotHeight * scale));
        }

        private FrameworkElement BuildList(StackPanel panel, double width, double height)
        {
            var viewer = _listViewer = new ScrollViewer
            {
                Content = panel, Width = width, MaxHeight = height,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
                Focusable = false
            };
            viewer.ScrollChanged += (_, _) => ClearPeek();
            if (_targets.Count * ListRowHeight <= height) return viewer;

            var box = new DockPanel { Width = width, MaxHeight = height };
            var up = AddArrow(-1, Dock.Top);
            var down = AddArrow(1, Dock.Bottom);
            box.Children.Add(viewer);
            viewer.ScrollChanged += (_, _) =>
            {
                up.IsEnabled = viewer.VerticalOffset > .5;
                down.IsEnabled = viewer.ScrollableHeight - viewer.VerticalOffset > .5;
                if (_scrollDirection < 0 && !up.IsEnabled || _scrollDirection > 0 && !down.IsEnabled)
                    StopScrolling();
            };
            return box;

            PickerScrollArrow AddArrow(int direction, Dock edge)
            {
                var arrow = new PickerScrollArrow(direction < 0)
                {
                    Template = PlainButton, Height = 18, Focusable = false, AllowDrop = true
                };
                DockPanel.SetDock(arrow, edge);
                box.Children.Add(arrow);
                AutomationProperties.SetName(arrow, direction < 0 ? LocalizedText.Get("superbar_scroll_up") : LocalizedText.Get("superbar_scroll_down"));
                arrow.Click += (_, _) => ScrollList(direction);
                arrow.MouseEnter += (_, _) => BeginScrolling(direction);
                arrow.MouseLeave += (_, _) => StopScrolling();
                arrow.DragEnter += (_, _) => BeginScrolling(direction);
                arrow.DragLeave += (_, _) => StopScrolling();
                arrow.Drop += (_, _) => StopScrolling();
                return arrow;
            }
        }

        private void BeginScrolling(int direction)
        {
            if (IsFading) return;
            ClearPeek();
            _scroll.Stop();
            _scrollDirection = direction;
            _scroll.Start();
        }

        private void StopScrolling()
        {
            _scroll.Stop();
            _scrollDirection = 0;
        }

        private void ScrollList(int direction)
        {
            if (IsFading || _listViewer == null || _items.Count == 0) return;
            ClearPeek();
            double step = Math.Max(1, _items[0].Area.ActualHeight);
            _listViewer.ScrollToVerticalOffset(_listViewer.VerticalOffset + direction * step);
        }

        // The stock theme draws an opaque Windows button over the glass on hover.
        private static readonly ControlTemplate PlainButton = new(typeof(Button))
        {
            VisualTree = new FrameworkElementFactory(typeof(ContentPresenter))
        };

        private Button CloseButton(WindowSnapshot snapshot, bool card)
        {
            var button = new PickerCloseButton
            {
                // Match the right edge of the thumbnail and the vertical centre of the caption.
                Margin = card ? new Thickness(0, 12, 9, 0) : new Thickness(0, 0, 8, 0),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = card ? VerticalAlignment.Top : VerticalAlignment.Center,
                Focusable = !_passive, IsEnabled = snapshot.ProcessId != 0 && snapshot.ProcessId != Environment.ProcessId
            };
            AutomationProperties.SetName(button, LocalizedText.Format("superbar_close_named", snapshot.Title));
            // The Win7 left-click path checks both enter and exit animations.
            // Middle-click is handled independently by the whole item.
            button.Click += (_, _) => { if (!Morphing && _glass.Opacity >= 1) RequestClose(snapshot); };
            return button;
        }

        private FrameworkElement CreateItem(WindowSnapshot snapshot, Size slotSize)
        {
            bool card = !slotSize.IsEmpty;
            var body = new StackPanel();
            var heading = new DockPanel { Margin = new Thickness(2, 1, 19, 3), Height = 19 };
            if (_previewsEnabled)
            {
                ImageSource? icon = null;
                if (snapshot.ExePath is { Length: > 0 } path && !_icons.TryGetValue(path, out icon))
                    _icons[path] = icon = TaskIcon.Read(path);
                icon ??= (_anchor as TaskTile)?.DisplayIcon;
                if (icon != null)
                    heading.Children.Add(new Image { Width = 16, Height = 16, Source = icon, Margin = new Thickness(0, 0, 5, 0) });
            }
            var title = new TextBlock
            {
                Text = snapshot.Title, TextTrimming = TextTrimming.CharacterEllipsis,
                Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center
            };
            heading.Children.Add(title);
            body.Children.Add(heading);
            if (card)
            {
                var slot = new ThumbnailSlot(snapshot.Handle)
                {
                    Width = slotSize.Width, Height = slotSize.Height, Margin = new Thickness(0, 2, 0, 0)
                };
                _slots.Add(slot);
                body.Children.Add(slot);
            }
            var face = new Grid { Background = Brushes.Transparent };
            var active = new PickerPlate(3, 2) { Opacity = snapshot.IsActive ? .7 : 0 };
            face.Children.Add(active);
            var highlight = new PickerPlate(3) { Opacity = 0 };
            face.Children.Add(highlight);
            body.Margin = new Thickness(7, 5, 7, 7);
            face.Children.Add(body);
            var select = new Button
            {
                Content = face, Template = PlainButton, Margin = new Thickness(2), Focusable = !_passive
            };
            AutomationProperties.SetName(select, snapshot.Title);
            if (card) select.Width = slotSize.Width + CardMarginX - 4;
            select.Click += (_, _) => Choose(snapshot);
            var close = CloseButton(snapshot, card);
            var item = new Grid { AllowDrop = true, Background = Brushes.Transparent, Children = { select, close } };
            if (card && _strip?.ThumbnailButtons != null) AddToolbar(item, select, snapshot);
            item.PreviewMouseRightButtonUp += (_, e) =>
            {
                if (!CanInvoke(snapshot)) return;
                e.Handled = true;
                WindowMenu?.Invoke(snapshot);
            };
            item.DragOver += (_, e) =>
            {
                e.Effects = DragDropEffects.None;
                e.Handled = true;
                if (!IsFading && _dragDwell.Ready(item, Environment.TickCount64, 1000)) Choose(snapshot);
            };
            item.DragLeave += (_, _) => _dragDwell.Reset();
            item.Drop += (_, _) => _dragDwell.Reset();
            _items.Add(new PickerItem(item, select, close, snapshot, title, active));
            int index = _items.Count - 1;
            item.GotKeyboardFocus += (_, _) => _selection = new(index, close.IsKeyboardFocused);
            void Highlight()
            {
                bool hot = item.IsMouseOver || item.IsKeyboardFocusWithin;
                if (SystemParameters.ClientAreaAnimation)
                    highlight.BeginAnimation(OpacityProperty, new DoubleAnimation(hot ? 1 : 0, TimeSpan.FromMilliseconds(200)));
                else
                    highlight.Opacity = hot ? 1 : 0;
                close.Visibility = hot && close.IsEnabled ? Visibility.Visible : Visibility.Hidden;
            }
            item.MouseEnter += (_, _) => Highlight();
            item.MouseLeave += (_, _) => Highlight();
            item.IsKeyboardFocusWithinChanged += (_, _) => Highlight();
            close.Visibility = Visibility.Hidden;
            return item;
        }

        private void Release()
        {
            foreach (var slot in _slots) slot.Release();
        }

        internal static Point Place(Rect anchor, Rect work, Size size, bool vertical, double gap)
        {
            var x = anchor.Left + (anchor.Width - size.Width) / 2;
            var y = anchor.Top + (anchor.Height - size.Height) / 2;
            if (vertical)
            {
                x = anchor.Left - work.Left > work.Right - anchor.Right
                    ? anchor.Left - size.Width - gap : anchor.Right + gap;
            }
            else
            {
                y = anchor.Top - size.Height - gap;
                if (y < work.Top && work.Bottom - anchor.Bottom > anchor.Top - work.Top)
                    y = anchor.Bottom + gap;
            }
            return new Point(Math.Clamp(x, work.Left, Math.Max(work.Left, work.Right - size.Width)),
                Math.Clamp(y, work.Top, Math.Max(work.Top, work.Bottom - size.Height)));
        }

        private void QueueLayout(bool rebuild = false)
        {
            if (IsFading) return;
            if (Morphing && !rebuild) return;
            if (rebuild && Morphing) EndMorph();
            _rebuildPending |= rebuild;
            if (_layoutQueued) return;
            _layoutQueued = true;
            Dispatcher.InvokeAsync(() =>
            {
                _layoutQueued = false;
                if (IsFading) return;
                if (_rebuildPending)
                {
                    _rebuildPending = false;
                    if (!_canvas.IsEmpty)
                    {
                        _canvas = Rect.Empty;
                        _glass.Margin = default;
                        SizeToContent = SizeToContent.WidthAndHeight;
                    }
                    BuildContent();
                    QueueLayout(); // Allow the new cards to measure before placing DWM thumbnails.
                }
                else ArrangePicker();
            }, DispatcherPriority.Loaded);
        }

        private static Point Center(Rect rect) => new(rect.Left + rect.Width / 2, rect.Top + rect.Height / 2);

        private bool TryAnchorBounds(out Rect bounds, out bool vertical) =>
            TryAnchorBounds(_anchor, out bounds, out vertical);

        private bool TryAnchorBounds(FrameworkElement anchor, out Rect bounds, out bool vertical)
        {
            vertical = anchor is TaskTile tile ? tile.Vertical : Owner != null && Owner.ActualHeight > Owner.ActualWidth;
            bounds = Rect.Empty;
            if (!anchor.IsVisible || PresentationSource.FromVisual(anchor) == null) return false;
            bounds = new Rect(anchor.PointToScreen(new Point()), anchor.PointToScreen(
                new Point(anchor.ActualWidth, anchor.ActualHeight)));
            if (_strip is { IsVisible: true })
            {
                // Use the visible part of a scrolled button along the bar and the
                // entire strip across it, so another row is never covered.
                var viewport = new Rect(_strip.PointToScreen(new Point()), _strip.PointToScreen(
                    new Point(_strip.ActualWidth, _strip.ActualHeight)));
                bounds.Intersect(viewport);
                if (bounds.IsEmpty || bounds.Width <= 0 || bounds.Height <= 0) return false;
                bounds = vertical ? new Rect(viewport.Left, bounds.Top, viewport.Width, bounds.Height)
                    : new Rect(bounds.Left, viewport.Top, bounds.Width, viewport.Height);
            }
            return true;
        }

        private void PositionAtButton(Size? estimated = null)
        {
            if (IsFading || Morphing || _source is not { IsDisposed: false } || !GetWindowRect(_source.Handle, out var rect)) return;
            if (!TryAnchorBounds(out var bounds, out var vertical))
            {
                if (IsLoaded) FadeOut();
                return;
            }
            var monitorWork = WorkAreaFor(Center(bounds));
            if (monitorWork != _work || vertical != _verticalLayout)
            {
                QueueLayout(rebuild: true);
                return;
            }
            var size = estimated ?? (_canvas.IsEmpty
                ? new Size(rect.Right - rect.Left, rect.Bottom - rect.Top) : _visibleBounds.Size);
            if (size.Width <= 0 || size.Height <= 0) return;
            var dpi = VisualTreeHelper.GetDpi(_anchor);
            var next = TargetBounds(bounds, size, vertical, dpi);
            if (!_canvas.IsEmpty)
            {
                if (next != _visibleBounds && Reserve(next))
                {
                    PlaceFrame(next, dpi);
                    _glass.UpdateLayout();
                    _background?.Update();
                    RefreshThumbnails(force: true);
                }
                return;
            }
            if (next.Left != rect.Left || next.Top != rect.Top) MoveHost(next, moveOnly: true);
        }

        private void ArrangePicker()
        {
            if (IsFading || Morphing || !IsVisible || !_anchor.IsVisible || _rebuildPending) return;
            PositionAtButton();
            if (IsFading || _rebuildPending || _source is not { IsDisposed: false }) return;
            RefreshThumbnails(force: true);
            SetAlpha(FrameOpacity);
            if (!_items.Any(item => item.Area.IsKeyboardFocusWithin)) FocusSelection();
        }

        private void RefreshThumbnails(bool force)
        {
            if (_source is not { IsDisposed: false } || IsFading) return;
            long now = Environment.TickCount64;
            foreach (var slot in _slots)
                slot.Refresh(this, _source.Handle, _glass.Opacity, now, force);
        }

        // Each slot owns its DWM registration. One transient failure must not switch
        // every other window in the group to text or force the user to reopen it.
        internal sealed class ThumbnailSlot : Border
        {
            private readonly nint _target;
            private readonly PickerPlate _outline = new(5)
            {
                Margin = new Thickness(-2, -2, -3, -3),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            };
            private long _retryAt;
            internal nint Handle { get; private set; }
            internal Size SourceSize { get; private set; }

            internal ThumbnailSlot(nint target)
            {
                _target = target;
                Child = _outline;
            }

            internal Size FittedSize(DpiScale dpi)
            {
                double scale = Math.Min(1, Math.Min(ActualWidth * dpi.DpiScaleX / SourceSize.Width,
                    ActualHeight * dpi.DpiScaleY / SourceSize.Height));
                return new Size(Math.Max(1, Math.Round(SourceSize.Width * scale)),
                    Math.Max(1, Math.Round(SourceSize.Height * scale)));
            }

            internal void Refresh(WindowPicker picker, nint destination, double alpha, long now, bool force,
                Size? viewport = null)
            {
                if (now < _retryAt || ActualWidth <= 0 || ActualHeight <= 0) return;
                if (Handle == 0 && DwmRegisterThumbnail(destination, _target, out var thumb) == 0)
                    Handle = thumb;
                // The destination moves each frame. Query the source on registration
                // and again at rest, rather than once per card on every render pass.
                var src = new NativePoint { X = (int)SourceSize.Width, Y = (int)SourceSize.Height };
                if (Handle != 0 && ((picker.Morphing && src.X > 0) ||
                    DwmQueryThumbnailSourceSize(Handle, out src) == 0) && src.X > 0 && src.Y > 0)
                {
                    var size = new Size(src.X, src.Y);
                    if (!force && size == SourceSize) return;
                    Child = _outline;
                    SourceSize = size;
                    if (ApplyThumbnail(picker, this, Handle, src, alpha, viewport)) return;
                }
                Release();
                _retryAt = now + 1000;
                if (Child == _outline)
                    Child = new TextBlock
                    {
                        Text = LocalizedText.Get("superbar_preview_unavailable"), Foreground = Brushes.White,
                        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
                    };
            }

            internal void SetOpacity(double alpha, bool visible = true)
            {
                if (Handle == 0) return;
                var props = new ThumbnailProperties
                {
                    Flags = 4 | 8, Opacity = (byte)Math.Round(255 * alpha), Visible = visible ? 1 : 0
                };
                DwmUpdateThumbnailProperties(Handle, ref props);
            }

            internal void Release()
            {
                if (Handle != 0) DwmUnregisterThumbnail(Handle);
                Handle = 0;
                SourceSize = default;
            }
        }

        // Number keys visit windows. Tab also visits enabled close buttons, including
        // a preceding button that is still hidden until its card gains focus.
        internal readonly record struct Selection(int Index, bool Close = false)
        {
            internal Selection Step(int count, bool backwards, bool tab, Func<int, bool> canClose)
            {
                if (count == 0) return new(-1);
                if (tab && (uint)Index < count)
                {
                    if (backwards && Close) return new(Index);
                    if (!backwards && !Close && canClose(Index)) return new(Index, true);
                }
                int next = (uint)Index >= count ? (backwards ? count - 1 : 0)
                    : (Index + (backwards ? -1 : 1) + count) % count;
                return new(next, tab && backwards && canClose(next));
            }

            internal Selection Restore(WindowSnapshot previous, IReadOnlyList<WindowSnapshot> windows)
            {
                for (int i = 0; i < windows.Count; i++)
                    if (SameTarget(previous, windows[i])) return new(i, Close);
                // Never transfer a focused close button to an unrelated replacement.
                return new(Math.Min(Index, windows.Count - 1));
            }
        }

        private void PickerKeyDown(object sender, KeyEventArgs e)
        {
            ClearPeek();
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                FadeOut();
                return;
            }
            if (_passive || IsFading || !IsActive || _items.Count == 0) return;
            if (e.Key == Key.Tab)
            {
                e.Handled = true;
                Navigate(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift), tab: true);
            }
            else if (e.Key is Key.Enter or Key.Space && (uint)_selection.Index < _items.Count &&
                     !_toolbars.Any(bar => bar.Panel.IsKeyboardFocusWithin))
            {
                e.Handled = true;
                if (e.IsRepeat) return;
                var item = _items[_selection.Index];
                if (_selection.Close)
                {
                    if (item.Close.IsKeyboardFocused) RequestClose(item.Target);
                }
                else if (item.Select.IsKeyboardFocused) Choose(item.Target);
            }
        }

        internal void BeginKeyboardSelection()
        {
            ClearPeek();
            _selection = new(_selection.Index);
            FocusSelection();
        }

        private void FocusSelection()
        {
            if (_passive || IsFading || !IsActive || !IsLoaded || (uint)_selection.Index >= _items.Count) return;
            var item = _items[_selection.Index];
            var target = _selection.Close && item.Close.IsEnabled ? item.Close : item.Select;
            target.Visibility = Visibility.Visible;
            target.BringIntoView();
            target.Focus();
        }

        internal bool Navigate(bool backwards, bool tab = false)
        {
            if (_passive || IsFading || !IsVisible || _items.Count == 0) return false;
            ClearPeek();
            _selection = _selection.Step(_items.Count, backwards, tab, i => _items[i].Close.IsEnabled);
            FocusSelection();
            return true;
        }

        private AeroGlass? _background;
        private static readonly DependencyProperty AlphaProperty =
            DependencyProperty.Register("Alpha", typeof(double), typeof(WindowPicker),
                new PropertyMetadata(0d, (d, e) => ((WindowPicker)d).SetAlpha((double)e.NewValue)));

        private void SetAlpha(double alpha)
        {
            _glass.Opacity = alpha;
            _background?.Update();
            if (_morph != null)
            {
                if (IsFading) RefreshTransition(_morph, alpha, fadeOnly: true);
                return;
            }
            foreach (var slot in _slots) slot.SetOpacity(alpha, !_closing);
        }

        internal void FadeOut()
        {
            if (_closing || _fading) return;
            _fading = true;
            // Fade the current frame in place instead of jumping to its destination.
            StopMotion();
            CancelPress();
            ClearPeek();
            StopScrolling();
            IsHitTestVisible = false;
            _check.Stop();
            if (_source is { IsDisposed: false })
            {
                // Let the next tile or newly opened picker receive input immediately.
                const int exStyle = -20, transparent = 0x20, noActivate = 0x08000000;
                SetWindowLongW(_source.Handle, exStyle, GetWindowLongW(_source.Handle, exStyle) | transparent | noActivate);
            }
            Animate(0);
        }

        private void Animate(double target)
        {
            if (!SystemParameters.ClientAreaAnimation)
            {
                SetValue(AlphaProperty, target);
                if (target == 0) Close();
                return;
            }
            // explorer!g_animData entries 26/27. Decelerate on entry, accelerate on exit.
            var animation = new DoubleAnimation((double)GetValue(AlphaProperty), target, TimeSpan.FromMilliseconds(167))
            {
                DecelerationRatio = target,
                AccelerationRatio = 1 - target
            };
            if (target == 0) animation.Completed += (_, _) => { if (!_closing) Close(); };
            BeginAnimation(AlphaProperty, animation);
        }

        private static bool ApplyThumbnail(FrameworkElement picker, ThumbnailSlot slot, nint thumb, NativePoint src,
            double alpha, Size? viewport)
        {
            // DWM uses the client coordinates of the entire destination HWND, in device pixels.
            var origin = slot.TranslatePoint(new Point(), picker);
            var dpi = VisualTreeHelper.GetDpi(picker);
            double width = slot.ActualWidth * dpi.DpiScaleX, height = slot.ActualHeight * dpi.DpiScaleY;
            var fitted = slot.FittedSize(dpi);
            var size = viewport ?? fitted;
            int w = (int)size.Width, h = (int)size.Height;
            int x = (int)Math.Round(origin.X * dpi.DpiScaleX + (width - w) / 2);
            int y = (int)Math.Round(origin.Y * dpi.DpiScaleY + (height - h) / 2);
            if (slot.Child is PickerPlate outline)
            {
                outline.Width = w / dpi.DpiScaleX + 5;
                outline.Height = h / dpi.DpiScaleY + 5;
            }
            // Include opacity on the first update, before ever making the thumbnail visible.
            var properties = new ThumbnailProperties
            {
                Flags = 0x01 | 0x02 | 0x04 | 0x08, Visible = 1, Opacity = (byte)Math.Round(255 * alpha),
                Source = new NativeRect { Right = src.X, Bottom = src.Y },
                Destination = new NativeRect { Left = x, Top = y, Right = x + w, Bottom = y + h }
            };
            // Center-crop only during the blend. Always restore the full source
            // rectangle at rest, including after an interrupted transition.
            if (size != fitted)
            {
                double scale = Math.Min((double)src.X / w, (double)src.Y / h);
                int sw = Math.Max(1, (int)Math.Round(w * scale)), sh = Math.Max(1, (int)Math.Round(h * scale));
                int left = (src.X - sw) / 2, top = (src.Y - sh) / 2;
                properties.Source = new NativeRect { Left = left, Top = top, Right = left + sw, Bottom = top + sh };
            }
            return DwmUpdateThumbnailProperties(thumb, ref properties) == 0;
        }

        internal static Rect WorkAreaFor(Point anchor)
        {
            var area = WorkArea(anchor);
            return new Rect(area.Left, area.Top, area.Right - area.Left, area.Bottom - area.Top);
        }

        private static NativeRect WorkArea(Point anchor)
        {
            var pt = new NativePoint { X = (int)anchor.X, Y = (int)anchor.Y };
            var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
            if (GetMonitorInfoW(MonitorFromPoint(pt, 2), ref info))
                return info.Work;
            return new NativeRect { Right = GetSystemMetrics(0), Bottom = GetSystemMetrics(1) };
        }

        [StructLayout(LayoutKind.Sequential)] private struct NativePoint { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] private struct NativeRect { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)]
        private struct MonitorInfo { public int Size; public NativeRect Monitor, Work; public int Flags; }

        // dwmapi.h specifies one-byte packing, including the BOOL immediately after opacity.
        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private struct ThumbnailProperties
        {
            public int Flags;
            public NativeRect Destination, Source;
            public byte Opacity;
            public int Visible, SourceClientOnly;
        }

        [DllImport("dwmapi.dll")] private static extern int DwmRegisterThumbnail(nint destination, nint source, out nint thumb);
        [DllImport("dwmapi.dll")] private static extern int DwmQueryThumbnailSourceSize(nint thumb, out NativePoint size);
        [DllImport("dwmapi.dll")] private static extern int DwmUpdateThumbnailProperties(nint thumb, ref ThumbnailProperties properties);
        [DllImport("dwmapi.dll")] private static extern int DwmUnregisterThumbnail(nint thumb);
        [DllImport("user32.dll")] private static extern nint MonitorFromPoint(NativePoint point, int flags);
        [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
        [DllImport("user32.dll")] private static extern bool GetMonitorInfoW(nint monitor, ref MonitorInfo info);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(nint hwnd, out NativeRect rect);
        [DllImport("user32.dll")] private static extern bool GetCursorPos(out NativePoint point);
        [DllImport("user32.dll")] private static extern nint WindowFromPoint(NativePoint point);
        [DllImport("user32.dll")] private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll")] private static extern int GetWindowLongW(nint hwnd, int index);
        [DllImport("user32.dll")] private static extern int SetWindowLongW(nint hwnd, int index, int value);
        [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
        [DllImport("user32.dll")] private static extern bool PostMessageW(nint hwnd, uint message, nint wParam, nint lParam);
        [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(nint hwnd, int attribute, in int value, int size);
    }
}
