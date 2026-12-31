#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Threading;
using static ManagedShell.Interop.NativeMethods;

namespace RetroBar.Utilities.Superbar
{
    internal static class ApplicationName
    {
        internal static async Task UpdateAsync(Dispatcher dispatcher, Action<string> update,
            PinnedApp? pin, string? appId = null, WindowSnapshot? window = null)
        {
            var name = await ResolveAsync(pin, appId, window).ConfigureAwait(false);
            if (name != null && !dispatcher.HasShutdownStarted) _ = dispatcher.InvokeAsync(() => update(name));
        }

        internal static Task<string?> ResolveAsync(PinnedApp? pin, string? appId = null, WindowSnapshot? window = null) =>
            ShellWorker.InvokeAsync(() => Resolve(pin, appId ?? (window == null ? pin?.AppId : null), window), DispatcherPriority.Background);

        private static string? Resolve(PinnedApp? pin, string? id, WindowSnapshot? window)
        {
            try
            {
                // Keep an explicit pin label and the identity of a shortcut, including
                // shortcuts to different profiles of the same executable.
                if (pin != null)
                {
                    if (pin.DisplayName != Path.GetFileNameWithoutExtension(pin.LaunchPath)) return pin.DisplayName;
                    if (pin.LaunchPath.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
                    {
                        SHFILEINFO info = new();
                        if (ShellWorker.Local(pin.LaunchPath) && SHGetFileInfo(pin.LaunchPath, 0, ref info,
                            (uint)Marshal.SizeOf<SHFILEINFO>(), (uint)SHGFI.DisplayName) != IntPtr.Zero &&
                            !string.IsNullOrWhiteSpace(info.szDisplayName)) return info.szDisplayName;
                        return pin.DisplayName;
                    }
                }

                if (window != null && DesktopWindows.ReadRelaunchName(window) is { } spec &&
                    ResourceName(spec) is { } relaunch) return relaunch;

                var path = pin?.LaunchPath ?? window?.ExePath;
                if (string.Equals(path, GroupIconRequest.Explorer, StringComparison.OrdinalIgnoreCase))
                    id ??= GroupIconRequest.ExplorerId;

                if (Environment.TickCount64 >= _refreshAt) ReadApplications();
                if (id != null && ById.TryGetValue(id, out var name)) return name;
                if (path == null || !ShellWorker.Local(path) ||
                    string.Equals(Path.GetFileName(path), "ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase))
                    return null;
                if (ByPath.TryGetValue(path, out name) && name != null) return name;

                var version = FileVersionInfo.GetVersionInfo(path);
                if (!string.IsNullOrWhiteSpace(version.FileDescription)) return version.FileDescription.Trim();
                if (!string.IsNullOrWhiteSpace(version.ProductName)) return version.ProductName.Trim();
            }
            catch (Exception e) when (e is COMException or InvalidCastException or IOException or UnauthorizedAccessException or
                ArgumentException or NotSupportedException or System.Security.SecurityException or System.ComponentModel.Win32Exception) { }
            return null;
        }

        private static string? ResourceName(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            if (!value.StartsWith('@')) return value;
            var comma = value.LastIndexOf(',');
            if (comma <= 1) return null;
            var path = Environment.ExpandEnvironmentVariables(value[1..comma].Trim().Trim('"'));
            if (Path.GetFileName(path) == path) path = Path.Combine(Environment.SystemDirectory, path);
            if (!ShellWorker.Local(path)) return null;
            var text = new StringBuilder(1024);
            return SHLoadIndirectString("@" + path + value[comma..], text, text.Capacity, IntPtr.Zero) == 0 && text.Length > 0
                ? text.ToString() : null;
        }

        // Accessed only on the shell STA. Some desktop IDs contain backslashes,
        // so compare the IDs as data instead of building shell parsing paths.
        private static readonly Dictionary<string, string> ById = new(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, string?> ByPath = new(StringComparer.OrdinalIgnoreCase);
        private static long _refreshAt;
        private static readonly Guid AppsFolder = new("1E87508D-89C2-42F0-8A7E-645A0F50CA58");
        private static readonly Guid EnumItems = new("94F60519-2850-4924-AA5A-D15E84868039");
        private static readonly Guid PropertyStore = new("0384E1A4-1523-439C-A4C8-AB911052F586");
        private static readonly PROPERTYKEY LinkTarget = new() { fmtid = new("B9B4B3FC-2B51-4A42-B5D8-324146AFCF25"), pid = 2 };

        private static void ReadApplications()
        {
            _refreshAt = Environment.TickCount64 + (long)TimeSpan.FromMinutes(5).TotalMilliseconds;
            IShellItem? folder = null;
            object? items = null;
            try
            {
                if (SHGetKnownFolderItem(AppsFolder, 0, 0, typeof(IShellItem).GUID, out folder) < 0 || folder == null ||
                    folder.BindToHandler(0, EnumItems, typeof(IEnumShellItems).GUID, out items) < 0 ||
                    items is not IEnumShellItems applications) return;
                ById.Clear();
                ByPath.Clear();
                while (applications.Next(1, out var item, out _) == 0 && item != null)
                {
                    object? store = null;
                    try
                    {
                        if (item.GetDisplayName(0, out var name) < 0 || string.IsNullOrWhiteSpace(name) ||
                            item.BindToHandler(0, PropertyStore, typeof(IPropertyStore).GUID, out store) < 0 ||
                            store == null) continue;

                        if (DesktopWindows.ReadString(store, DesktopWindows.AppIdKey) is { } id) ById[id] = name;
                        // Argument-specific shortcuts (e.g. a developer prompt) only match by ID.
                        if (DesktopWindows.ReadString(store, LinkTarget) is { } path && Path.IsPathFullyQualified(path) &&
                            string.IsNullOrWhiteSpace(DesktopWindows.ReadString(store, DesktopWindows.LinkArgumentsKey)))
                        {
                            // A shared host must not take the name of an arbitrary application.
                            if (!ByPath.TryAdd(path, name) && ByPath[path] != name) ByPath[path] = null;
                        }
                    }
                    catch (COMException) { }
                    finally
                    {
                        if (store != null) Marshal.ReleaseComObject(store);
                        Marshal.ReleaseComObject(item);
                    }
                }
            }
            catch (Exception e) when (e is COMException or UnauthorizedAccessException) { }
            finally
            {
                if (items != null) Marshal.ReleaseComObject(items);
                if (folder != null) Marshal.ReleaseComObject(folder);
            }
        }

        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("70629033-E363-4A28-A567-0DB78006E6D7")]
        private interface IEnumShellItems
        {
            [PreserveSig] int Next(uint count, out IShellItem? item, out uint fetched);
        }

        [DllImport("shell32.dll", ExactSpelling = true)]
        private static extern int SHGetKnownFolderItem(in Guid folder, uint flags, nint token, in Guid iid, out IShellItem? item);
    }
}
