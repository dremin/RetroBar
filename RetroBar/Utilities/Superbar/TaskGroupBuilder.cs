#nullable enable
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace RetroBar.Utilities.Superbar
{
    /// <summary>Keep one builder per task list so foreground changes do not reorder its buttons.</summary>
    internal sealed class TaskGroupBuilder
    {
        private string[] _runningOrder = [];

        public IReadOnlyList<TaskGroup> Build(
            IReadOnlyList<PinnedApp> pins, IReadOnlyList<WindowSnapshot> windows)
        {
            var pinned = pins.DistinctBy(pin => pin.Id).ToArray();
            var live = windows.Where(w => w.Handle != 0).DistinctBy(w => w.Handle).ToArray();

            // Collect every explicit identity before resolving windows that have only a path.
            // Two different apps can share a host executable (e.g. browser profiles).
            var idsByPath = new Dictionary<string, string?>();
            foreach (var (id, path) in pinned.Select(p => (p.AppId, p.ExePath))
                         .Concat(live.Select(w => (w.AppId, w.ExePath))))
            {
                if (string.IsNullOrWhiteSpace(id) || PathKey(path) is not { } key)
                    continue;

                var normalized = id.ToUpperInvariant();
                if (idsByPath.TryGetValue(key, out var known) && known != normalized)
                    idsByPath[key] = null; // ambiguous for the rest of this snapshot
                else
                    idsByPath[key] = normalized;
            }

            string? Identity(string? id, string? path)
            {
                // Windows 7 CTaskGroup::DoesWindowMatch compares its string identity ignoring case.
                if (!string.IsNullOrWhiteSpace(id))
                    return "app:" + id.ToUpperInvariant();
                if (PathKey(path) is not { } key)
                    return null;
                if (!idsByPath.TryGetValue(key, out var inferred))
                    return "exe:" + key;
                return inferred is null ? null : "app:" + inferred;
            }

            var pinMatches = new Dictionary<string, (PinnedApp? Pin, bool Multiple)>();
            foreach (var candidates in pinned.GroupBy(p => Identity(p.AppId, p.ExePath)))
            {
                if (candidates.Key is null)
                    continue;

                // An explicit AppID can disambiguate multiple pins, but a path alone cannot.
                var multiple = candidates.Count() > 1;
                var choices = multiple
                    ? candidates.Where(p => !string.IsNullOrWhiteSpace(p.AppId)).ToArray()
                    : candidates.ToArray();
                pinMatches[candidates.Key] = (choices.Length == 1 ? choices[0] : null, multiple);
            }

            var members = new Dictionary<string, List<WindowSnapshot>>();
            foreach (var window in live)
            {
                var key = Identity(window.AppId, window.ExePath);
                if (key is not null && pinMatches.TryGetValue(key, out var match))
                {
                    if (match.Multiple && string.IsNullOrWhiteSpace(window.AppId))
                        key = null;
                    else if (match.Pin is not null)
                        key = "pin:" + match.Pin.Id;
                }

                key ??= "hwnd:" + window.Handle;
                if (!members.TryGetValue(key, out var group))
                    members.Add(key, group = []);
                group.Add(window);
            }

            var result = new List<TaskGroup>();
            foreach (var pin in pinned)
            {
                var key = "pin:" + pin.Id;
                members.Remove(key, out var group);
                result.Add(new TaskGroup(key, pin, group ?? []));
            }

            // EnumWindows can return the same set in a different order after activation.
            _runningOrder = _runningOrder.Where(members.ContainsKey).Union(members.Keys).ToArray();
            foreach (var key in _runningOrder)
                result.Add(new TaskGroup(key, null, members[key]));
            return result;
        }

        private static string? PathKey(string? path) =>
            !string.IsNullOrWhiteSpace(path) && Path.IsPathFullyQualified(path)
                ? path.Replace('/', '\\').ToUpperInvariant()
                : null;
    }
}
