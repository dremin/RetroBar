using Microsoft.Win32;
using RetroBar.Utilities.Superbar;
using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;

namespace RetroBar.Controls.Superbar
{
    internal sealed class SuperbarPinEditor : Window
    {
        private sealed class PinItem : ListBoxItem
        {
            internal PinnedApp App { get; }

            internal PinItem(PinnedApp app)
            {
                App = app;
                Content = app.DisplayName;
                _ = ApplicationName.UpdateAsync(Dispatcher, name => Content = name, app);
            }
        }

        private readonly PinnedApp[] _original;
        private readonly ObservableCollection<PinItem> _items;
        private readonly ListBox _pins = new();
        private readonly TextBlock _path = new() { TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0,6,0,8) };

        internal static void Open(Window owner)
        {
            try { new SuperbarPinEditor(owner).ShowDialog(); }
            catch (Exception e) when (IsFileError(e)) { MessageBox.Show(owner, e.Message, owner.Title, MessageBoxButton.OK, MessageBoxImage.Warning); }
        }

        private static bool IsFileError(Exception e) => e is IOException or UnauthorizedAccessException or
            InvalidDataException or COMException or ArgumentException or System.Security.SecurityException;

        private SuperbarPinEditor(Window owner)
        {
            Owner = owner;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            Width = 496;
            Height = 355;
            MinWidth = 475;
            MinHeight = 245;
            FlowDirection = owner.FlowDirection;
            Background = SystemColors.ControlBrush;
            Title = (string)FindResource("superbar_pins");
            _original = SuperbarTaskStrip.ReadPins().ToArray();
            _items = new(_original.Select(app => new PinItem(app)));
            _pins.ItemsSource = _items;
            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            Button Add(string key, Action action)
            {
                var button = new Button { Content = FindResource(key), Padding = new Thickness(8,3,8,3),
                    MinWidth = 58, Margin = new Thickness(4,0,0,0) };
                button.Click += (_, _) =>
                {
                    try { action(); }
                    catch (Exception e) when (IsFileError(e)) { MessageBox.Show(this, e.Message, Title, MessageBoxButton.OK, MessageBoxImage.Warning); }
                };
                row.Children.Add(button);
                return button;
            }
            Add("superbar_pin_new", () =>
            {
                var dialog = new OpenFileDialog { Filter = (string)FindResource("superbar_pin_filter"),
                    DereferenceLinks = false, CheckFileExists = true, Title = Title };
                if (dialog.ShowDialog(this) != true) return;
                var item = _items.FirstOrDefault(p => p.App.LaunchPath.Equals(dialog.FileName, StringComparison.OrdinalIgnoreCase));
                if (item == null) _items.Add(item = new PinItem(SuperbarTaskStrip.PinFromFile(dialog.FileName)));
                _pins.SelectedItem = item;
                _pins.ScrollIntoView(item);
            });
            var remove = Add("superbar_unpin", () =>
            {
                int index = _pins.SelectedIndex;
                if (index < 0) return;
                _items.RemoveAt(index);
                _pins.SelectedIndex = Math.Min(index, _items.Count - 1);
            });
            Button up = null, down = null;
            void Move(int offset)
            {
                int index = _pins.SelectedIndex;
                if (index < 0 || index + offset < 0 || index + offset >= _items.Count) return;
                _items.Move(index, index + offset);
                _pins.SelectedIndex = index + offset;
                _pins.ScrollIntoView(_pins.SelectedItem);
                UpdateButtons();
            }
            up = Add("superbar_up", () => Move(-1));
            down = Add("superbar_down", () => Move(1));
            Add("ok_dialog", () =>
            {
                SuperbarTaskStrip.ApplyPins(_original, _items.Select(item => item.App).ToArray());
                DialogResult = true;
            }).IsDefault = true;
            Add("superbar_cancel", () => DialogResult = false).IsCancel = true;
            void UpdateButtons()
            {
                remove.IsEnabled = _pins.SelectedItem != null;
                up.IsEnabled = _pins.SelectedIndex > 0;
                down.IsEnabled = _pins.SelectedIndex >= 0 && _pins.SelectedIndex + 1 < _items.Count;
                _path.Text = (_pins.SelectedItem as PinItem)?.App.LaunchPath ?? "";
                _path.ToolTip = _path.Text;
            }
            _pins.SelectionChanged += (_, _) => UpdateButtons();
            _pins.SelectedIndex = _items.Count == 0 ? -1 : 0;
            UpdateButtons();
            var hint = new TextBlock { Text = (string)FindResource("superbar_pins_help"), TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0,0,0,10) };
            DockPanel.SetDock(hint,Dock.Top);
            DockPanel.SetDock(row,Dock.Bottom);
            DockPanel.SetDock(_path,Dock.Bottom);
            Content = new DockPanel { Margin = new Thickness(12), Children = { hint, row, _path, _pins } };
        }
    }
}
