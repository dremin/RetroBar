using System.Text.Json.Serialization;

namespace RetroBar.Utilities
{
    internal partial class Settings
    {
        internal bool AeroResourcesLoaded { get; set; }
        [JsonIgnore] public bool UsesAero => Theme == "Windows 7 Aero" && AeroResourcesLoaded;

        private bool _aeroTransparent = true;
        private uint _aeroColor = 0x6B74B8FC;
        private ClockClickOption _aeroClock = ClockClickOption.OpenAeroCalendar;
        private bool _showAeroDesktopButton = true;
        private bool _aeroDesktopPeek = true;

        public bool AeroTransparent { get => _aeroTransparent; set => Set(ref _aeroTransparent, value); }
        public uint AeroColorizationColor { get => _aeroColor; set => Set(ref _aeroColor, value); }
        public bool AeroDesktopPeek { get => _aeroDesktopPeek; set => Set(ref _aeroDesktopPeek, value); }
        public bool ShowAeroDesktopButton { get => _showAeroDesktopButton; set => Set(ref _showAeroDesktopButton, value); }

        public ClockClickOption AeroClockAction
        {
            get => _aeroClock;
            set => SetEnum(ref _aeroClock, value);
        }
    }
}
