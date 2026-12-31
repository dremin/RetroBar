#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace RetroBar.Utilities.Superbar
{
    internal sealed record WindowSnapshot(
        nint Handle, string Title, string? AppId, string? ExePath, bool IsActive, uint ProcessId = 0);

    internal sealed record PinnedApp(
        string Id, string DisplayName, string LaunchPath, string? AppId, string? ExePath);

    internal sealed record TaskGroup(
        string Key, PinnedApp? Pin, IReadOnlyList<WindowSnapshot> Windows)
    {
        // A shared executable can host several applications. Only an unambiguous
        // identity can select the app name, destinations and pin target.
        internal string? AppId
        {
            get
            {
                string? id = Pin?.AppId;
                foreach (var window in Windows)
                {
                    if (string.IsNullOrWhiteSpace(window.AppId)) continue;
                    if (string.IsNullOrWhiteSpace(id)) id = window.AppId;
                    else if (!string.Equals(id, window.AppId, StringComparison.OrdinalIgnoreCase)) return null;
                }
                return !string.IsNullOrWhiteSpace(id) && id.Length <= 128 && !id.Contains('\0') ? id : null;
            }
        }

        public bool IsActive => Windows.Any(window => window.IsActive);
    }
}
