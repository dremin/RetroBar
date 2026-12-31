#nullable enable
using RetroBar.Controls.Aero;
using RetroBar.Utilities;
using RetroBar.Utilities.Superbar;
using System;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shell;

namespace RetroBar.Controls.Superbar
{
    internal sealed record TaskAppearance(ImageSource? Icon, ImageSource? Overlay, bool Flashing,
        double? Progress, TaskbarItemProgressState State);

    internal sealed class TaskTile : Button
    {
        internal TaskGroup Group { get; private set; }
        internal TaskGroup ApplicationGroup { get; set; }
        internal bool SkipEntrance { get; set; }
        internal bool SlideButtons { get; set; } = true;
        internal bool Exiting => _exiting;
        internal bool Vertical
        {
            get => _face.Vertical;
            set => Configure(value, _face.SmallIcons, _face.ShowLabel, _face.Width, _face.TaskScale);
        }

        private readonly TaskFace _face = new();
        private readonly TranslateTransform _slide = new();
        private DependencyProperty ExtentProperty => Vertical ? HeightProperty : WidthProperty;
        private DependencyProperty OffsetProperty => Vertical ? TranslateTransform.YProperty : TranslateTransform.XProperty;
        private string? _iconPath;
        private ImageSource? _shellIcon;
        private GroupIconRequest _iconRequest;
        private ImageSource? _groupIcon;
        private TaskAppearance? _appearance;
        private (PinnedApp? Pin, string? Id, string? Path, nint Handle, uint Process) _nameSource;
        internal string? ProgramName { get; private set; }
        internal ImageSource? DisplayIcon { get; private set; }
        private bool _keyboardFocus;
        private bool _exiting;

        internal TaskTile(TaskGroup group, Style style, TaskAppearance? appearance = null,
            bool vertical = false, bool smallIcons = false, bool showLabel = false, double width = 60, double taskScale = 1)
        {
            ApplicationGroup = Group = group;
            Style = style;
            _face.Configure(vertical, smallIcons, showLabel, width, taskScale);
            Margin = TaskBandLayout.TileMargin(vertical, smallIcons);
            Width = _face.Width;
            Height = _face.Height;
            Content = _face;
            RenderTransform = _slide;
            ClipToBounds = true;
            Loaded += Enter;
            Update(group, appearance);
        }

        internal void Configure(bool vertical, bool smallIcons, bool showLabel, double width, double taskScale = 1)
        {
            if (_exiting || Vertical == vertical && _face.SmallIcons == smallIcons && _face.ShowLabel == showLabel &&
                _face.Width == width && _face.TaskScale == taskScale) return;
            // A dock or density change can interrupt an entrance or a reorder.
            BeginAnimation(ExtentProperty, null);
            _slide.BeginAnimation(OffsetProperty, null);
            _face.Configure(vertical, smallIcons, showLabel, width, taskScale);
            Margin = TaskBandLayout.TileMargin(vertical, smallIcons);
            Width = _face.Width;
            Height = _face.Height;
            UpdateImage(VisualTreeHelper.GetDpi(this).DpiScaleX);
        }

        internal void Update(TaskGroup group, TaskAppearance? appearance = null)
        {
            ApplicationGroup = Group = group;
            _appearance = appearance;
            var first = group.Windows.FirstOrDefault();
            var source = (group.Pin, group.AppId, first?.ExePath, first?.Handle ?? 0, first?.ProcessId ?? 0);
            if (_nameSource != source)
            {
                _nameSource = source;
                ProgramName = null;
                _ = ApplicationName.UpdateAsync(Dispatcher, name =>
                {
                    if (_exiting || source != _nameSource) return;
                    ProgramName = name;
                    UpdateLabel();
                    RefreshFace();
                }, group.Pin, source.AppId, first);
            }
            UpdateLabel();
            UpdateImage(VisualTreeHelper.GetDpi(this).DpiScaleX);
        }

        private void UpdateLabel()
        {
            var first = Group.Windows.FirstOrDefault();
            var label = first != null && (_face.ShowLabel || Group.Windows.Count == 1 && Group.Pin == null)
                ? first.Title : ProgramName ?? Group.Pin?.DisplayName ?? first?.Title ?? "?";
            AutomationProperties.SetName(this, label);
            ToolTip = Group.Windows.Count switch
            {
                0 => LocalizedText.Format("superbar_launch", label),
                1 => first!.Title,
                _ => label + " · " + LocalizedText.Format("superbar_windows", Group.Windows.Count)
            };
        }

        protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
        {
            base.OnDpiChanged(oldDpi, newDpi);
            UpdateImage(newDpi.DpiScaleX);
        }

        private void UpdateImage(double scale)
        {
            var request = GroupIconRequest.For(Group, _face.IconPixels(scale));
            if (request != _iconRequest)
            {
                _groupIcon = null;
                _iconRequest = request;
                if (request != default) _ = LoadGroupIcon(request, Group.Windows.FirstOrDefault());
            }
            RefreshFace();
        }

        private async Task LoadGroupIcon(GroupIconRequest request, WindowSnapshot? window)
        {
            var result = await request.LoadAsync(window).ConfigureAwait(false);
            if (result == null || Dispatcher.HasShutdownStarted) return;
            _ = Dispatcher.InvokeAsync(() =>
            {
                if (_exiting || _iconRequest != request) return;
                _groupIcon = result;
                RefreshFace();
            });
        }

        private void RefreshFace()
        {
            var first = Group.Windows.FirstOrDefault();
            var label = ProgramName ?? Group.Pin?.DisplayName ?? first?.Title ?? "?";
            var image = _groupIcon ?? _appearance?.Icon;
            if (image == null)
            {
                var path = Group.Pin?.LaunchPath ?? first?.ExePath;
                if (path != _iconPath)
                {
                    _iconPath = path;
                    _shellIcon = path == null ? null : TaskIcon.Read(path);
                }
                image = _shellIcon;
            }
            var letter = image == null && label.Length > 0 ? StringInfo.GetNextTextElement(label) : "";
            DisplayIcon = image;
            _face.Update(Group.Windows.Count, Group.IsActive, image, letter, _appearance,
                _face.ShowLabel ? first?.Title ?? "" : "");
            AutomationProperties.SetItemStatus(this, _face.Status);
        }

        private static DoubleAnimation Motion(double from, double to, int ms) =>
            new(from, to, TimeSpan.FromMilliseconds(ms))
            {
                AccelerationRatio = .5, DecelerationRatio = .5, FillBehavior = FillBehavior.Stop
            };

        private void Enter(object sender, RoutedEventArgs args)
        {
            Loaded -= Enter;
            if (SkipEntrance || !SlideButtons || _exiting || !SystemParameters.ClientAreaAnimation) return;
            // Explorer g_animData 13/14: ease the slot and fade its contents independently.
            BeginAnimation(ExtentProperty, Motion(0, Vertical ? Height : Width, 250));
            BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(167))
                { FillBehavior = FillBehavior.Stop });
        }

        internal void AnimateExit(Action completed)
        {
            _exiting = true;
            IsHitTestVisible = false;
            Focusable = false;
            if (!SlideButtons || !IsLoaded || !SystemParameters.ClientAreaAnimation)
            {
                completed();
                return;
            }
            var shrink = Motion(Vertical ? Height : Width, 0, 250);
            shrink.FillBehavior = FillBehavior.HoldEnd;
            shrink.Completed += (_, _) => completed();
            BeginAnimation(OpacityProperty, new DoubleAnimation(Opacity, 0, TimeSpan.FromMilliseconds(167)));
            BeginAnimation(ExtentProperty, shrink);
        }

        internal void AnimateOffset(double delta)
        {
            if (!SlideButtons || !SystemParameters.ClientAreaAnimation || !double.IsFinite(delta)) return;
            // Keep the current visual position when another reorder interrupts the first.
            _slide.BeginAnimation(OffsetProperty, Motion((Vertical ? _slide.Y : _slide.X) + delta, 0, 200));
        }

        private void UpdateInput() => _face.SetInput(IsMouseOver, IsPressed, _keyboardFocus);

        protected override void OnIsPressedChanged(DependencyPropertyChangedEventArgs e)
        {
            base.OnIsPressedChanged(e);
            UpdateInput();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            _face.Track(e.GetPosition(_face));
        }

        protected override void OnMouseEnter(MouseEventArgs e)
        {
            base.OnMouseEnter(e);
            _face.Track(e.GetPosition(_face));
            UpdateInput();
        }

        protected override void OnMouseLeave(MouseEventArgs e)
        {
            base.OnMouseLeave(e);
            UpdateInput();
        }

        protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
        {
            base.OnGotKeyboardFocus(e);
            _keyboardFocus = Mouse.LeftButton != MouseButtonState.Pressed;
            UpdateInput();
        }

        protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
        {
            base.OnLostKeyboardFocus(e);
            _keyboardFocus = false;
            UpdateInput();
        }
    }
}
