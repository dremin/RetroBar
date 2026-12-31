#nullable enable
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace RetroBar.Controls.Superbar
{
    internal static class TaskDrag
    {
        // The docking side and pointer movement are measured in different spaces.
        // Compare physical monitor positions here, and use button-local DIPs below.
        internal static PlacementMode Placement(Point centre, Rect work, bool vertical) =>
            vertical
                ? centre.X < work.Left + work.Width / 2 ? PlacementMode.Right : PlacementMode.Left
                : centre.Y < work.Top + work.Height / 2 ? PlacementMode.Bottom : PlacementMode.Top;

        internal static double Inward(PlacementMode placement, Vector movement) => placement switch
        {
            PlacementMode.Top => -movement.Y,
            PlacementMode.Bottom => movement.Y,
            PlacementMode.Left => -movement.X,
            _ => movement.X
        };

        internal static (Vector Offset, double Opacity) Reveal(PlacementMode placement, double distance)
        {
            double progress = Math.Clamp(distance / 100, 0, 1);
            double slide = (1 - progress) * 44;
            var offset = placement switch
            {
                PlacementMode.Top => new Vector(0, slide),
                PlacementMode.Bottom => new Vector(0, -slide),
                PlacementMode.Left => new Vector(slide, 0),
                _ => new Vector(-slide, 0)
            };
            return (offset, progress);
        }

        internal static bool Crossed(Rect current, Rect dragged, Rect candidate, bool forward, bool vertical)
        {
            // Compare against layout slots, not their transient animated positions.
            if (vertical)
            {
                current = Transpose(current);
                dragged = Transpose(dragged);
                candidate = Transpose(candidate);
            }
            double lane = dragged.Top + dragged.Height / 2;
            if (lane < candidate.Top || lane >= candidate.Bottom) return false;
            double mid = candidate.Left + candidate.Width / 2;
            if (forward) return dragged.Right > mid && (candidate.Top > current.Top || dragged.Left > current.Left);
            return dragged.Left < mid && (candidate.Top < current.Top || dragged.Left < current.Left);

            static Rect Transpose(Rect r) => new(r.Y, r.X, r.Height, r.Width);
        }
    }

    // A passive plate leaves capture on the task button. Only a completed gesture
    // opens an interactive ContextMenu, so the releasing click cannot invoke a row.
    internal sealed class JumpListPull : IDisposable
    {
        internal ContextMenu Menu { get; }
        private readonly Popup _popup;
        private readonly ItemsControl _plate;
        private readonly TranslateTransform _slide = new();

        internal JumpListPull(ContextMenu menu)
        {
            Menu = menu;
            _plate = new ItemsControl { RenderTransform = _slide, Background = SystemColors.MenuBrush };
            if (menu.Resources["JumpTemplate"] is ControlTemplate template)
            {
                _plate.Resources.MergedDictionaries.Add(menu.Resources);
                _plate.Template = template;
            }
            foreach (var row in menu.Items)
            {
                if (row is MenuItem item)
                    _plate.Items.Add(new MenuItem { Header = item.Header, Icon = item.Icon, IsEnabled = item.IsEnabled });
                else _plate.Items.Add(new Separator());
            }
            _popup = new Popup
            {
                PlacementTarget = menu.PlacementTarget,
                Placement = menu.CustomPopupPlacementCallback == null ? menu.Placement : PlacementMode.Custom,
                CustomPopupPlacementCallback = menu.CustomPopupPlacementCallback,
                PlacementRectangle = menu.PlacementRectangle, StaysOpen = true, AllowsTransparency = true,
                Focusable = false, IsHitTestVisible = false,
                Child = new Grid { ClipToBounds = true, Children = { _plate } }
            };
        }

        internal void Follow(double distance)
        {
            var frame = TaskDrag.Reveal(Menu.Placement, distance);
            _slide.X = frame.Offset.X;
            _slide.Y = frame.Offset.Y;
            _plate.Opacity = frame.Opacity;
            _popup.IsOpen = distance > 0;
        }

        public void Dispose()
        {
            _popup.IsOpen = false;
            _popup.Child = null;
        }
    }
}
