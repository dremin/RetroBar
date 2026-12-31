#nullable enable
using System.Collections.Generic;
using System.Linq;

namespace RetroBar.Utilities.Superbar
{
    /// <summary>MRU history is independent from the order shown on the taskbar.</summary>
    internal sealed class LastActiveCycle
    {
        private readonly record struct Id(nint Handle, uint Process);
        private readonly List<Id> _recent = [];
        private readonly Queue<Id> _cycle = new();
        private string? _groupKey;
        private Id? _requested;

        private static Id Identity(WindowSnapshot window) => new(window.Handle, window.ProcessId);

        public void Observe(IReadOnlyList<WindowSnapshot> windows)
        {
            var present = windows.Select(Identity).ToHashSet();
            _recent.RemoveAll(id => !present.Contains(id));
            foreach (var w in windows)
            {
                var id = Identity(w);
                if (w.IsActive)
                {
                    if (_requested.HasValue && _requested != id && _recent.FirstOrDefault() != id) Reset();
                    _recent.Remove(id);
                    _recent.Insert(0, id);
                }
                else if (!_recent.Contains(id)) _recent.Add(id);
            }
        }

        public void Reset()
        {
            _cycle.Clear();
            _groupKey = null;
            _requested = null;
        }

        public WindowSnapshot? Next(TaskGroup group)
        {
            var members = group.Windows.ToDictionary(Identity);
            if (group.Key != _groupKey || _cycle.Count != members.Count || _cycle.Any(id => !members.ContainsKey(id)))
            {
                Reset();
                _groupKey = group.Key;
                var ordered = _recent.Where(members.ContainsKey).Union(members.Keys);
                foreach (var id in ordered.OrderBy(id => members[id].IsActive)) _cycle.Enqueue(id);
            }
            if (!_cycle.TryDequeue(out var target)) return null;
            _cycle.Enqueue(target);
            _requested = target;
            return members[target];
        }
    }
}
