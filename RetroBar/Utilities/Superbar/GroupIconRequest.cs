#nullable enable
using ManagedShell.ShellFolders.Enums;
using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using static ManagedShell.Interop.NativeMethods;
using SIZE = ManagedShell.ShellFolders.Interfaces.SIZE;

namespace RetroBar.Utilities.Superbar
{
    // The taskbar represents an application. WM_GETICON can instead describe the
    // current document, folder, or drive. Do not include focus or title in this key.
    internal readonly record struct GroupIconRequest(string? Shortcut, string? AppId, string? File, int Pixels)
    {
        internal const string ExplorerId = "Microsoft.Windows.Explorer";
        internal static readonly string Explorer = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");

        internal static GroupIconRequest For(TaskGroup group, int pixels)
        {
            var pin = group.Pin?.LaunchPath;
            var first = group.Windows.FirstOrDefault();
            string? id = group.Pin?.AppId ?? group.Windows.FirstOrDefault(w => w.AppId != null)?.AppId;
            bool explorer = string.Equals(id, ExplorerId, StringComparison.OrdinalIgnoreCase);
            if (!explorer && first != null && string.Equals(first.ExePath, Explorer, StringComparison.OrdinalIgnoreCase)
                && DesktopWindows.IsFolderWindow(first))
            {
                explorer = true;
                id ??= ExplorerId;
            }
            // An AppUserModelID is a name within AppsFolder, never a parsing path.
            if (string.IsNullOrWhiteSpace(id) || id.Length > 128 || id.IndexOfAny(['\\', '/', ':', '\0']) >= 0 ||
                id is "." or "..") id = null;
            string? shortcut = pin?.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) == true ? pin : null;
            var file = explorer ? Explorer : shortcut == null ? pin : null;
            if (file == null && id == null && group.Windows.Count > 1 && first?.ExePath is { } exe &&
                !string.Equals(exe, Explorer, StringComparison.OrdinalIgnoreCase) &&
                group.Windows.All(w => string.Equals(w.ExePath, exe, StringComparison.OrdinalIgnoreCase)))
                file = exe;
            return shortcut == null && id == null && file == null ? default : new(shortcut, id, file, pixels);
        }

        internal Task<BitmapSource?> LoadAsync(WindowSnapshot? representative = null)
        {
            if (this == default) return Task.FromResult<BitmapSource?>(null);
            var request = this;
            return ShellWorker.InvokeAsync(() => request.Load(representative));
        }

        private BitmapSource? Load(WindowSnapshot? window)
        {
            try
            {
                if (Shortcut != null && ShellWorker.Local(Shortcut) && (ReadItem(Shortcut) ?? TaskIcon.Read(Shortcut)) is { } custom)
                    return custom;
                if (AppId != null)
                {
                    if (window != null && !string.Equals(AppId, ExplorerId, StringComparison.OrdinalIgnoreCase) &&
                        DesktopWindows.ReadRelaunchIcon(window) is { } spec && Extract(spec) is { } resource)
                        return resource;
                    if (ReadItem(@"shell:AppsFolder\" + AppId) is { } registered) return registered;
                }
                return File != null && ShellWorker.Local(File) ? ReadItem(File) ?? TaskIcon.Read(File) : null;
            }
            catch (Exception ex) when (ex is COMException or InvalidOperationException or ArgumentException
                or IOException or UnauthorizedAccessException or NotSupportedException or System.Security.SecurityException)
            {
                return null;
            }
        }

        private BitmapSource? Extract(string spec)
        {
            int comma = spec.LastIndexOf(',');
            if (comma <= 0 || !int.TryParse(spec.AsSpan(comma + 1), out int index)) return null;
            var path = Environment.ExpandEnvironmentVariables(spec[..comma].Trim().Trim('"'));
            if (!ShellWorker.Local(path) || Path.GetExtension(path).ToLowerInvariant() is not (".exe" or ".dll" or ".ico")) return null;
            var result = SHDefExtractIconW(path, index, 0, out var icon, 0, (uint)Pixels);
            if (result == 0) return TaskIcon.FromOwnedIcon(icon);
            if (icon != 0) DestroyIcon(icon);
            return null;
        }

        private BitmapSource? ReadItem(string name)
        {
            IShellItemImageFactory? item = null;
            nint bitmap = 0;
            try
            {
                if (SHCreateItemFromParsingName(name, 0, typeof(IShellItemImageFactory).GUID, out item) < 0 ||
                    item == null || item.GetImage(new SIZE(Pixels, Pixels), SIIGBF.ICONONLY, out bitmap) < 0 || bitmap == 0)
                    return null;
                var image = Imaging.CreateBitmapSourceFromHBitmap(bitmap, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                image.Freeze();
                return image;
            }
            finally
            {
                if (bitmap != 0) DeleteObject(bitmap);
                if (item != null) Marshal.ReleaseComObject(item);
            }
        }

        // GetImage returns an HRESULT. Keep PreserveSig for this call.
        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("BCC18B79-BA16-442F-80C4-8A59C30C463B")]
        private interface IShellItemImageFactory
        {
            [PreserveSig] int GetImage(SIZE size, SIIGBF flags, out nint bitmap);
        }

        [DllImport("shell32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
        private static extern int SHCreateItemFromParsingName(string name, nint context, in Guid iid, out IShellItemImageFactory? item);
        [DllImport("shell32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
        private static extern int SHDefExtractIconW(string file, int index, uint flags, out nint large, nint small, uint size);
    }
}
