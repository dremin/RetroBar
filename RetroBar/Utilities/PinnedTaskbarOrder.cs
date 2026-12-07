using ManagedShell.ShellFolders;
using ManagedShell.ShellFolders.Interfaces;
using ManagedShell.WindowsTasks;
using Microsoft.Win32;
using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Threading;

namespace RetroBar.Utilities
{
    /// <summary>
    /// A single pinned taskbar shortcut together with the data needed to match it
    /// against a running window.
    /// </summary>
    internal sealed class PinnedTaskbarItem
    {
        public string LinkPath { get; init; }
        public string TargetPath { get; init; }
        public string AppUserModelId { get; init; }
    }

    /// <summary>
    /// Reads the user's pinned taskbar items in their real (native) order.
    ///
    /// Windows keeps the shortcuts in
    /// %AppData%\Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar and the
    /// authoritative order in the binary values "FavoritesResolve" / "Favorites" of
    /// HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Taskband. Those values
    /// are serialized shell item lists, so the pinned shortcut paths can be read back
    /// in the exact order Explorer stores them in. (The undocumented IPinnedList3 COM
    /// interface exposes the same list, but its vtable is not stable across builds -
    /// reading it from a third party process risks crashing Explorer, so we use the
    /// registry representation instead. The resulting order is identical.)
    /// </summary>
    internal static class PinnedTaskbarOrder
    {
        private const string TaskbandKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Taskband";
        private const string FavoritesResolveValue = "FavoritesResolve";
        private const string FavoritesValue = "Favorites";

        private static readonly TimeSpan RefreshInterval = TimeSpan.FromSeconds(10);

