#nullable enable
using RetroBar.Utilities.Superbar;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace RetroBar.Controls.Superbar
{
    internal sealed partial class WindowPicker
    {
        private bool _revealed;
        private Transition? _morph;
        private Rect _visibleBounds;
        private Rect _canvas = Rect.Empty;
        private readonly List<Layer> _outgoing = [];
        private readonly Stopwatch _moveTime = new();
        internal bool Morphing => _morph != null;
        internal double FrameOpacity => (double)GetValue(AlphaProperty);

        private void RevealFrame()
        {
            if (_revealed || IsFading || !IsVisible || !IsLoaded || _rebuildPending || _source is not { IsDisposed: false })
                return;
            ArrangePicker();
            if (IsFading || _rebuildPending) return;
            _revealed = true;
            PrepareHost();
            Animate(1);
        }

        // Resizing a visible layered HWND makes WPF wait for DWM and can present
        // a blank frame. Reserve the union of visible groups before the first fade.
        // If all groups have the same size, just slide the original window.
        private void PrepareHost()
        {
            if (!_passive || _strip == null || !_previewsEnabled || !SystemParameters.ClientAreaAnimation ||
                _source is not { IsDisposed: false } || !GetWindowRect(_source.Handle, out var rect)) return;
            var dpi = VisualTreeHelper.GetDpi(_anchor);
            var current = new Rect(rect.Left, rect.Top, rect.Right - rect.Left, rect.Bottom - rect.Top);
            var area = current;
            bool resize = false;
            foreach (var tile in _strip.Buttons.Children.OfType<TaskTile>())
            {
                var windows = tile.Group.Windows;
                if (windows.Count == 0 || tile.Exiting || !TryAnchorBounds(tile, out var bounds, out bool vertical) ||
                    WorkAreaFor(Center(bounds)) != _work) continue;
                var layout = MeasureGroup(windows, dpi);
                if (layout.Slot.IsEmpty) continue;
                int columns = vertical ? 1 : windows.Count, rows = vertical ? windows.Count : 1;
                var padding = _frame.Padding;
                double width = (layout.Slot.Width + CardMarginX) * columns + padding.Left + padding.Right;
                double height = (layout.Slot.Height + CardMarginY) * rows + layout.Toolbar + padding.Top + padding.Bottom;
                var size = new Size(Math.Round(width * dpi.DpiScaleX), Math.Round(height * dpi.DpiScaleY));
                resize |= size != current.Size;
                area.Union(TargetBounds(bounds, size, vertical, dpi));
            }
            if (!resize || !Reserve(area)) return;
            PlaceFrame(current, dpi);
            _glass.UpdateLayout();
            RefreshThumbnails(force: true);
        }

        private Rect TargetBounds(Rect bounds, Size size, bool vertical, DpiScale dpi)
        {
            var dest = Place(bounds, _work, size, vertical, 4 * (vertical ? dpi.DpiScaleX : dpi.DpiScaleY));
            return new Rect(new Point(Math.Round(dest.X), Math.Round(dest.Y)), size);
        }

        private bool Reserve(Rect area)
        {
            if (_canvas.Contains(area)) return true;
            // A previous slide may have moved the reserved surface. Reuse its
            // size and move just enough to cover both endpoints.
            if (!_canvas.IsEmpty)
            {
                var width = Math.Max(area.Width, _canvas.Width);
                var height = Math.Max(area.Height, _canvas.Height);
                area = new Rect(Math.Clamp(_canvas.Left, area.Right - width, area.Left),
                    Math.Clamp(_canvas.Top, area.Bottom - height, area.Top), width, height);
            }
            SizeToContent = SizeToContent.Manual;
            if (!MoveHost(area, moveOnly: area.Size == _canvas.Size))
            {
                if (_canvas.IsEmpty) SizeToContent = SizeToContent.WidthAndHeight;
                return false;
            }
            _canvas = area;
            return true;
        }

        private void PlaceFrame(Rect bounds, DpiScale dpi)
        {
            _visibleBounds = bounds;
            _glass.Margin = new Thickness((bounds.Left - _canvas.Left) / dpi.DpiScaleX,
                (bounds.Top - _canvas.Top) / dpi.DpiScaleY, (_canvas.Right - bounds.Right) / dpi.DpiScaleX,
                (_canvas.Bottom - bounds.Bottom) / dpi.DpiScaleY);
        }

        private sealed record Layer(Border Surface, ThumbnailSlot[] Slots, PickerItem[] Items, ToolbarRow[] Toolbars,
            Size Natural, Size Slot, bool Vertical, double StartWeight = 0)
        {
            internal double Weight { get; set; } = 1;
        }

        private sealed record Transition(Layer Next, Rect From, Rect To, Rect Envelope, DpiScale Dpi,
            Layer[][] Stacks);

        private Layer CaptureLayer(Border surface, DpiScale dpi)
        {
            surface.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var slot = _slots.Count == 0 ? default : new Size(_slots[0].Width, _slots[0].Height);
            // Match SizeToContent's rounding of the complete window. Even half a
            // pixel of apparent height loss would rescale every thumbnail in a row.
            var size = new Size(Math.Round(surface.DesiredSize.Width * dpi.DpiScaleX) / dpi.DpiScaleX,
                Math.Round(surface.DesiredSize.Height * dpi.DpiScaleY) / dpi.DpiScaleY);
            return new Layer(surface, _slots.ToArray(), _items.ToArray(), _toolbars.ToArray(),
                size, slot, _verticalLayout);
        }

        private Layer IncomingLayer(IReadOnlyList<WindowSnapshot> windows, DpiScale dpi)
        {
            // Reversing A -> B -> A should reverse the existing fade, not register
            // another copy of A over its still-visible DWM thumbnails.
            var returning = _slots.Count == 0 ? null : _outgoing.Find(layer => layer.Slots.Length == windows.Count &&
                layer.Items.Select(item => item.Target).SequenceEqual(windows));
            _slots.Clear();
            _items.Clear();
            _toolbars.Clear();
            _targets.Clear();
            _targets.AddRange(windows);
            _selection = new(0);
            if (returning != null)
            {
                _outgoing.Remove(returning);
                _frame = returning.Surface;
                _frame.IsHitTestVisible = true;
                _slots.AddRange(returning.Slots);
                _items.AddRange(returning.Items);
                _toolbars.AddRange(returning.Toolbars);
                return returning;
            }
            _frame = new Border { Padding = _frame.Padding };
            _glass.Children.Add(_frame);
            BuildContent();
            return CaptureLayer(_frame, dpi);
        }

        internal bool ChangeGroup(TaskTile next, IReadOnlyList<WindowSnapshot> windows)
        {
            if (!_passive || !IsLoaded || !_revealed || IsFading || _rebuildPending || !_previewsEnabled ||
                _source is not { IsDisposed: false } || windows.Count == 0 ||
                !GetWindowRect(_source.Handle, out var rect)) return false;
            var previousAnchor = _anchor;
            _anchor = next;
            if (!TryAnchorBounds(out var bounds, out var vertical) || _verticalLayout != vertical ||
                WorkAreaFor(Center(bounds)) != _work)
            {
                _anchor = previousAnchor;
                return false;
            }
            var start = Morphing || !_canvas.IsEmpty ? _visibleBounds :
                new Rect(rect.Left, rect.Top, rect.Right - rect.Left, rect.Bottom - rect.Top);
            StopMotion();
            ClearPeek();
            CancelPress();
            StopScrolling();
            // A second hover can arrive mid-transition. Keep the actual surfaces
            // and their natural sizes, including partially faded thumbnails.
            _frame.IsHitTestVisible = false;
            var dpi = VisualTreeHelper.GetDpi(_anchor);
            _outgoing.Add(_morph?.Next ?? CaptureLayer(_frame, dpi));
            for (int i = _outgoing.Count - 1; i >= 0; i--)
            {
                var layer = _outgoing[i];
                if (layer.Weight < .5 / 255) RemoveLayer(i);
                else _outgoing[i] = layer with { StartWeight = layer.Weight };
            }
            var incoming = IncomingLayer(windows, dpi);
            var size = new Size(Math.Round(incoming.Natural.Width * dpi.DpiScaleX),
                Math.Round(incoming.Natural.Height * dpi.DpiScaleY));
            var end = TargetBounds(bounds, size, vertical, dpi);
            var envelope = Rect.Empty;
            if (start.Size != end.Size || start.X != Math.Round(start.X) || start.Y != Math.Round(start.Y))
            {
                var union = Rect.Union(start, end);
                envelope = new Rect(new Point(Math.Floor(union.Left), Math.Floor(union.Top)),
                    new Point(Math.Ceiling(union.Right), Math.Ceiling(union.Bottom)));
            }
            // DWM draws the most recently registered thumbnail on top. A reversal
            // changes the target, but preserves that order. Blend matching rows
            // together even if a third group interrupts the switch.
            var stacks = _outgoing.Append(incoming).Where(layer => layer.Slots.Length > 0)
                .OrderByDescending(layer => _glass.Children.IndexOf(layer.Surface))
                .GroupBy(layer => (layer.Natural, layer.Slot, layer.Slots.Length))
                .Select(group => group.ToArray()).ToArray();
            _morph = new Transition(incoming, start, end, envelope, dpi, stacks);
            _visibleBounds = start;
            // New or scrolled-in groups can extend beyond the original reservation.
            if (!SystemParameters.ClientAreaAnimation || (!envelope.IsEmpty && !Reserve(envelope)))
            {
                EndMorph();
                QueueLayout();
                return true;
            }
            if (!Morphing || IsFading) return true;
            ApplyMorph(0);
            if (Morphing && !IsFading)
            {
                _moveTime.Restart();
                CompositionTarget.Rendering += MoveTick;
            }
            return true;
        }

        private bool MoveHost(Rect bounds, bool moveOnly = false) => _source is { IsDisposed: false } &&
            SetWindowPos(_source.Handle, 0, (int)bounds.Left, (int)bounds.Top,
                (int)bounds.Width, (int)bounds.Height, moveOnly ? 0x0215u : 0x0214u); // Keep activation and Z order.

        private void MoveTick(object? sender, EventArgs e)
        {
            var t = Math.Clamp(_moveTime.Elapsed.TotalMilliseconds / 400, 0, 1);
            ApplyMorph(TransitionProgress(t));
            if (t < 1 || !Morphing || IsFading) return;
            EndMorph();
            QueueLayout();
        }

        private void StopMotion()
        {
            CompositionTarget.Rendering -= MoveTick;
            _moveTime.Stop();
        }

        internal static double TransitionProgress(double t) =>
            t < .1 ? t * t / .1 : 1 - (1 - t) * (1 - t) / .9;

        private void ApplyMorph(double amount)
        {
            if (_morph is not { } m || _source is not { IsDisposed: false } || IsFading) return;
            double Lerp(double a, double b) => a + (b - a) * amount;
            // Rounding the height here changes the width of every card in a
            // height-limited row. Round only the HWND and final DWM rectangles.
            var bounds = new Rect(Lerp(m.From.Left, m.To.Left), Lerp(m.From.Top, m.To.Top),
                Lerp(m.From.Width, m.To.Width), Lerp(m.From.Height, m.To.Height));
            if (m.Envelope.IsEmpty)
            {
                bounds = new Rect(new Point(Math.Round(bounds.X), Math.Round(bounds.Y)), m.To.Size);
                // DWM and WPF present independently. Translate the whole host
                // when only its position changes, keeping all client offsets fixed.
                if (!_canvas.IsEmpty) _canvas.Offset(bounds.Location - _visibleBounds.Location);
                _visibleBounds = bounds;
                MoveHost(_canvas.IsEmpty ? bounds : _canvas, moveOnly: true);
                if (_morph != m || IsFading) return;
            }
            else
            {
                PlaceFrame(bounds, m.Dpi);
            }
            var space = new Size(_visibleBounds.Width / m.Dpi.DpiScaleX, _visibleBounds.Height / m.Dpi.DpiScaleY);
            foreach (var layer in _outgoing) Fit(layer, space, layer.StartWeight * (1 - amount));
            Fit(m.Next, space, Lerp(m.Next.StartWeight, 1));
            // Each matching row has a single caption, outline and toolbar.
            // Blending two copies darkens even identical text half way through.
            foreach (var stack in m.Stacks)
            {
                var foreground = stack[0];
                double total = 0;
                foreach (var layer in stack)
                {
                    total += layer.Weight;
                    if (layer.Weight > foreground.Weight) foreground = layer;
                }
                foreach (var layer in stack)
                    layer.Surface.Opacity = layer == foreground ? Math.Min(1, total) : 0;
            }
            _glass.UpdateLayout();
            _background?.Update();
            if (_morph != m || _source is not { IsDisposed: false } || IsFading) return;
            RefreshTransition(m, FrameOpacity);
        }

        private void RefreshTransition(Transition m, double opacity, bool fadeOnly = false)
        {
            if (_source is not { IsDisposed: false }) return;
            long now = Environment.TickCount64;
            foreach (var stack in m.Stacks)
            {
                for (int i = 0; i < stack[0].Slots.Length; i++)
                {
                    var viewport = fadeOnly || stack.Length == 1 ? null : BlendSize(stack, i, m.Dpi);
                    // With source-over composition, fading both images to 50% lets
                    // 25% of the glass through. Give each image its intended share
                    // of the pixels left uncovered by the images above it.
                    double remaining = 1;
                    foreach (var layer in stack)
                    {
                        var slot = layer.Slots[i];
                        double weight = opacity * layer.Weight;
                        double alpha = remaining > 0 ? Math.Min(1, weight / remaining) : 0;
                        if (fadeOnly) slot.SetOpacity(alpha);
                        else slot.Refresh(this, _source.Handle, alpha, now, true, viewport);
                        if (slot.Handle != 0) remaining -= weight;
                    }
                }
            }
        }

        // Weight the fitted rectangles with the same values as the images.
        // Reversing a transition then starts at the exact viewport on screen.
        private static Size? BlendSize(Layer[] stack, int index, DpiScale dpi)
        {
            double width = 0, height = 0, total = 0;
            foreach (var layer in stack)
            {
                var slot = layer.Slots[index];
                double weight = layer.Weight;
                if (slot.Handle == 0 || weight == 0) continue;
                var fitted = slot.FittedSize(dpi);
                width += weight * fitted.Width;
                height += weight * fitted.Height;
                total += weight;
            }
            return total == 0 ? null : new Size(Math.Round(width / total), Math.Round(height / total));
        }

        // Only thumbnail slots shrink. Text, close buttons and toolbars keep their DPI.
        private static void Fit(Layer layer, Size space, double weight)
        {
            layer.Weight = weight;
            // Preserve the at-rest alignment on a slide. Re-centering a
            // fractional-DPI layout changes caption rasterization for one frame.
            bool natural = space == layer.Natural;
            layer.Surface.HorizontalAlignment = natural ? HorizontalAlignment.Stretch : HorizontalAlignment.Center;
            layer.Surface.VerticalAlignment = natural ? VerticalAlignment.Stretch : VerticalAlignment.Center;
            int count = layer.Slots.Length;
            if (count == 0)
            {
                layer.Surface.Opacity = weight;
                return;
            }
            double width = layer.Slot.Width, height = layer.Slot.Height;
            double dx = (space.Width - layer.Natural.Width) / (layer.Vertical ? 1 : count);
            double dy = (space.Height - layer.Natural.Height) / (layer.Vertical ? count : 1);
            double scale = Math.Clamp(1 + Math.Min(dx / width, dy / height), .01, 1);
            for (int i = 0; i < count; i++)
            {
                var slot = layer.Slots[i];
                slot.Width = Math.Max(1, width * scale);
                slot.Height = Math.Max(1, height * scale);
                layer.Items[i].Select.Width = slot.Width + CardMarginX - 4;
                if (i < layer.Toolbars.Length) layer.Toolbars[i].Panel.MaxWidth = slot.Width;
            }
        }

        private void RemoveLayer(int index)
        {
            var layer = _outgoing[index];
            foreach (var slot in layer.Slots) slot.Release();
            _glass.Children.Remove(layer.Surface);
            _outgoing.RemoveAt(index);
        }

        private void EndMorph()
        {
            if (_morph is not { } m) return;
            _morph = null;
            StopMotion();
            while (_outgoing.Count > 0) RemoveLayer(_outgoing.Count - 1);
            Fit(m.Next, m.Next.Natural, 1);
            _frame.Opacity = 1;
            if (_closing || _source is not { IsDisposed: false }) return;
            if (_canvas.Contains(m.To))
                PlaceFrame(m.To, m.Dpi);
            else if (!_canvas.IsEmpty || !m.Envelope.IsEmpty || _visibleBounds != m.To)
            {
                _canvas = Rect.Empty;
                _glass.Margin = default;
                MoveHost(m.To);
                SizeToContent = SizeToContent.WidthAndHeight;
            }
            _glass.UpdateLayout();
            _background?.Update();
            RefreshThumbnails(force: true);
        }
    }
}
