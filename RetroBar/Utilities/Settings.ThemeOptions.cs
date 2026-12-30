using System.Collections.Generic;
using System.ComponentModel;
using System.Text.Json.Serialization;

namespace RetroBar.Utilities
{
    internal partial class Settings
    {
        [JsonIgnore] public bool CurrentMultiMon
        {
            get => UsesSuperbar ? ShowSuperbarMultiMon : ShowMultiMon;
            set { if (UsesSuperbar) ShowSuperbarMultiMon = value; else ShowMultiMon = value; }
        }

        [JsonIgnore] public bool CurrentStartButtonMultiMon
        {
            get => UsesSuperbar ? SuperbarStartButtonMultiMon : ShowStartButtonMultiMon;
            set { if (UsesSuperbar) SuperbarStartButtonMultiMon = value; else ShowStartButtonMultiMon = value; }
        }

        [JsonIgnore] public MultiMonOption CurrentMultiMonMode
        {
            get => UsesSuperbar ? SuperbarMultiMonMode : MultiMonMode;
            set { if (UsesSuperbar) SuperbarMultiMonMode = value; else MultiMonMode = value; }
        }

        [JsonIgnore] public ClockClickOption CurrentClockAction
        {
            get => UsesAero ? AeroClockAction : ClockClickAction;
            set { if (UsesAero) AeroClockAction = value; else ClockClickAction = value; }
        }
        [JsonIgnore] public string CurrentQuickLaunchPath
        {
            get => UsesSuperbar ? SuperbarQuickLaunchPath : QuickLaunchPath;
            set { if (UsesSuperbar) SuperbarQuickLaunchPath = value; else QuickLaunchPath = value; }
        }
        [JsonIgnore] public List<string> CurrentQuickLaunchOrder
        {
            get => UsesSuperbar ? SuperbarQuickLaunchOrder : QuickLaunchOrder;
            set { if (UsesSuperbar) SuperbarQuickLaunchOrder = value; else QuickLaunchOrder = value; }
        }
        [JsonIgnore] public bool CurrentSlideButtons
        {
            get => UsesSuperbar ? SuperbarSlideButtons : SlideTaskbarButtons;
            set { if (UsesSuperbar) SuperbarSlideButtons = value; else SlideTaskbarButtons = value; }
        }
        [JsonIgnore] public WinNumHotkeysOption CurrentWinNumHotkeysAction
        {
            get
            {
                var selected = UsesSuperbar ? SuperbarWinNumHotkeysAction : WinNumHotkeysAction;
                return selected == WinNumHotkeysOption.InvokeQuickLaunch && !CurrentQuickLaunch
                    ? WinNumHotkeysOption.WindowsDefault : selected;
            }
            set
            {
                if (value == WinNumHotkeysOption.InvokeQuickLaunch && !CurrentQuickLaunch) return;
                if (UsesSuperbar) SuperbarWinNumHotkeysAction = value; else WinNumHotkeysAction = value;
            }
        }

        [JsonIgnore]
        public bool CurrentThumbnails
        {
            get => UsesSuperbar ? ShowSuperbarThumbnails : ShowTaskThumbnails;
            set { if (UsesSuperbar) ShowSuperbarThumbnails = value; else ShowTaskThumbnails = value; }
        }

        [JsonIgnore]
        public bool CurrentQuickLaunch
        {
            get => UsesSuperbar ? ShowSuperbarQuickLaunch : ShowQuickLaunch;
            set { if (UsesSuperbar) ShowSuperbarQuickLaunch = value; else ShowQuickLaunch = value; }
        }

        [JsonIgnore]
        public bool CurrentDesktopButton
        {
            get => UsesAero ? ShowAeroDesktopButton : ShowDesktopButton;
            set { if (UsesAero) ShowAeroDesktopButton = value; else ShowDesktopButton = value; }
        }

        [JsonIgnore]
        public bool CurrentDesktopPeek
        {
            get => UsesAero ? AeroDesktopPeek : PeekAtDesktop;
            set { if (UsesAero) AeroDesktopPeek = value; else PeekAtDesktop = value; }
        }

        // Computed values refresh bindings without triggering another settings write.
        private sealed class ThemeOptionChangedEventArgs(string name) : PropertyChangedEventArgs(name) { }

        private void NotifyThemeOptions(string name)
        {
            void Raise(string key) => PropertyChanged?.Invoke(this, new ThemeOptionChangedEventArgs(key));
            if (name == nameof(Theme))
            {
                Raise(nameof(UsesAero));
                Raise(nameof(UsesSuperbar));
            }
            if (name is nameof(Theme) or nameof(ShowMultiMon) or nameof(ShowSuperbarMultiMon))
                Raise(nameof(CurrentMultiMon));
            if (name is nameof(Theme) or nameof(ShowStartButtonMultiMon) or nameof(SuperbarStartButtonMultiMon))
                Raise(nameof(CurrentStartButtonMultiMon));
            if (name is nameof(Theme) or nameof(MultiMonMode) or nameof(SuperbarMultiMonMode))
                Raise(nameof(CurrentMultiMonMode));
            if (name is nameof(Theme) or nameof(ShowSuperbarThumbnails) or nameof(ShowTaskThumbnails))
                Raise(nameof(CurrentThumbnails));
            if (name is nameof(Theme) or nameof(ShowSuperbarQuickLaunch) or nameof(ShowQuickLaunch))
                Raise(nameof(CurrentQuickLaunch));
            if (name is nameof(Theme) or nameof(ShowAeroDesktopButton) or nameof(ShowDesktopButton))
                Raise(nameof(CurrentDesktopButton));
            if (name is nameof(Theme) or nameof(AeroDesktopPeek) or nameof(PeekAtDesktop))
                Raise(nameof(CurrentDesktopPeek));
            if (name is nameof(Theme) or nameof(AeroClockAction) or nameof(ClockClickAction))
                Raise(nameof(CurrentClockAction));
            if (name is nameof(Theme) or nameof(SuperbarQuickLaunchPath) or nameof(QuickLaunchPath))
                Raise(nameof(CurrentQuickLaunchPath));
            if (name is nameof(Theme) or nameof(SuperbarQuickLaunchOrder) or nameof(QuickLaunchOrder))
                Raise(nameof(CurrentQuickLaunchOrder));
            if (name is nameof(Theme) or nameof(SuperbarSlideButtons) or nameof(SlideTaskbarButtons))
                Raise(nameof(CurrentSlideButtons));
            if (name is nameof(Theme) or nameof(SuperbarWinNumHotkeysAction) or nameof(WinNumHotkeysAction)
                or nameof(ShowSuperbarQuickLaunch) or nameof(ShowQuickLaunch))
                Raise(nameof(CurrentWinNumHotkeysAction));
        }
    }
}
