using RetroBar.Controls.Aero;
using RetroBar.Controls.Superbar;
using RetroBar.Utilities;
using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace RetroBar
{
    public partial class PropertiesWindow
    {
        private void UpdateAeroOptions(string property = null)
        {
            var settings = Settings.Instance;
            bool active = settings.UsesAero;
            if (property == null || property is nameof(Settings.Theme) or nameof(Settings.Edge))
            {
                if (!active && AeroTab.IsSelected) PropertiesTabs.SelectedIndex = 0;
                var modern = active ? Visibility.Visible : Visibility.Collapsed;
                var classic = active ? Visibility.Collapsed : Visibility.Visible;
                AeroTab.Visibility = AeroBarSample.Visibility = AeroTraySample.Visibility = cbDesktopPeek.Visibility = modern;
                ClassicBarSample.Visibility = ClassicTraySample.Visibility = classic;
                cbAllowAlternateMaximizedAppearance.Visibility = classic;
                cbAllowBlurBehind.Visibility = active || !ManagedShell.Common.Helpers.EnvironmentHelper.IsWindows10OrBetter
                    ? Visibility.Collapsed : Visibility.Visible;
            }
            if (!active)
            {
                AeroBarSample.Content = AeroTraySample.Content = AeroTab.Content = null;
                return;
            }
            if (AeroTab.Content is not AeroOptions options)
            {
                options = new AeroOptions();
                AeroTab.Content = options;
            }
            if (property == null || property is nameof(Settings.Theme) or nameof(Settings.AeroColorizationColor) or nameof(Settings.AeroTransparent))
            {
                options.ReadColor();
                foreach (var host in new[] { AeroBarSample, AeroTraySample, options.AeroOptionsSample })
                    (host.Content as AeroTaskbarSample)?.RefreshColor();
            }
            if (property != null && property is not (nameof(Settings.Theme) or nameof(Settings.Edge)
                or nameof(Settings.ShowClock) or nameof(Settings.ShowInputLanguage) or nameof(Settings.RowCount) or nameof(Settings.SuperbarSideWidth)
                or nameof(Settings.TaskbarScale) or nameof(Settings.CollapseNotifyIcons)
                or nameof(Settings.ShowClockSeconds) or nameof(Settings.OverrideClockFormat) or nameof(Settings.ClockFormat)
                or nameof(Settings.OverrideAMPMDesignators) or nameof(Settings.AMDesignator) or nameof(Settings.PMDesignator)
                or nameof(Settings.SuperbarSmallIcons) or nameof(Settings.SuperbarCombineMode)
                or nameof(Settings.ShowAeroDesktopButton))) return;
            var clockCulture = Controls.Clock.GetClockCulture();
            void Sample(ContentControl container, bool tray)
            {
                var sample = new AeroTaskbarSample((Dock)settings.Edge, settings.SuperbarSmallIcons,
                    (SuperbarCombineMode)settings.SuperbarCombineMode,
                    settings.RowCount,
                    settings.TaskbarScale, settings.ShowClock, settings.ShowAeroDesktopButton, settings.CollapseNotifyIcons,
                    tray, clockCulture, settings.ShowInputLanguage, settings.SuperbarSideWidth);
                AutomationProperties.SetName(sample, (string)FindResource("aero_preview"));
                container.Content = sample;
            }
            Sample(AeroBarSample, false);
            Sample(options.AeroOptionsSample, false);
            Sample(AeroTraySample, true);
        }
    }
}
