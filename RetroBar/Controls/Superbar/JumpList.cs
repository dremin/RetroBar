#nullable enable
using RetroBar.Utilities;
using RetroBar.Utilities.Superbar;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace RetroBar.Controls.Superbar
{
    internal static partial class JumpList
    {
        private const uint Limit = 10;

        internal sealed record Destination(string Path, string Arguments = "", string Folder = "", string? Title = null)
        {
            internal ImageSource? Icon { get; init; }

            // Keep the executable and its original argument string separate. A pinned
            // .lnk is opened directly, so the shell applies the shortcut's settings.
            internal ProcessStartInfo StartInfo() => new(Path)
            {
                UseShellExecute = true,
                Arguments = Arguments,
                WorkingDirectory = System.IO.Path.IsPathFullyQualified(Folder) ? Folder : ""
            };
        }

        internal static bool IsExplorer(TaskGroup group) =>
            string.Equals(group.AppId, GroupIconRequest.ExplorerId, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(group.Pin?.ExePath ?? group.Windows.FirstOrDefault()?.ExePath,
                GroupIconRequest.Explorer, StringComparison.OrdinalIgnoreCase);

        internal static void Populate(ContextMenu menu, TaskGroup group)
        {
            bool explorer = IsExplorer(group);
            var id = explorer ? GroupIconRequest.ExplorerId : group.AppId;
            if (id == null) return;
            if (menu.IsOpen) Start();
            else menu.Opened += OnOpened;

            void OnOpened(object sender, RoutedEventArgs args)
            {
                menu.Opened -= OnOpened;
                Start();
            }

            void Start()
            {
                // All shell objects stay on the worker STA. A closed menu is never repopulated.
                var thread = new Thread(() =>
                {
                    var (recent, frequent) = ReadLists(id);
                    if (explorer)
                    {
                        // Explorer exposes a single Frequent section. On a fresh profile
                        // use the user's actual known folders, including redirected ones.
                        recent.Clear();
                        if (frequent.Count == 0)
                        {
                            foreach (var folder in new[] { Environment.SpecialFolder.MyDocuments,
                                Environment.SpecialFolder.MyPictures, Environment.SpecialFolder.MyMusic,
                                Environment.SpecialFolder.MyVideos })
                            {
                                var path = Environment.GetFolderPath(folder);
                                if (path.Length > 0) frequent.Add(new(path));
                            }
                        }
                    }
                    if (recent.Count == 0 && frequent.Count == 0) return;
                    var latest = recent.Select(WithIcon).ToArray();
                    var often = frequent.Select(WithIcon).ToArray();
                    menu.Dispatcher.InvokeAsync(() =>
                    {
                        if (menu.IsOpen) InsertDestinations(menu, latest, often, Open);
                    });
                }) { IsBackground = true, Name = "RetroBar destination lists" };
                thread.SetApartmentState(ApartmentState.STA);
                thread.Start();
            }
        }

        private static Destination WithIcon(Destination item)
        {
            var icon = TaskIcon.Read(item.Path, true, out var name);
            return item with { Icon = icon, Title = string.IsNullOrWhiteSpace(item.Title) ? name : item.Title };
        }

        internal static void InsertDestinations(ContextMenu menu, IEnumerable<Destination> recent,
            IEnumerable<Destination> frequent, Action<Destination> open)
        {
            // Preserve Shell ordering and keep different arguments for the same executable.
            var seen = new HashSet<(string Path, string Arguments, string Folder)>();
            bool Include(Destination item) => Path.IsPathFullyQualified(item.Path) && !item.Path.Contains('\0') &&
                seen.Add((item.Path.ToUpperInvariant(), item.Arguments, item.Folder.ToUpperInvariant()));
            var latest = recent.Take((int)Limit).Where(Include).ToArray();
            var often = frequent.Take((int)Limit).Where(Include).ToArray();
            int recentCount = Math.Min(latest.Length, (int)Limit - Math.Min(4, often.Length));
            int index = 0;
            Section(LocalizedText.Get("superbar_recent"), latest.Take(recentCount));
            Section(LocalizedText.Get("superbar_frequent"), often.Take((int)Limit - recentCount));
            if (index > 0)
            {
                menu.Tag = "Destinations";
                if (index < menu.Items.Count) menu.Items.Insert(index, new Separator());
            }

            void Section(string name, IEnumerable<Destination> destinations)
            {
                bool first = true;
                foreach (var destination in destinations)
                {
                    if (first)
                    {
                        menu.Items.Insert(index++, new MenuItem { Header = name, Tag = "Section", IsEnabled = false });
                        first = false;
                    }
                    var title = destination.Title;
                    if (string.IsNullOrWhiteSpace(title)) title = Path.GetFileName(Path.TrimEndingDirectorySeparator(destination.Path));
                    if (string.IsNullOrWhiteSpace(title)) title = destination.Path;
                    var item = new MenuItem
                    {
                        Header = title.Replace("_", "__"),
                        ToolTip = destination.Path,
                        Icon = destination.Icon ?? menu.TryFindResource("JumpDocument")
                    };
                    item.Click += (_, _) => open(destination);
                    menu.Items.Insert(index++, item);
                }
            }
        }

        private static void Open(Destination destination)
        {
            try { Process.Start(destination.StartInfo())?.Dispose(); }
            catch (Exception ex) when (ex is Win32Exception or IOException or UnauthorizedAccessException or InvalidOperationException) { }
        }

        internal static string? PackagedId(TaskGroup group)
        {
            if (group.Pin != null || group.AppId is not { } id || id.IndexOf('!') <= 0 || id.EndsWith('!')) return null;
            return id;
        }

        internal static void ActivatePackage(string appId)
        {
            var activation = (IApplicationActivationManager)new ApplicationActivationManager();
            try { activation.ActivateApplication(appId, null, 0, out _); }
            finally { Marshal.ReleaseComObject(activation); }
        }

        [ComImport, Guid("45BA127D-10A8-46EA-8AB7-56EA9078943C")]
        private class ApplicationActivationManager { }

        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("2E941141-7F97-4756-BA1D-9DECDE894A3D")]
        private interface IApplicationActivationManager
        {
            void ActivateApplication([MarshalAs(UnmanagedType.LPWStr)] string appId,
                [MarshalAs(UnmanagedType.LPWStr)] string? arguments, uint options, out uint pid);
        }
    }
}
