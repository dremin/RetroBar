#nullable enable
using RetroBar.Utilities;

namespace RetroBar.Controls.Aero
{
    /// <summary>Process-local Aero theme. The high byte is Win7's color intensity, not brush opacity.</summary>
    internal sealed record AeroPalette(uint ColorizationColor = 0x6B74B8FC, bool Transparent = true)
    {
        public static AeroPalette Current => new(Settings.Instance.AeroColorizationColor, Settings.Instance.AeroTransparent);

        // Keep the user's choice intact while Windows temporarily disables transparency.
        public bool UseTransparency => Transparent && AeroGlass.TransparencyAllowed();
    }
}
