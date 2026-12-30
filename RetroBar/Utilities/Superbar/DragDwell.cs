#nullable enable

namespace RetroBar.Utilities.Superbar
{
    /// <summary>DragOver is repeated by OLE. A new target restarts its dwell interval.</summary>
    internal sealed class DragDwell<T> where T : class
    {
        private T? _current;
        private long _due;

        internal bool Ready(T target, long now, long delay)
        {
            if (_current != target)
            {
                _current = target;
                _due = now + delay;
            }
            if (now < _due) return false;
            _due = now + delay + 10_000;
            return true;
        }

        internal void Reset() => _current = null;
    }
}
