#nullable enable
using RetroBar.Utilities;
using RetroBar.Utilities.Superbar;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace RetroBar.Controls.Superbar
{
    internal partial class SuperbarTaskStrip
    {
        private static readonly PinStore Store = new("Superbar".InLocalAppData(), "Aero".InLocalAppData("pins.json"));

        public static IReadOnlyList<PinnedApp> ReadPins() => Store.Load();
        public static PinnedApp PinFromFile(string path) => PinStore.FromFile(path);

        public static void ApplyPins(IReadOnlyList<PinnedApp> original, IReadOnlyList<PinnedApp> ordered)
        {
            if (original.SequenceEqual(ordered)) return;
            if (!original.SequenceEqual(Store.Load()))
                throw new IOException(LocalizedText.Get("superbar_pins_changed"));
            Store.Save(ordered);
            PinsChanged?.Invoke(ordered);
        }
    }
}
