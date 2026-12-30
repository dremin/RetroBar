#nullable enable
using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Markup;
using System.Windows.Media;
using Calendar = System.Windows.Controls.Calendar;

namespace RetroBar.Controls.Aero
{
    /// <summary>The calendar content has no HWND, shell actions or timer of its own.</summary>
    internal sealed class AeroCalendar : Border
    {
        private readonly CultureInfo _culture;
        private readonly Calendar _month;
        private readonly Run _date = new();
        private readonly Dial _dial = new() { Width = 126, Height = 126 };
        private readonly TextBlock _time = new() { TextAlignment = TextAlignment.Center, FontSize = 13 };
        private readonly TextBlock _weekday = new() { TextAlignment = TextAlignment.Center };
        private DateTime _now;
        internal event EventHandler? AdjustTime;

        public AeroCalendar(DateTime now, CultureInfo culture)
        {
            _culture = culture;
            var language = XmlLanguage.GetLanguage(culture.IetfLanguageTag);
            Language = language;
            FlowDirection = culture.TextInfo.IsRightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
            TextBlock.SetFontFamily(this, new FontFamily("Segoe UI, Microsoft YaHei UI"));
            TextBlock.SetFontSize(this, 12);
            TextBlock.SetForeground(this, SystemColors.WindowTextBrush);
            UseLayoutRounding = SnapsToDevicePixels = true;
            Width = 380;
            Padding = new Thickness(6);
            CornerRadius = new CornerRadius(7);
            BorderThickness = new Thickness(1);
            BorderBrush = SystemParameters.HighContrast ? SystemColors.WindowTextBrush : Ink(0x455866);

            var paper = new StackPanel();
            Child = new Border
            {
                Background = SystemColors.WindowBrush, BorderThickness = new Thickness(1),
                BorderBrush = SystemParameters.HighContrast ? SystemColors.WindowTextBrush : Ink(0x90A4B3),
                CornerRadius = new CornerRadius(2), Child = paper
            };
            var dateLink = Link(_date, Today);
            dateLink.Margin = new Thickness(8, 10, 8, 6);
            paper.Children.Add(dateLink);

            var middle = new Grid { Margin = new Thickness(9, 2, 9, 10) };
            middle.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(190) });
            middle.ColumnDefinitions.Add(new ColumnDefinition());
            paper.Children.Add(middle);

            // Native WPF month, year and decade navigation, weekday headings and accessible day cells.
            _month = new Calendar
            {
                Language = language, FirstDayOfWeek = culture.DateTimeFormat.FirstDayOfWeek,
                DisplayDate = now.Date, SelectedDate = now.Date, Background = SystemColors.WindowBrush,
                BorderThickness = new Thickness(0), Margin = new Thickness(0),
                SelectionMode = CalendarSelectionMode.SingleDate
            };
            _month.PreviewMouseWheel += (_, e) =>
            {
                MoveMonth(e.Delta > 0 ? -1 : 1);
                e.Handled = true;
            };
            middle.Children.Add(new Viewbox { Width = 190, Height = 173, Child = _month });
            var clock = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(clock, 1);
            middle.Children.Add(clock);
            clock.Children.Add(_dial);
            _time.Margin = new Thickness(0, 6, 0, 1);
            clock.Children.Add(_time);
            clock.Children.Add(_weekday);

