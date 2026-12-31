#nullable enable
using ManagedShell.ShellFolders;
using ManagedShell.ShellFolders.Interfaces;
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Text.Json;

namespace RetroBar.Utilities.Superbar
{
    internal sealed class PinStore(string folder, string? legacyFile = null)
    {
        private readonly string _config = Path.Combine(folder, "pins.json");

        internal IReadOnlyList<PinnedApp> Load()
        {
            try
            {
                // Import a previous build's pins without modifying its file. Once
                // saved, even an empty Superbar list takes precedence.
                var json = File.ReadAllText(legacyFile != null && !File.Exists(_config) ? legacyFile : _config);
                if (string.IsNullOrWhiteSpace(json))
                    return [];
                var pins = JsonSerializer.Deserialize<PinnedApp[]>(json)
                    ?? throw new InvalidDataException(LocalizedText.Get("superbar_pins_invalid"));
                Validate(pins);
                return pins;
            }
            catch (FileNotFoundException) { return []; }
            catch (DirectoryNotFoundException) { return []; }
            catch (JsonException ex) { throw new InvalidDataException(LocalizedText.Get("superbar_pins_invalid"), ex); }
        }

        internal void Save(IReadOnlyList<PinnedApp> pins)
        {
            Validate(pins);
            Directory.CreateDirectory(folder);
            var temp = Path.Combine(folder, Path.GetRandomFileName());
            try
            {
                using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    JsonSerializer.Serialize(stream, pins);
                    stream.Flush(flushToDisk: true);
                }
                File.Move(temp, _config, overwrite: true);
            }
            finally
            {
                File.Delete(temp);
            }
        }

        internal static PinnedApp FromFile(string path)
        {
            path = Path.GetFullPath(path);
            if (!IsLaunchPath(path))
                throw new InvalidDataException(LocalizedText.Get("superbar_pin_file_type"));
            if (!File.Exists(path))
                throw new FileNotFoundException(LocalizedText.Get("superbar_pin_missing"), path);

            // Match against the target but launch the original shortcut to keep its arguments.
            string? target = path, id = null;
            if (path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
            {
                var link = new ShellLink();
                try
                {
                    ((IPersistFile)link).Load(path, 0);
                    id = DesktopWindows.ReadString(link, DesktopWindows.AppIdKey);
                    if (string.IsNullOrWhiteSpace(id)) id = null;
                    var buffer = new StringBuilder(32768);
                    ((IShellLink)link).GetPath(buffer, buffer.Capacity, out _, 0);
                    target = buffer.ToString();
                    if (!Path.IsPathFullyQualified(target)) target = null;
                }
                finally { Marshal.ReleaseComObject(link); }
            }
            return new PinnedApp(Guid.NewGuid().ToString("N"), Path.GetFileNameWithoutExtension(path),
                path, id, target);
        }

        private static bool IsLaunchPath(string path) =>
            !string.IsNullOrWhiteSpace(path) && Path.IsPathFullyQualified(path) && !path.Contains('\0') &&
            (path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
             path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase));

        private static void Validate(IReadOnlyList<PinnedApp> pins)
        {
            var ids = new HashSet<string>();
            foreach (var pin in pins)
            {
                if (pin is null || string.IsNullOrWhiteSpace(pin.Id) || !ids.Add(pin.Id) ||
                    string.IsNullOrWhiteSpace(pin.DisplayName) || !IsLaunchPath(pin.LaunchPath) ||
                    pin.ExePath is { } exe && (!Path.IsPathFullyQualified(exe) || exe.Contains('\0')))
                    throw new InvalidDataException(LocalizedText.Get("superbar_pins_invalid"));
            }
        }
    }
}
