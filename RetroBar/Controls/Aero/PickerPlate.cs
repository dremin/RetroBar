using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace RetroBar.Controls.Aero
{
    internal sealed class PickerScrollArrow(bool up) : Button
    {
        protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
        {
            base.OnPropertyChanged(e);
            if (e.Property == IsMouseOverProperty || e.Property == IsPressedProperty ||
                e.Property == IsEnabledProperty) InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            var bounds = new Rect(RenderSize);
            // _DrawScrollArrow paints state 4 of part 3 below part 13. Strip
            // offsets are zero based; the two hover glyphs occupy frames 16/17.
            int start = up ? 0 : 4;
            int state = !IsEnabled ? start + 3 : IsPressed ? start + 2 :
                IsMouseOver ? (up ? 16 : 17) : start;
            dc.DrawRectangle(Brushes.Transparent, null, bounds);
            if (ReferenceArt.Picker(3, 3) is { } plate)
                TaskSkin.DrawSliced(dc, plate, bounds, 3, 3, 3, 6);
            if (ReferenceArt.PickerScrollFace(state) is { } face &&
                ReferenceArt.PickerScrollGlyph(state) is { } glyph)
            {
                TaskSkin.DrawSliced(dc, face, bounds, 2, 2, 2);
                dc.DrawImage(glyph, new Rect((bounds.Width - 9) / 2, (bounds.Height - 7) / 2, 9, 7));
                return;
            }
            var pen = new Pen(IsEnabled ? Brushes.White : Brushes.LightGray, 1.5);
            double x = bounds.Width / 2, y = bounds.Height / 2, dy = up ? 2 : -2;
            dc.DrawLine(pen, new Point(x - 4, y + dy), new Point(x, y - dy));
            dc.DrawLine(pen, new Point(x + 4, y + dy), new Point(x, y - dy));
        }
    }

    // TaskbandExtendedUI uses asymmetric sizing margins. Keep the original pixels
    // around the title, the card highlights and the fitted DWM thumbnail.
    internal sealed class PickerPlate(int part, int state = 0, bool vertical = false) : FrameworkElement
    {
        protected override void OnRender(DrawingContext dc)
        {
            var area = new Rect(RenderSize);
            if (area.Width < 2 || area.Height < 2) return;
            if ((vertical ? ReferenceArt.VerticalPickerFrame : ReferenceArt.Picker(part, state)) is { } art)
            {
                var (left, right, top, bottom) = part switch
                {
                    1 when vertical => (6, 6, 6, 6),
                    1 => (6, 6, 39, 6),
                    3 => (3, 3, 3, 6),
                    _ => (2, 3, 2, 3)
                };
                TaskSkin.DrawSliced(dc, art, area, left, right, top, bottom);
                return;
            }
            area.Inflate(-.5, -.5);
            var edge = new Pen(new SolidColorBrush(Color.FromArgb(154, 255, 255, 255)), 1);
            var fill = part == 5 ? null : new LinearGradientBrush(
                part == 1 ? Color.FromArgb(88, 0, 0, 0) : Color.FromArgb(91, 255, 255, 255),
                part == 1 ? Colors.Transparent : Color.FromArgb(63, 90, 173, 232), 90);
            double radius = part == 1 ? 5 : 2;
            dc.DrawRoundedRectangle(fill, edge, area, radius, radius);
        }
    }
}
