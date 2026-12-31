using RetroBar.Controls.Superbar;
#nullable enable
using RetroBar.Utilities.Superbar;
using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shell;

namespace RetroBar.Controls.Aero
{
    /// <summary>Read-only settings sample. Uses the real button faces, with no pin store or shell events.</summary>
    internal sealed class AeroTaskbarSample : Border
    {
        private static readonly Lazy<ImageSource?[]> Icons = new(() =>
        [
            TaskIcon.Read(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe")),
            TaskIcon.Read(Path.Combine(Environment.SystemDirectory, "notepad.exe")),
            TaskIcon.Read(Path.Combine(Environment.SystemDirectory, "cmd.exe"))
        ]);
        private readonly DockPanel _band = new();
        private readonly Func<Brush> _paint;

        public AeroTaskbarSample(Dock edge, bool small, SuperbarCombineMode combine, int lanes, double scale,
            bool clock, bool desktop, bool collapse, bool trayOnly = false, CultureInfo? clockCulture = null,
            bool showInput = false, int sideWidth = 63)
        {
            scale = Math.Clamp(scale, 1, 2);
            lanes = Math.Clamp(lanes, 1, 7);
            Width = 335;
            IsHitTestVisible = false;
            Focusable = false;
            FlowDirection = FlowDirection.LeftToRight;
            UseLayoutRounding = SnapsToDevicePixels = ClipToBounds = true;
            BorderThickness = new Thickness(1);
            BorderBrush = new SolidColorBrush(Color.FromRgb(68, 88, 106));
            bool vertical = edge is Dock.Left or Dock.Right;
            var orientation = vertical ? Orientation.Vertical : Orientation.Horizontal;
            int height = small ? 30 : 40;
            int watchWidth = Math.Max(63, sideWidth);
            int startHeight = vertical && !small ? 56 : height;
            int startGap = vertical && !small ? 6 : 0;
            var metrics = new TaskBandLayout(small, vertical, combine);
            int length = (int)Math.Round((vertical ? 300 : 333) / scale);
            _band.ClipToBounds = true;
            int margin = vertical ? 0 : 2;
            void Add(FrameworkElement element, bool trailing)
            {
                DockPanel.SetDock(element, vertical ? (trailing ? Dock.Bottom : Dock.Top) : (trailing ? Dock.Right : Dock.Left));
                _band.Children.Add(element);
            }
            if (!trayOnly)
                Add(new AeroGlyph { Width = small ? 46 : 58, Height = startHeight, Margin = new Thickness(0, 0, 0, startGap),
                    Edge = edge, BandHeight = height * lanes,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }, false);
            if (desktop) Add(new AeroGlyph { IsDesktop = true, Vertical = vertical,
                Width = vertical ? double.NaN : 17, Height = vertical ? 15 : double.NaN }, true);
            var tray = new StackPanel { Orientation = orientation, VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(margin) };
            var foreground = SystemParameters.HighContrast ? SystemColors.WindowTextBrush : Brushes.White;
            if (showInput)
                tray.Children.Add(new TextBlock { Style = null, FontSize = 12, Margin = new Thickness(4),
                    Text = (clockCulture ?? CultureInfo.CurrentCulture).TwoLetterISOLanguageName.ToUpperInvariant(),
                    Foreground = foreground, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center });
            if (collapse)
            {
                tray.Children.Add(new AeroTrayChevron { Edge = edge, Width = vertical ? 28 : 22, Height = vertical ? 23 : 28,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
            }
            if (trayOnly)
            {
                tray.Children.Add(new System.Windows.Shapes.Path { Data = Geometry.Parse("M0,6 L3,6 8,2 8,14 3,10 0,10Z M10,5 Q13,8 10,11 M12,3 Q17,8 12,13"),
                    Stroke = foreground, Fill = foreground, Margin = new Thickness(5),
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
            }
            if (clock)
            {
                var now = DateTime.Now;
                string text;
                try { text = now.ToString("t", clockCulture); }
                catch (FormatException) { text = now.ToShortTimeString(); }
                bool showDay = vertical ? watchWidth - 2 >= AeroClockFace.DateWidth : lanes > 1;
                if (showDay) text += "\n" + now.ToString("dddd", clockCulture);
                if (showDay || !vertical && !small) text += "\n" + now.ToString("d", clockCulture);
                tray.Children.Add(new AeroClockFace { Padding = vertical ? new Thickness(1, 4, 1, 4) : new Thickness(5, 1, 5, 1),
                    MinHeight = vertical ? 60 : 0,
                    Child = new Viewbox { StretchDirection = StretchDirection.DownOnly, MaxWidth = vertical ? watchWidth - 2 : 106,
                        MaxHeight = vertical ? 52 : height * lanes - 4,
                        Child = new TextBlock { Style = null, FontFamily = new FontFamily("Segoe UI, Microsoft YaHei UI"),
                        FontSize = 12, Text = text, TextAlignment = TextAlignment.Center, VerticalAlignment=VerticalAlignment.Center,
                        Foreground = foreground } } });
            }
            Add(tray, true);
            tray.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            int leading = trayOnly ? 0 : vertical ? startHeight + startGap : small ? 46 : 58;
            int fixedSpace = leading + (desktop ? vertical ? 15 : 17 : 0)
                + (int)Math.Ceiling(vertical ? tray.DesiredSize.Height : tray.DesiredSize.Width);
            int slotLength = vertical ? metrics.RowHeight : metrics.CompactWidth;
            length = Math.Max(length, fixedSpace + (trayOnly ? 0 : slotLength));
            _band.Width = vertical ? watchWidth : length;
            _band.Height = vertical ? length : height * lanes;
            var buttons = new WrapPanel { Orientation = orientation, ClipToBounds = true,
                HorizontalAlignment = vertical ? HorizontalAlignment.Center : HorizontalAlignment.Left,
                VerticalAlignment = vertical ? VerticalAlignment.Top : VerticalAlignment.Center };
            _band.Children.Add(new Grid { ClipToBounds = true, Children = { buttons } });
            if (!trayOnly)
            {
                WindowSnapshot Sample(int i, string name, bool active = false) => new(i, name, null, null, active);
                TaskGroup[] applications = [
                    new("folders", null, [Sample(1, "Windows", true), Sample(2, "System32")]),
                    new("document", null, [Sample(3, "Notes.txt")]), new("console", null, [])];
                int usable = Math.Max(slotLength, length - fixedSpace);
                var size = vertical ? new Size(_band.Width, usable) : new Size(usable, _band.Height);
                var result = metrics.Measure(new TaskGroupLayout(), applications, size);
                buttons.Width = result.Width;
                buttons.Height = result.Height;
                foreach (var slot in result.Slots)
                {
                    int index = Array.IndexOf(applications, slot.Application);
                    var group = slot.Button;
                    var face = new TaskFace { Margin = TaskBandLayout.TileMargin(vertical, small) };
                    bool label = metrics.HasLabel(slot);
                    face.Configure(vertical, small, label, label ? result.LabelWidth : result.Compact, scale);
                    var image = Icons.Value[index];
                    face.Update(group.Windows.Count, group.IsActive, image, "", index == 1
                        ? new TaskAppearance(image, null, false, .56, TaskbarItemProgressState.Normal) : null,
                        group.Windows.FirstOrDefault()?.Title ?? "");
                    buttons.Children.Add(face);
                }
            }
            // Use a bounded desktop miniature for side docking and tall multi-row strips.
            var scene = new Grid { Width = 333, Height = vertical ? 132 : Math.Min(125, _band.Height * scale + 12),
                Background = new LinearGradientBrush(Color.FromRgb(65, 168, 218), Color.FromRgb(12, 75, 147), 58) };
            if (SystemParameters.HighContrast) scene.Background = SystemColors.WindowBrush;
            else if (ReferenceArt.SampleDesktop.Value is { } wallpaper)
                scene.Background = new ImageBrush(wallpaper) { Stretch = Stretch.UniformToFill, AlignmentY = edge switch
                    { Dock.Top => AlignmentY.Top, Dock.Bottom => AlignmentY.Bottom, _ => AlignmentY.Center } };
            var fit = new Viewbox { Stretch = Stretch.Uniform, Child = _band,
                HorizontalAlignment = edge switch { Dock.Left => HorizontalAlignment.Left, Dock.Right => HorizontalAlignment.Right, _ => HorizontalAlignment.Stretch },
                VerticalAlignment = edge switch { Dock.Top => VerticalAlignment.Top, Dock.Bottom => VerticalAlignment.Bottom, _ => VerticalAlignment.Stretch } };
            scene.Children.Add(fit);
            var taskArea = vertical ? new Rect(0, leading, _band.Width, length - fixedSpace)
                : new Rect(leading, 0, length - fixedSpace, _band.Height);
            _paint = AeroGlass.SampleRenderer(ReferenceArt.SampleDesktop.Value, new Size(scene.Width, scene.Height),
                new Size(_band.Width, _band.Height), edge, VisualTreeHelper.GetDpi(this).DpiScaleX, taskArea);
            RefreshColor();
            Child = scene;
        }

        public void RefreshColor() => _band.Background = _paint();
    }
}
