#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace RetroBar.Utilities.Superbar
{
    /// <summary>Keep application groups intact for ordering and pinning while exposing individual windows.</summary>
    internal sealed record TaskSlot(TaskGroup Application, TaskGroup Button);

    internal sealed class TaskGroupLayout
    {
        private readonly record struct Member(string Key, nint Handle, uint ProcessId);
        private Dictionary<Member, long> _positions = [];
        private long _next;

        private static IEnumerable<TaskGroup> LargestFirst(IReadOnlyList<TaskGroup> groups) =>
            groups.Where(g => g.Windows.Count > 1).OrderByDescending(g => g.Windows.Count);

        // With labels, a combined group is narrower than even one document button.
        // Test the packed rows after each collapse, keeping the original member order.
        public IReadOnlyList<TaskSlot> ArrangeWhenFull(IReadOnlyList<TaskGroup> groups,
            Func<IReadOnlyList<TaskSlot>, bool> fits)
        {
            var slots = ArrangeCore(groups, int.MaxValue);
            if (fits(slots)) return slots;
            foreach (var group in LargestFirst(groups))
            {
                var index = slots.FindIndex(s => s.Application.Key == group.Key);
                slots[index] = new(group, group);
                slots.RemoveRange(index + 1, group.Windows.Count - 1);
                if (fits(slots)) break;
            }
            return slots;
        }

        // Capacity counts individual buttons, including idle pins. Collapse the largest
        // groups first, stopping as soon as the requested number of slots is reached.
        public IReadOnlyList<TaskSlot> Arrange(IReadOnlyList<TaskGroup> groups, int capacity) =>
            ArrangeCore(groups, capacity);

        private List<TaskSlot> ArrangeCore(IReadOnlyList<TaskGroup> groups, int capacity)
        {
            var excess = groups.Sum(g => Math.Max(1, g.Windows.Count)) - Math.Max(0, capacity);
            var combined = new HashSet<string>();
            if (excess > 0)
            {
                foreach (var group in LargestFirst(groups))
                {
                    combined.Add(group.Key);
                    excess -= group.Windows.Count - 1;
                    if (excess <= 0) break;
                }
            }

            var current = new Dictionary<Member, long>();
            var result = new List<TaskSlot>();
            foreach (var group in groups)
            {
                Member Id(WindowSnapshot window) => new(group.Key, window.Handle, window.ProcessId);
                foreach (var window in group.Windows)
                {
                    var id = Id(window);
                    current[id] = _positions.TryGetValue(id, out long position) ? position : _next++;
                }
                if (group.Windows.Count <= 1 || combined.Contains(group.Key))
                {
                    result.Add(new(group, group));
                    continue;
                }

                // The first button keeps the existing slot (including the pin). Further
                // windows are distinct but share the same application for drag and launch.
                bool first = true;
                foreach (var window in group.Windows.OrderBy(w => current[Id(w)]))
                {
                    var key = first ? group.Key : $"member:{window.Handle}:{window.ProcessId}:{group.Key}";
                    result.Add(new(group, new TaskGroup(key, first ? group.Pin : null, [window])));
                    first = false;
                }
            }
            _positions = current;
            return result;
        }
    }
}
