using RetroBar.Utilities;
using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace RetroBar.Controls.Aero
{
    internal partial class AeroOptions : UserControl
    {
        private bool _editingColor;
        private bool _colorsReady;

        internal AeroOptions()
        {
            InitializeComponent();
            InitializeColors();
        }

        private void InitializeColors()
        {
            uint[] colors = [0x74B8FC, 0x627386, 0x66D4C2, 0x75AD5D, 0xA7C948, 0xF3D55D, 0xECA15A, 0xD36C48,
                             0xCD4B59, 0xDD7799, 0xA589DB, 0x7764B9, 0x5B8BC4, 0x98844C, 0xB7ADA1, 0xE7EEF3];
            foreach (var rgb in colors)
            {
                var color = Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
                var fill = new LinearGradientBrush(color, Color.FromRgb((byte)(color.R * .68),
                    (byte)(color.G * .68), (byte)(color.B * .68)), 90);
                fill.GradientStops.Add(new GradientStop(Color.FromRgb((byte)((255 + color.R) / 2),
                    (byte)((255 + color.G) / 2), (byte)((255 + color.B) / 2)), .47));
                fill.GradientStops.Add(new GradientStop(color, .51));
                var chip = new Border { Background = fill, CornerRadius = new CornerRadius(2),
                    BorderBrush = Brushes.White, BorderThickness = new Thickness(1) };
                var button = new Button
                {
                    Tag = rgb, Height = 31, MinWidth = 0, Padding = new Thickness(1), Margin = new Thickness(2),
                    HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch,
                    Content = chip, ToolTip = $"#{rgb:X6}"
                };
                AutomationProperties.SetName(button, $"{FindResource("aero_color_pick")} #{rgb:X6}");
                button.Click += (_, _) => Settings.Instance.AeroColorizationColor =
                    (Settings.Instance.AeroColorizationColor & 0xff000000u) | rgb;
                ColorSwatches.Children.Add(button);
            }
            _colorsReady = true;
        }

        internal void ReadColor()
        {
            uint value = Settings.Instance.AeroColorizationColor;
            uint rgb = value & 0xffffff;
            var color = Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
            SelectedColor.Background = new SolidColorBrush(color);
            ColorCode.Text = $"#{rgb:X6}";
            foreach (var chip in ColorSwatches.Children.OfType<Button>())
            {
                bool selected = (uint)chip.Tag == rgb;
                chip.BorderThickness = new Thickness(selected ? 2 : 1);
                chip.BorderBrush = selected ? SystemColors.HighlightBrush : SystemColors.ControlDarkBrush;
            }
            if (!_editingColor)
            {
                _editingColor = true;
                try
                {
                    var source = System.Drawing.Color.FromArgb(color.R, color.G, color.B);
                    Hue.Value = source.GetHue();
                    Saturation.Value = source.GetSaturation() * 100;
                    Brightness.Value = source.GetBrightness() * 100;
                    ColorIntensity.Value = (int)(((value >> 24) / 255d - .1) / .75 * 100 + 10);
                }
                finally { _editingColor = false; }
            }
            StrengthValue.Text = $"{ColorIntensity.Value:0}%";
        }

        private void IntensityChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (!_colorsReady || _editingColor) return;
            // Invert the Win7 encoder with ceiling, as ThemeUI truncates when decoding.
            uint alpha = (uint)Math.Ceiling(((e.NewValue - 10) * .0075 + .1) * 255);
            SetColor((Settings.Instance.AeroColorizationColor & 0xffffff) | alpha << 24);
        }

        private void MixChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (!_colorsReady || _editingColor) return;
            double h = Hue.Value / 60, s = Saturation.Value / 100, l = Brightness.Value / 100;
            double c = (1 - Math.Abs(2 * l - 1)) * s, x = c * (1 - Math.Abs(h % 2 - 1));
            var (r, g, b) = h switch
            {
                < 1 => (c, x, 0d), < 2 => (x, c, 0d), < 3 => (0d, c, x),
                < 4 => (0d, x, c), < 5 => (x, 0d, c), _ => (c, 0d, x)
            };
            uint Channel(double v) => (uint)Math.Clamp(Math.Round((v + l - c / 2) * 255), 0, 255);
            SetColor((Settings.Instance.AeroColorizationColor & 0xff000000) | Channel(r) << 16 | Channel(g) << 8 | Channel(b));
        }

        private void SetColor(uint color)
        {
            _editingColor = true;
            try { Settings.Instance.AeroColorizationColor = color; }
            finally { _editingColor = false; }
        }

        private void RestoreColors_Click(object sender, RoutedEventArgs e)
        {
            Settings.Instance.AeroColorizationColor = 0x6B74B8FC;
            Settings.Instance.AeroTransparent = true;
            ReadColor();
        }
    }
}
