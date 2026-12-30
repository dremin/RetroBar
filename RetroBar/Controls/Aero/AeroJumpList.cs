#nullable enable
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace RetroBar.Controls.Aero
{
    internal static class AeroJumpList
    {
        internal static void Apply(ContextMenu menu)
        {
            if (SystemParameters.HighContrast) return;
            menu.Resources = new ResourceDictionary
            {
                Source = new Uri("/RetroBar;component/Controls/Aero/JumpListTheme.xaml", UriKind.Relative)
            };
            menu.Style = (Style)menu.Resources["JumpMenu"];
            var side = menu.Placement;
            menu.CustomPopupPlacementCallback = (size, target, _) =>
            {
                double x = (target.Width - size.Width) / 2, y = (target.Height - size.Height) / 2;
                bool vertical = side is PlacementMode.Left or PlacementMode.Right;
                if (vertical) x = side == PlacementMode.Left ? -size.Width : target.Width;
                else y = side == PlacementMode.Top ? -size.Height : target.Height;
                return [new CustomPopupPlacement(new Point(x, y),
                    vertical ? PopupPrimaryAxis.Vertical : PopupPrimaryAxis.Horizontal)];
            };

            AeroGlass? glass = null;
            menu.Opened += (_, _) =>
            {
                menu.ApplyTemplate();
                if (menu.Template.FindName("Glass", menu) is Border frame)
                    glass = new AeroGlass(null, frame);
            };
            menu.Closed += (_, _) => { glass?.Dispose(); glass = null; };
        }
    }
}
