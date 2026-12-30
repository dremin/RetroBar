#nullable enable
using RetroBar.Utilities.Superbar;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;

namespace RetroBar.Controls.Superbar
{
    internal enum SuperbarCombineMode { Always, WhenFull, Never }
    internal enum SuperbarMiddleAction { Nothing, Launch, Close }

    internal partial class SuperbarTaskStrip
    {
        private readonly TaskGroupLayout _layout = new();
        private IReadOnlyList<TaskGroup> _applications = [];

        private bool _smallIcons;
        public bool SmallIcons
        {
            get => _smallIcons;
            set { if (_smallIcons != value) { _smallIcons = value; ResizeStrip(); } }
        }

        private SuperbarCombineMode _combineMode;
        public SuperbarCombineMode CombineMode
        {
            get => _combineMode;
            set { if (_combineMode != value) { _combineMode = value; ResizeStrip(); } }
        }

        // TaskbarScale is a WPF LayoutTransform. It changes the requested bitmap size,
        // but layout here is already measured in the unscaled local coordinate system.
        private double _taskScale = 1;
        public double TaskScale
        {
            get => _taskScale;
            set
            {
                if (!double.IsFinite(value) || value <= 0 || value == _taskScale) return;
                _taskScale = value;
                ResizeStrip();
            }
        }

        private bool _slideButtons = true;
        public bool SlideButtons
        {
            get => _slideButtons;
            set
            {
                _slideButtons = value;
                foreach (var tile in _order) tile.SlideButtons = value;
            }
        }

        public SuperbarMiddleAction MiddleAction { get; set; } = SuperbarMiddleAction.Launch;
        public bool WheelSwitch { get; set; }
        public Action<WindowSnapshot>? EndTaskRequested { get; set; }

        private TaskBandLayout Metrics => new(SmallIcons, Vertical, CombineMode);
        private int CompactWidth => Metrics.CompactWidth;
        private int RowHeight => Metrics.RowHeight;

        private bool HasLabel(TaskSlot slot) => CombineMode != SuperbarCombineMode.Always &&
            slot.Button.Windows.Count == 1;

        private void ResizeStrip()
        {
            var result = Metrics.Measure(_layout, _applications, RenderSize);
            Buttons.Width = result.Width;
            Buttons.Height = result.Height;
            DisplaySlots(result.Slots, result.Compact, result.LabelWidth);
        }
    }

    // Settings and the interactive strip use identical packing, even at fractional scales.
    internal sealed record TaskBandLayout(bool SmallIcons, bool Vertical, SuperbarCombineMode CombineMode)
    {
        internal int CompactWidth => SmallIcons ? 44 : 60;
        internal static Thickness TileMargin(bool vertical, bool small) =>
            vertical && !small ? new Thickness(0, 0, 0, 2) : default;
        internal int RowHeight => SmallIcons ? 30 : Vertical ? 48 : 40;
        private int MinLabelWidth => CompactWidth + 32;
        internal bool HasLabel(TaskSlot slot) => CombineMode != SuperbarCombineMode.Always && slot.Button.Windows.Count == 1;

        internal (IReadOnlyList<TaskSlot> Slots, double Compact, double LabelWidth, double Width, double Height)
            Measure(TaskGroupLayout layout, IReadOnlyList<TaskGroup> applications, Size availableSize)
        {
            var width = (int)Math.Floor(availableSize.Width + .001);
            var height = (int)Math.Floor(availableSize.Height + .001);
            int lanes = Math.Max(1, height / RowHeight);
            int compact = CompactWidth, labelWidth;

            // Use the same row breaks for deciding what to combine and how wide to
            // make the remaining labels. A partial row cannot lend space to the next.
            bool Fits(IReadOnlyList<TaskSlot> candidates, int available, int label)
            {
                int used = 0, rows = 1;
                foreach (var slot in candidates)
                {
                    int size = HasLabel(slot) ? label : compact;
                    if (size > available) return false;
                    if (used + size > available) { rows++; used = 0; }
                    if (rows > lanes) return false;
                    used += size;
                }
                return true;
            }

            var slots = CombineMode switch
            {
                SuperbarCombineMode.Always => layout.Arrange(applications, 0),
                SuperbarCombineMode.Never => layout.Arrange(applications, int.MaxValue),
                _ when width == 0 || height == 0 => layout.Arrange(applications, int.MaxValue),
                _ when Vertical => layout.Arrange(applications, height / RowHeight),
                _ => layout.ArrangeWhenFull(applications, items => Fits(items, width, MinLabelWidth))
            };
            if (Vertical)
            {
                // One full-width column, even for idle pins and grouped windows. Keep
                // fractional DIPs so the last physical pixel is covered at 125% DPI.
                double span = availableSize.Width > 0 ? availableSize.Width : CompactWidth;
                // The hidden vertical scrollbar measures with unbounded height. Let
                // the panel sum the actual rounded and animated button heights.
                return (slots, span, span, span, double.NaN);
            }
            else
            {
                int extent = width;
                labelWidth = SmallIcons ? 144 : 160;
                if (slots.All(s => !HasLabel(s)))
                    extent = Math.Max(width, (slots.Count + lanes - 1) / lanes * compact);
                else
                {
                    if (!Fits(slots, width, MinLabelWidth))
                    {
                        labelWidth = MinLabelWidth;
                        int upper = (slots.Count + lanes - 1) / lanes * MinLabelWidth;
                        while (extent < upper)
                        {
                            int mid = (extent + upper) / 2;
                            if (Fits(slots, mid, labelWidth)) upper = mid;
                            else extent = mid + 1;
                        }
                    }
                    else
                    {
                        int lower = MinLabelWidth;
                        while (lower < labelWidth)
                        {
                            int mid = (lower + labelWidth + 1) / 2;
                            if (Fits(slots, width, mid)) lower = mid;
                            else labelWidth = mid - 1;
                        }
                    }
                }
                return (slots, compact, labelWidth, Math.Max(availableSize.Width, extent), double.NaN);
            }
        }
    }
}
