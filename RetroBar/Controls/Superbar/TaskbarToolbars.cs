#nullable enable
using ManagedShell.Common.Helpers;
using ManagedShell.WindowsTasks;
using RetroBar.Utilities.Superbar;
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace RetroBar.Controls.Superbar
{
    // ManagedShell 0.0.382 owns the ITaskbarList receiver but acknowledges +76/+77
    // without keeping the buttons. Listen on that same local HWND, once per process.
    internal sealed class TaskbarToolbars : NativeWindow, IDisposable
    {
        private const int Add = 0x400 + 76, Update = 0x400 + 77;
        private const int RecordSize = 540;
        private readonly Dictionary<nint, (uint Pid, ThumbnailCommand[] Buttons)> _bars = new();
        private readonly DispatcherTimer _retry = new() { Interval = TimeSpan.FromSeconds(1) };
        private readonly ObservableCollection<ApplicationWindow> _windows;

        internal TaskbarToolbars(ObservableCollection<ApplicationWindow> windows)
        {
            _windows = windows;
            windows.CollectionChanged += Changed;
            _retry.Tick += Connect;
            Connect(null, EventArgs.Empty);
            _retry.Start();
        }

        private void Connect(object? sender, EventArgs e)
        {
            if (Handle != IntPtr.Zero) return;
            var tray = WindowHelper.FindWindowsTray(IntPtr.Zero);
            if (tray == IntPtr.Zero) return;
            var receiver = GetPropW(tray, "TaskbandHWND");
            if (receiver == 0 || GetWindowThreadProcessId(receiver, out var pid) != GetCurrentThreadId() ||
                pid != Environment.ProcessId) return;
            _bars.Clear();
            AssignHandle(receiver);
            // Some clients sent their initial toolbar before the view was connected.
            // Request state through the same notification used by TasksService.
            var created = RegisterWindowMessageW("TaskbarButtonCreated");
            if (created == 0 || EnvironmentHelper.IsServerCore) return;
            foreach (var window in _windows.ToArray())
                if (window.Handle != IntPtr.Zero && window.ShowInTaskbar && window.ProcId != Environment.ProcessId)
                    PostMessageW(window.Handle, created, 0, 0);
        }

        private void Changed(object? sender, NotifyCollectionChangedEventArgs e)
        {
            if (e.Action == NotifyCollectionChangedAction.Reset) _bars.Clear();
            else if (e.OldItems != null && e.Action != NotifyCollectionChangedAction.Move)
                foreach (ApplicationWindow window in e.OldItems) _bars.Remove(window.Handle);
        }

        internal IReadOnlyList<ThumbnailCommand> Get(WindowSnapshot window) =>
            _bars.TryGetValue(window.Handle, out var saved) && saved.Pid == window.ProcessId
                ? saved.Buttons : Array.Empty<ThumbnailCommand>();

        protected override void WndProc(ref Message m)
        {
            if (m.Msg is Add or Update && m.WParam != IntPtr.Zero && m.LParam != IntPtr.Zero)
                Receive(m.WParam, m.LParam, m.Msg == Add);
            base.WndProc(ref m);
        }

        private void Receive(nint hwnd, nint shared, bool add)
        {
            if (GetWindowThreadProcessId(hwnd, out var pid) == 0 || pid == Environment.ProcessId) return;
            var data = SHLockShared(shared, pid);
            if (data == 0) return;
            try
            {
                // Verified with a real ITaskbarList3 sender and a separate receiver on
                // Win11. Check the cross-process SHAllocShared envelope before copying.
                // No same-process pointers. The entire packet must fit in page one.
                if ((nuint)data % 4096 != 16 || (uint)Marshal.ReadInt32(data, -8) != pid ||
                    Marshal.ReadInt32(data, -4) != Environment.ProcessId) return;
                int bytes = Marshal.ReadInt32(data, -16);
                if (bytes < 4 + RecordSize || bytes > 4 + 7 * RecordSize) return;
                var packet = new byte[bytes];
                Marshal.Copy(data, packet, 0, bytes);
                var previous = !add && _bars.TryGetValue(hwnd, out var old) && old.Pid == pid ? old.Buttons : null;
                var buttons = Decode(packet, previous);
                if (buttons == null) return;
                if (!_bars.ContainsKey(hwnd) && _bars.Count >= 512) return;
                _bars[hwnd] = (pid, buttons);
            }
            finally { SHUnlockShared(data); }
        }

        internal static ThumbnailCommand[]? Decode(ReadOnlySpan<byte> data, ThumbnailCommand[]? previous)
        {
            if (data.Length < 4) return null;
            int count = BinaryPrimitives.ReadInt32LittleEndian(data);
            if (count is < 1 or > 7 || data.Length != 4 + count * RecordSize) return null;
            var result = previous?.ToList() ?? new List<ThumbnailCommand>(count);
            var ids = new HashSet<int>();
            for (int i = 0; i < count; i++)
            {
                // The wire form has a 32-bit icon handle even in x64 clients.
                var record = data.Slice(4 + i * RecordSize, RecordSize);
                int mask = BinaryPrimitives.ReadInt32LittleEndian(record);
                int id = BinaryPrimitives.ReadInt32LittleEndian(record[4..]);
                if ((mask & ~15) != 0 || id is < 0 or > ushort.MaxValue || !ids.Add(id)) return null;
                int index = result.FindIndex(b => b.Id == id);
                var old = index < 0 ? new ThumbnailCommand(id, null, "", 0) : result[index];
                int flags = (mask & 8) == 0 ? old.Flags : BinaryPrimitives.ReadInt32LittleEndian(record[536..]);
                var tip = old.Tip;
                if ((mask & 4) != 0)
                {
                    tip = Encoding.Unicode.GetString(record.Slice(16, 520));
                    int end = tip.IndexOf('\0');
                    if (end >= 0) tip = tip[..end];
                }
                var image = old.Icon;
                if ((mask & 2) != 0)
                    image = CopyIcon(BinaryPrimitives.ReadInt32LittleEndian(record[12..]));
                var button = new ThumbnailCommand(id, image, tip, flags);
                if (index < 0) result.Add(button);
                else result[index] = button;
            }
            return result.Count <= 7 ? result.ToArray() : null;
        }

        // The sender can destroy its HICON as soon as the message returns.
        private static ImageSource? CopyIcon(nint icon)
        {
            if (icon == 0) return null;
            try
            {
                var source = Imaging.CreateBitmapSourceFromHIcon(icon, System.Windows.Int32Rect.Empty,
                    BitmapSizeOptions.FromEmptyOptions());
                source.Freeze();
                return source;
            }
            catch (Exception e) when (e is ArgumentException or COMException or InvalidOperationException or
                System.ComponentModel.Win32Exception or NotSupportedException) { return null; }
        }

        public void Dispose()
        {
            _retry.Stop();
            _retry.Tick -= Connect;
            _windows.CollectionChanged -= Changed;
            if (Handle != IntPtr.Zero) ReleaseHandle();
            _bars.Clear();
        }

        [DllImport("kernel32")] private static extern uint GetCurrentThreadId();
        [DllImport("user32")] private static extern uint GetWindowThreadProcessId(nint hwnd, out uint pid);
        [DllImport("user32", CharSet = CharSet.Unicode)] private static extern nint GetPropW(nint hwnd, string name);
        [DllImport("user32", CharSet = CharSet.Unicode)] private static extern uint RegisterWindowMessageW(string name);
        [DllImport("user32")] private static extern bool PostMessageW(nint hwnd, uint msg, nint w, nint l);
        [DllImport("shlwapi")] private static extern nint SHLockShared(nint shared, uint pid);
        [DllImport("shlwapi")] private static extern bool SHUnlockShared(nint data);
    }
}
