#nullable enable
using System;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Windows.Media;

namespace RetroBar.Controls.Aero
{
    /// <summary>Windows 7 DWM glass colorization, in normalized display RGB.</summary>
    internal static class AeroColor
    {
        internal const float ReflectionOpacity = .50f;

        // ThemeUI!SetDwmColorizationColor (Win7 SP1, RVA 470ec). Clamp out-of-range
        // custom theme values so that no contribution becomes negative.
        internal static (int Tint, int Afterglow, int Blur) Balances(byte alpha, bool transparent = true)
        {
            int strength = Math.Clamp((int)((alpha / 255d - .1) / .75 * 100 + 10), 10, transparent ? 125 : 100);
            if (!transparent) return (strength - 10, 10, 100 - strength);
            if (strength < 50) return (5, strength - 5, 100 - strength);
            if (strength >= 95) return (strength - 25, 0, 125 - strength);
            int blur = 50 - ((strength - 50) >> 1);
            return (strength + 5 - blur, 95 - strength, blur);
        }

        // When the user turns off transparency, DWMWindow mixes the chosen
        // color with property 2431 inherited from the NORMAL variant (#ffdfdfdf).
        internal static Color Opaque(AeroPalette palette)
        {
            uint color = palette.ColorizationColor;
            int tint = Balances((byte)(color >> 24), false).Tint;
            byte Channel(int shift) => (byte)Math.Round((((color >> shift) & 255) * tint + 0xdf * (100 - tint)) / 100d);
            return Color.FromRgb(Channel(16), Channel(8), Channel(0));
        }

        // D2D1_MATRIX_5X4_F uses row vectors (R, G, B, A, 1). Each row contributes RGBA.
        [StructLayout(LayoutKind.Sequential)]
        internal readonly record struct ColorMatrix(Vector4 Red, Vector4 Green, Vector4 Blue, Vector4 Alpha, Vector4 Offset);

        internal static ColorMatrix Matrix(AeroPalette palette, float opacity = 1)
        {
            uint color = palette.ColorizationColor;
            var (tint, glow, blur) = Balances((byte)(color >> 24));
            var rgb = new Vector3((byte)(color >> 16), (byte)(color >> 8), (byte)color) / 255f;
            // DWM adds a tint weighted by the luminance of the blurred input.
            var afterglow = rgb * glow / 100f;
            float weight = blur / 100f;
            return new ColorMatrix(
                new Vector4(afterglow * .2126f + Vector3.UnitX * weight, 0),
                new Vector4(afterglow * .7152f + Vector3.UnitY * weight, 0),
                new Vector4(afterglow * .0722f + Vector3.UnitZ * weight, 0),
                new Vector4(0, 0, 0, opacity),
                new Vector4(rgb * tint / 100f, 0));
        }
    }
}
