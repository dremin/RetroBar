#nullable enable
using RetroBar.Utilities.Superbar;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace RetroBar.Controls.Superbar
{
    internal sealed record ThumbnailCommand(int Id, ImageSource? Icon, string Tip, int Flags)
    {
        internal bool Visible => (Flags & 8) == 0;
        internal bool Enabled => (Flags & 17) == 0;
        internal bool Dismiss => (Flags & 2) != 0;
    }

    internal sealed partial class WindowPicker
    {
        private const int ToolbarHeight = 26;
        private readonly List<ToolbarRow> _toolbars = [];
        private sealed class ToolbarRow(WindowSnapshot target, UniformGrid panel)
        {
            internal WindowSnapshot Target { get; } = target;
            internal UniformGrid Panel { get; } = panel;
            internal IReadOnlyList<ThumbnailCommand>? Commands;
        }

        private IReadOnlyList<ThumbnailCommand> Commands(WindowSnapshot target) =>
            _strip?.ThumbnailButtons?.Invoke(target) ?? Array.Empty<ThumbnailCommand>();

        private void AddToolbar(Grid area, Button select, WindowSnapshot target)
        {
            // A sibling of the selection button: a media command never selects the window.
            area.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            area.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var panel = new UniformGrid
            {
                Rows = 1, Height = ToolbarHeight, HorizontalAlignment = HorizontalAlignment.Center,
                MaxWidth = select.Width - 14, Background = Brushes.Transparent
            };
            Grid.SetRow(panel, 1);
            area.Children.Add(panel);
            var row = new ToolbarRow(target, panel);
            _toolbars.Add(row);
            Fill(row, Commands(target));
        }

        private void UpdateToolbars()
        {
            foreach (var row in _toolbars)
            {
                var commands = Commands(row.Target);
                if (ReferenceEquals(row.Commands, commands)) continue;
                if (commands.Any(b => b.Visible) != (row.Panel.Visibility == Visibility.Visible))
                {
                    QueueLayout(rebuild: true);
                    return;
                }
                Fill(row, commands);
            }
        }

        private void Fill(ToolbarRow row, IReadOnlyList<ThumbnailCommand> commands)
        {
            row.Commands = commands;
            var panel = row.Panel;
            var visible = commands.Where(b => b.Visible).Take(7).ToArray();
            panel.Visibility = visible.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            panel.Width = Math.Min(panel.MaxWidth, 26 * visible.Length);
            while (panel.Children.Count > visible.Length) panel.Children.RemoveAt(panel.Children.Count - 1);
            for (int i = 0; i < visible.Length; i++)
            {
                var command = visible[i];
                if (i == panel.Children.Count)
                {
                    var created = new Button
                    {
                        Focusable = !_passive, Padding = new Thickness(0), Height = 23,
                        Margin = new Thickness(.5, 0, .5, 3), BorderThickness = new Thickness(1),
                        BorderBrush = new SolidColorBrush(Color.FromArgb(132, 45, 69, 89))
                    };
                    created.Click += (_, _) =>
                    {
                        if (created.Tag is ThumbnailCommand clicked) InvokeCommand(row.Target, clicked);
                    };
                    panel.Children.Add(created);
                }
                var button = (Button)panel.Children[i];
                if (button.IsPressed && button.Tag is ThumbnailCommand old && old.Id != command.Id)
                    button.ReleaseMouseCapture();
                button.Tag = command;
                button.IsEnabled = command.Enabled;
                button.Opacity = command.Enabled || (command.Flags & 16) != 0 ? 1 : .46;
                button.ToolTip = command.Tip.Length == 0 ? null : command.Tip;
                button.Background = (command.Flags & 4) != 0 ? Brushes.Transparent :
                    new LinearGradientBrush(Color.FromArgb(225, 255, 255, 255), Color.FromArgb(185, 159, 198, 229), 90);
                button.BorderThickness = new Thickness((command.Flags & 4) != 0 ? 0 : 1);
                AutomationProperties.SetName(button, command.Tip);
                button.Content = command.Icon != null
                    ? new Image { Source = command.Icon, Width = 16, Height = 16, Stretch = Stretch.Uniform }
                    : new TextBlock { Text = command.Tip, TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 10 };
            }
        }

        private void InvokeCommand(WindowSnapshot target, ThumbnailCommand command)
        {
            ClearPeek();
            if (Morphing || !CanInvoke(target) || target.ProcessId == 0 || target.ProcessId == Environment.ProcessId ||
                !command.Enabled || !command.Visible || command.Id is < 0 or > ushort.MaxValue) return;
            // A player can update the icon while a click is in flight. Command identity
            // belongs to the target HWND and button ID, independently of its bitmap.
            var current = Commands(target).FirstOrDefault(b => b.Id == command.Id);
            if (current is not { Enabled: true, Visible: true }) return;
            const int wmCommand = 0x111, thumbClicked = 0x1800;
            if (PostMessageW(target.Handle, wmCommand, (thumbClicked << 16) | command.Id, 0) && current.Dismiss)
                FadeOut();
        }
    }
}
