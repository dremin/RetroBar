using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace RetroBar.Utilities
{
    internal partial class Settings
    {
        [JsonIgnore] public bool UsesSuperbar { get; internal set; }

        private bool _superbarSmallIcons, _superbarSlide = true;
        private int _superbarCombine;
        private int _superbarSideWidth;
        private string _superbarQuickLaunchPath = @"%appdata%\Microsoft\Internet Explorer\Quick Launch";
        private List<string> _superbarQuickLaunchOrder = [];
        private WinNumHotkeysOption _superbarHotkeys = WinNumHotkeysOption.WindowsDefault;
        private bool _showSuperbarThumbnails = true;
        private bool _showSuperbarQuickLaunch;
        private bool _showSuperbarMultiMon = true;
        private bool _superbarStartButtonMultiMon = true;
        private MultiMonOption _superbarMultiMonMode = MultiMonOption.AllTaskbars;

        public bool ShowSuperbarMultiMon { get => _showSuperbarMultiMon; set => Set(ref _showSuperbarMultiMon, value); }

        public bool SuperbarStartButtonMultiMon
        {
            get => _superbarStartButtonMultiMon;
            set => Set(ref _superbarStartButtonMultiMon, value);
        }

        public MultiMonOption SuperbarMultiMonMode
        {
            get => _superbarMultiMonMode;
            set => SetEnum(ref _superbarMultiMonMode, value);
        }

        public bool SuperbarSmallIcons { get => _superbarSmallIcons; set => Set(ref _superbarSmallIcons, value); }
        public bool SuperbarSlideButtons { get => _superbarSlide; set => Set(ref _superbarSlide, value); }
        public bool ShowSuperbarThumbnails { get => _showSuperbarThumbnails; set => Set(ref _showSuperbarThumbnails, value); }
        public bool ShowSuperbarQuickLaunch { get => _showSuperbarQuickLaunch; set => Set(ref _showSuperbarQuickLaunch, value); }

        // Superbar side bars resize in logical pixels. Classic themes keep their row-count slider.
        public const int SuperbarSideMinimum = 63;
        [JsonIgnore] public int SuperbarSideMaximum => TaskbarWidthLimit <= 1 ? SuperbarSideMinimum : 80 + (TaskbarWidthLimit - 1) * 40;
        public int SuperbarSideWidth
        {
            get => Math.Clamp(_superbarSideWidth, SuperbarSideMinimum, SuperbarSideMaximum);
            set => Set(ref _superbarSideWidth, Math.Clamp(value, SuperbarSideMinimum, SuperbarSideMaximum));
        }

        private void InitializeSideWidth()
        {
            // Retain an explicitly widened sidebar from releases that used classic steps.
            if (_superbarSideWidth == 0 && Theme == "Windows 7 Aero" && TaskbarWidth > 1)
                _superbarSideWidth = (SuperbarSmallIcons ? 62 : 80) + (TaskbarWidth - 1) * (SuperbarSmallIcons ? 30 : 40);
        }

        public int SuperbarCombineMode
        {
            get => _superbarCombine;
            set { if (value is >= 0 and <= 2) Set(ref _superbarCombine, value); }
        }
        public string SuperbarQuickLaunchPath
        {
            get => _superbarQuickLaunchPath;
            set { if (!string.IsNullOrWhiteSpace(value)) Set(ref _superbarQuickLaunchPath, value); }
        }
        public List<string> SuperbarQuickLaunchOrder
        {
            get => _superbarQuickLaunchOrder;
            set => Set(ref _superbarQuickLaunchOrder, value ?? []);
        }
        public WinNumHotkeysOption SuperbarWinNumHotkeysAction
        {
            get => _superbarHotkeys;
            set => SetEnum(ref _superbarHotkeys, value);
        }

        // Accept the first Aero builds' keys on load. Only the new names are serialized.
        public bool AeroSmallIcons { set => SuperbarSmallIcons = value; }
        public bool AeroSlideButtons { set => SuperbarSlideButtons = value; }
        public bool ShowAeroThumbnails { set => ShowSuperbarThumbnails = value; }
        public bool ShowAeroQuickLaunch { set => ShowSuperbarQuickLaunch = value; }
        public int AeroSideWidth { set => SuperbarSideWidth = value; }
        public int AeroCombineMode { set => SuperbarCombineMode = value; }
        public string AeroQuickLaunchPath { set => SuperbarQuickLaunchPath = value; }
        public List<string> AeroQuickLaunchOrder { set => SuperbarQuickLaunchOrder = value; }
        public WinNumHotkeysOption AeroWinNumHotkeysAction { set => SuperbarWinNumHotkeysAction = value; }
    }
}