        private static readonly Regex LinkPathPattern = new Regex(
            @"[A-Za-z]:\\[^\x00-\x1F""<>|*?]*?\.lnk",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex AppUserModelIdPattern = new Regex(
            @"[A-Za-z0-9._\-]+![A-Za-z0-9._\-]+",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly object SyncRoot = new object();
        private static readonly Dictionary<string, ResolvedShortcut> ResolvedLinks = new Dictionary<string, ResolvedShortcut>(StringComparer.OrdinalIgnoreCase);

        private static List<PinnedTaskbarItem> _items = new List<PinnedTaskbarItem>();
        private static Dictionary<string, int> _keys = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        private static string _signature = string.Empty;
        private static DateTime _lastRefresh = DateTime.MinValue;
        private static FileSystemWatcher _watcher;
        private static DispatcherTimer _timer;
        private static bool _initialized;

        /// <summary>
        /// Raised (on the UI thread) when the pinned items or their order changed.
        /// </summary>
        public static event EventHandler OrderChanged;

        public static string PinnedFolder =>
            Environment.ExpandEnvironmentVariables(@"%AppData%\Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar");

        /// <summary>
        /// Starts watching for pin/unpin/reorder events. Called when the feature is enabled.
        /// </summary>
        public static void EnsureWatcher()
        {
            lock (SyncRoot)
            {
                if (_initialized)
                {
                    return;
                }

                _initialized = true;

                try
                {
                    string folder = PinnedFolder;

                    if (Directory.Exists(folder))
                    {
                        _watcher = new FileSystemWatcher(folder, "*.lnk")
                        {
                            NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite
                        };
                        _watcher.Created += OnPinnedFolderChanged;
                        _watcher.Deleted += OnPinnedFolderChanged;
                        _watcher.Changed += OnPinnedFolderChanged;
                        _watcher.Renamed += OnPinnedFolderChanged;
                        _watcher.EnableRaisingEvents = true;
                    }
                }
                catch (Exception)
                {
                    // Watching is an optimization only; polling below still works.
                }

                // Explorer rewrites the Taskband values when pins are reordered, which
                // does not necessarily touch the shortcut files. Poll at a low rate so
                // reordering in Windows is picked up without restarting RetroBar.
                _timer = new DispatcherTimer(DispatcherPriority.Background)
                {
                    Interval = RefreshInterval
                };
                _timer.Tick += (sender, args) => Refresh(false);
                _timer.Start();
            }
        }

        private static void OnPinnedFolderChanged(object sender, FileSystemEventArgs e)
        {
            Invalidate();
            Refresh(false);
        }

        /// <summary>
        /// Drops the cached pin data so the next query re-reads the registry.
        /// </summary>
        public static void Invalidate()
        {
            lock (SyncRoot)
            {
                _lastRefresh = DateTime.MinValue;
                ResolvedLinks.Clear();
            }
        }

        /// <summary>
        /// Returns the position of the window's app in the Windows pin order, or
        /// int.MaxValue when the app is not pinned.
        /// </summary>
        public static int GetPinnedOrderIndex(ApplicationWindow window)
        {
            if (window == null)
            {
                return int.MaxValue;
            }

            Refresh(false);

            lock (SyncRoot)
            {
                if (_keys.Count == 0)
                {
                    return int.MaxValue;
                }

                string winFileName = window.WinFileName;

                if (!string.IsNullOrEmpty(winFileName))
                {
                    if (_keys.TryGetValue(winFileName, out int index))
                    {
                        return index;
                    }

                    string fileName = Path.GetFileName(winFileName);

                    if (!string.IsNullOrEmpty(fileName) && _keys.TryGetValue(fileName, out index))
                    {
                        return index;
                    }
                }

                // Pinned UWP shortcuts point at explorer.exe with a shell:AppsFolder
                // argument, so match those by AppUserModelID instead.
                if (window.IsUWP)
                {
                    string appUserModelId = window.AppUserModelID;

                    if (!string.IsNullOrEmpty(appUserModelId) && _keys.TryGetValue(appUserModelId, out int index))
                    {
                        return index;
                    }
                }
            }

            return int.MaxValue;
        }

        private static void Refresh(bool force)
        {
            lock (SyncRoot)
            {
                if (!force && _lastRefresh != DateTime.MinValue && DateTime.UtcNow - _lastRefresh < RefreshInterval)
                {
                    return;
                }

                _lastRefresh = DateTime.UtcNow;

                List<PinnedTaskbarItem> items = new List<PinnedTaskbarItem>();

                foreach (string linkPath in ReadPinnedLinkPaths())
                {
                    ResolvedShortcut resolved = ResolveShortcut(linkPath);

                    items.Add(new PinnedTaskbarItem
                    {
                        LinkPath = linkPath,
                        TargetPath = resolved.TargetPath,
                        AppUserModelId = resolved.AppUserModelId
                    });
                }

                Dictionary<string, int> keys = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

                for (int i = 0; i < items.Count; i++)
                {
                    foreach (string key in GetMatchKeys(items[i]))
                    {
                        keys.TryAdd(key, i);
                    }
                }

                string signature = string.Join("|", items.Select(item => item.LinkPath));

                _items = items;
                _keys = keys;

                if (!string.Equals(signature, _signature, StringComparison.OrdinalIgnoreCase))
                {
                    _signature = signature;
                    RaiseOrderChanged();
                }
            }
        }

        private static void RaiseOrderChanged()
        {
            EventHandler handler = OrderChanged;

            if (handler == null)
            {
                return;
            }

            Dispatcher dispatcher = Application.Current?.Dispatcher;

            if (dispatcher == null)
            {
                return;
            }

            dispatcher.BeginInvoke(new Action(() => handler(null, EventArgs.Empty)), DispatcherPriority.Background);
        }

        private static IEnumerable<string> GetMatchKeys(PinnedTaskbarItem item)
        {
            // Packaged (UWP) pins are explorer.exe shortcuts with a shell:AppsFolder
            // argument. Matching those by explorer.exe would make every File Explorer
            // window look pinned, so only the AppUserModelID is used for them.
            if (!string.IsNullOrEmpty(item.AppUserModelId))
            {
                yield return item.AppUserModelId;
                yield break;
            }

            if (string.IsNullOrEmpty(item.TargetPath))
            {
                yield break;
            }

            yield return item.TargetPath;

            string fileName = Path.GetFileName(item.TargetPath);

            if (!string.IsNullOrEmpty(fileName))
            {
                yield return fileName;
            }
        }

        private static List<string> ReadPinnedLinkPaths()
        {
            List<string> paths = new List<string>();

            try
            {
                using RegistryKey key = Registry.CurrentUser.OpenSubKey(TaskbandKeyPath, false);

                if (key != null)
                {
                    foreach (string valueName in new[] { FavoritesResolveValue, FavoritesValue })
                    {
                        if (key.GetValue(valueName) is byte[] data && data.Length > 0)
                        {
                            AddPaths(paths, ExtractLinkPaths(data));
                        }
                    }
                }
            }
            catch (Exception)
            {
                // Fall back to the folder contents below.
            }

            if (paths.Count == 0)
            {
                try
                {
                    string folder = PinnedFolder;

                    if (Directory.Exists(folder))
                    {
                        AddPaths(paths, Directory.GetFiles(folder, "*.lnk").OrderBy(path => path, StringComparer.OrdinalIgnoreCase));
                    }
                }
                catch (Exception)
                {
                    // Nothing we can do; the task list will simply keep its default order.
                }
            }

            return paths;
        }

        private static void AddPaths(List<string> paths, IEnumerable<string> candidates)
        {
            foreach (string candidate in candidates)
            {
                if (!paths.Contains(candidate, StringComparer.OrdinalIgnoreCase))
                {
                    paths.Add(candidate);
                }
            }
        }

        /// <summary>
        /// The Taskband values are binary shell item lists that contain the pinned
        /// shortcut paths as UTF-16 strings. Decoding from both byte offsets makes the
        /// extraction robust against odd alignment.
        /// </summary>
        private static List<string> ExtractLinkPaths(byte[] data)
        {
            List<string> paths = new List<string>();

            foreach (int offset in new[] { 0, 1 })
            {
                if (data.Length - offset <= 0)
                {
                    continue;
                }

                string decoded;

                try
                {
                    decoded = Encoding.Unicode.GetString(data, offset, data.Length - offset);
                }
                catch (ArgumentException)
                {
                    continue;
                }

                foreach (Match match in LinkPathPattern.Matches(decoded))
                {
                    AddPaths(paths, new[] { match.Value });
                }
            }

            return paths;
        }

        private static ResolvedShortcut ResolveShortcut(string linkPath)
        {
            if (ResolvedLinks.TryGetValue(linkPath, out ResolvedShortcut cached))
            {
                return cached;
            }

            ResolvedShortcut resolved = new ResolvedShortcut();

            try
            {
                resolved.TargetPath = ShellLinkHelper.GetLinkTarget(IntPtr.Zero, linkPath) ?? string.Empty;
            }
            catch (Exception)
            {
                resolved.TargetPath = string.Empty;
            }

            try
            {
                IShellLink link = ShellLinkHelper.Load(IntPtr.Zero, linkPath);

                if (link != null)
                {
                    StringBuilder arguments = new StringBuilder(1024);
                    link.GetArguments(arguments, arguments.Capacity);

                    resolved.AppUserModelId = ExtractAppUserModelId(arguments.ToString());

                    Marshal.FinalReleaseComObject(link);
                }
            }
            catch (Exception)
            {
                resolved.AppUserModelId = string.Empty;
            }

            ResolvedLinks[linkPath] = resolved;

            return resolved;
        }

        private static string ExtractAppUserModelId(string arguments)
        {
            if (string.IsNullOrEmpty(arguments))
            {
                return string.Empty;
            }

            Match match = AppUserModelIdPattern.Match(arguments);

            return match.Success ? match.Value : string.Empty;
        }

        private sealed class ResolvedShortcut
        {
            public string TargetPath = string.Empty;
            public string AppUserModelId = string.Empty;
        }
    }

    /// <summary>
    /// Orders taskbar buttons so pinned apps come first, in the same order as the
    /// Windows taskbar, followed by everything else in its normal order.
    /// </summary>
    internal sealed class TaskOrderComparer : IComparer
    {
        private readonly Tasks _tasks;
        private Dictionary<IntPtr, int> _sourceIndexes = new Dictionary<IntPtr, int>();

        public TaskOrderComparer(Tasks tasks)
        {
            _tasks = tasks;
        }

        /// <summary>
        /// Snapshots the task collection order so windows that are not pinned keep a
        /// stable position among themselves (ListCollectionView sorting is not stable).
        /// </summary>
        public void RebuildSourceIndexes()
        {
            Dictionary<IntPtr, int> indexes = new Dictionary<IntPtr, int>();
            ICollectionView view = _tasks?.GroupedWindows;

            if (view?.SourceCollection is IEnumerable source)
            {
                int index = 0;

                foreach (object item in source)
                {
                    if (item is ApplicationWindow window)
                    {
                        indexes[window.Handle] = index;
                    }

                    index++;
                }
            }

            _sourceIndexes = indexes;
        }

        public int Compare(object x, object y)
        {
            if (x is not ApplicationWindow first || y is not ApplicationWindow second)
            {
                return 0;
            }

            int firstPinned = PinnedTaskbarOrder.GetPinnedOrderIndex(first);
            int secondPinned = PinnedTaskbarOrder.GetPinnedOrderIndex(second);

            if (firstPinned != secondPinned)
            {
                return firstPinned.CompareTo(secondPinned);
            }

            return GetSourceIndex(first).CompareTo(GetSourceIndex(second));
        }

        private int GetSourceIndex(ApplicationWindow window)
        {
            return _sourceIndexes.TryGetValue(window.Handle, out int index) ? index : int.MaxValue;
        }
    }
}
