using ManagedShell.AppBar;
using RetroBar.Controls.Superbar;
using RetroBar.Utilities;
using System.Windows;

namespace RetroBar
{
    public partial class PropertiesWindow
    {
        private void UpdateSuperbarOptions()
        {
            var settings = Settings.Instance;
            bool active = settings.UsesSuperbar;
            if (!active && SuperbarTab.IsSelected) PropertiesTabs.SelectedIndex = 0;
            SuperbarTab.Visibility = sldSuperbarSideWidth.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
            ClassicQuickLaunch.Visibility = sldTaskbarWidth.Visibility = active ? Visibility.Collapsed : Visibility.Visible;
            SideWidthLabel.Target = active ? sldSuperbarSideWidth : sldTaskbarWidth;
            cbSlideTaskbarButtons.Visibility = active || settings.Edge is AppBarEdge.Top or AppBarEdge.Bottom
                ? Visibility.Visible : Visibility.Collapsed;
            if (!active)
            {
                SuperbarTab.Content = null;
            }
            else if (SuperbarTab.Content == null)
            {
                var options = new SuperbarOptions();
                options.QuickLaunchLocation.Click += SetQuickLaunchLocation_OnClick;
                SuperbarTab.Content = options;
            }
        }
    }
}