            var label = TryFindResource("set_time") as string ?? "Adjust Date/Time";
            // The menu string contains an access key, sometimes appended as "(_A)".
            int mnemonic = label.LastIndexOf("(_", StringComparison.Ordinal);
            if (mnemonic >= 0 && label.EndsWith(')')) label = label[..mnemonic].TrimEnd();
            var adjust = Link(new Run(label.Replace("_", "")), () => AdjustTime?.Invoke(this, EventArgs.Empty));
            paper.Children.Add(new Border
            {
                Background = SystemColors.ControlBrush, BorderBrush = SystemColors.ControlLightBrush,
                BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(5, 9, 5, 10), Child = adjust
            });
            SetTime(now);
        }

        private static TextBlock Link(Run caption, Action click)
        {
            var link = new Hyperlink(caption)
            {
                Foreground = SystemParameters.HighContrast ? SystemColors.HotTrackBrush : Ink(0x0066CC),
                TextDecorations = null
            };
            link.MouseEnter += (_, _) => link.TextDecorations = TextDecorations.Underline;
            link.MouseLeave += (_, _) => link.TextDecorations = null;
            link.Click += (_, _) => click();
            var label = new TextBlock { TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap };
            label.Inlines.Add(link);
            return label;
        }

        private static SolidColorBrush Ink(uint rgb)
        {
            var brush = new SolidColorBrush(Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
            brush.Freeze();
            return brush;
        }

        public DateTime DisplayMonth => new(_month.DisplayDate.Year, _month.DisplayDate.Month, 1);

        public void MoveMonth(int delta)
        {
            var current = DisplayMonth;
            int index = (current.Year - 1) * 12 + current.Month - 1;
            _month.DisplayMode = CalendarMode.Month;
            _month.DisplayDate = current.AddMonths(Math.Clamp(delta, -index, 9999 * 12 - 1 - index));
        }

        public void Today()
        {
            _month.DisplayMode = CalendarMode.Month;
            _month.DisplayDate = _now.Date;
            _month.SelectedDate = _now.Date;
        }

        // Reuse the owner clock's timer. Preserve the month being browsed across midnight.
        public void SetTime(DateTime value)
        {
            if (_now.Ticks / TimeSpan.TicksPerSecond == value.Ticks / TimeSpan.TicksPerSecond && _time.Text.Length > 0) return;
            bool newDay = _now.Date != value.Date || string.IsNullOrEmpty(_date.Text);
            bool follow = _month.DisplayMode == CalendarMode.Month && _month.SelectedDate == _now.Date &&
                DisplayMonth == new DateTime(_now.Year, _now.Month, 1);
            _now = value;
            if (newDay)
            {
                if (follow) Today();
                _date.Text = value.ToString("D", _culture);
                _weekday.Text = value.ToString("dddd", _culture);
                _month.IsTodayHighlighted = value.Date == DateTime.Today;
            }
            _time.Text = value.ToString("T", _culture);
            _dial.Value = value;
            _dial.InvalidateVisual();
        }

        /// <summary>All geometry is in screen pixels. The taskbar may overlap the work area in auto-hide mode.</summary>
        public static Point Place(Dock edge, Rect bar, Rect workArea, Size popup, double gap = 7)
        {
            double x = edge switch
            {
                Dock.Left => bar.Right + gap,
                Dock.Right => bar.Left - gap - popup.Width,
                _ => bar.Right - gap - popup.Width
            };
            double y = edge switch
            {
                Dock.Top => bar.Bottom + gap,
                Dock.Bottom => bar.Top - gap - popup.Height,
                _ => bar.Bottom - gap - popup.Height
            };
            double Clamp(double p, double start, double space)
            {
                double pad = Math.Clamp(gap, 0, Math.Max(0, space / 2));
                return Math.Clamp(p, start + pad, start + Math.Max(pad, space - pad));
            }
            return new Point(Clamp(x, workArea.Left, workArea.Width - popup.Width),
                Clamp(y, workArea.Top, workArea.Height - popup.Height));
        }

        private sealed class Dial : FrameworkElement
        {
            internal DateTime Value;
            private readonly DrawingGroup _face = new();

            internal Dial()
            {
                FlowDirection = FlowDirection.LeftToRight;
                DrawFace();
                _face.Freeze();
            }

            private void DrawFace()
            {
                bool contrast = SystemParameters.HighContrast;
                using var dc = _face.Open();
                var center = new Point(63, 63);
                var rim = new LinearGradientBrush(Colors.White, Color.FromRgb(128, 145, 157), 80);
                rim.GradientStops.Add(new GradientStop(Color.FromRgb(177, 190, 201), .47));
                rim.GradientStops.Add(new GradientStop(Color.FromRgb(230, 236, 243), .52));
                var dial = new LinearGradientBrush(Color.FromRgb(230, 238, 246), Colors.White, 90);
                var edge = contrast ? SystemColors.WindowTextBrush : Ink(0x8698A5);
                dc.DrawEllipse(contrast ? SystemColors.WindowBrush : rim, new Pen(edge, 1), center, 62, 62);
                dc.DrawEllipse(contrast ? SystemColors.WindowBrush : dial, new Pen(edge, 1), center, 57, 57);
                var hour = new Pen(SystemColors.WindowTextBrush, 1.9);
                var tick = new Pen(edge, .8);
                for (int i = 0; i < 60; ++i)
                {
                    dc.PushTransform(new RotateTransform(6 * i, 63, 63));
                    bool major = i % 5 == 0;
                    dc.DrawLine(major ? hour : tick, new Point(63, 9), new Point(63, major ? 16 : 12));
                    dc.Pop();
                }
            }

            protected override void OnRender(DrawingContext dc)
            {
                dc.DrawDrawing(_face);
                void Hand(double angle, double length, double tail, double thickness, Brush ink)
                {
                    dc.PushTransform(new RotateTransform(angle, 63, 63));
                    dc.DrawLine(new Pen(ink, thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round },
                        new Point(63, 63 + tail), new Point(63, 63 - length));
                    dc.Pop();
                }
                var dark = SystemColors.WindowTextBrush;
                var red = SystemParameters.HighContrast ? dark : Ink(0xCF3728);
                Hand((Value.Hour % 12) * 30 + Value.Minute / 2d, 31, 4, 4, dark);
                Hand(Value.Minute * 6 + Value.Second / 10d, 45, 5, 2.5, dark);
                Hand(Value.Second * 6, 48, 10, 1.2, red);
                dc.DrawEllipse(red, new Pen(dark, .6), new Point(63, 63), 3.3, 3.3);
            }
        }
    }
}
