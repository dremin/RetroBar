#nullable enable
using RetroBar.Utilities.Superbar;
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using IShellLink = ManagedShell.ShellFolders.Interfaces.IShellLink;
using static ManagedShell.Interop.NativeMethods;

namespace RetroBar.Controls.Superbar
{
    internal static partial class JumpList
    {
        // IApplicationDocumentLists exposes only these two categories. The app owns
        // its custom categories and tasks. Do not open or modify the shell's caches.
        private enum Category { Recent, Frequent }
        private static readonly Guid Unknown = new("00000000-0000-0000-C000-000000000046");
        private static readonly PROPERTYKEY LinkTitle = new() { fmtid = new("F29F85E0-4FF9-1068-AB91-08002B27B3D9"), pid = 2 };

        private static (List<Destination> Recent, List<Destination> Frequent) ReadLists(string id)
        {
            IApplicationDocumentLists? lists = null;
            var recent = new List<Destination>();
            var frequent = new List<Destination>();
            try
            {
                lists = (IApplicationDocumentLists)new ApplicationDocumentLists();
                if (lists.SetAppID(id) == 0)
                {
                    ReadCategory(lists, Category.Recent, recent);
                    ReadCategory(lists, Category.Frequent, frequent);
                }
            }
            catch (Exception ex) when (ex is COMException or InvalidCastException or UnauthorizedAccessException) { }
            finally { if (lists != null) Marshal.ReleaseComObject(lists); }
            return (recent, frequent);
        }

        private static void ReadCategory(IApplicationDocumentLists lists, Category category, List<Destination> items)
        {
            IObjectArray? entries = null;
            try
            {
                if (lists.GetList(category, Limit, typeof(IObjectArray).GUID, out entries) < 0 ||
                    entries == null || entries.GetCount(out var count) < 0) return;

                for (uint i = 0; i < Math.Min(count, Limit); i++)
                {
                    if (entries.GetAt(i, Unknown, out var item) < 0 || item == null) continue;
                    try
                    {
                        if (item is IShellLink link)
                        {
                            if (ReadLink(link) is { } command) items.Add(command);
                        }
                        else if (item is IShellItem shell && shell.GetDisplayName(0x80058000, out var path) == 0 &&
                            !string.IsNullOrEmpty(path)) // SIGDN_FILESYSPATH
                            items.Add(new(path));
                    }
                    catch (Exception ex) when (ex is COMException or InvalidCastException or UnauthorizedAccessException) { }
                    finally { Marshal.ReleaseComObject(item); }
                }
            }
            finally { if (entries != null) Marshal.ReleaseComObject(entries); }
        }

        private static Destination? ReadLink(IShellLink link)
        {
            const int max = 32768;
            var text = new StringBuilder(max);
            link.GetPath(text, max, out _, 0);
            if (text.Length >= max - 1) return null;
            var path = text.ToString();
            if (!Path.IsPathFullyQualified(path)) return null;

            // PKEY_Link_Arguments preserves the full command line including its quoting.
            // GetArguments is only a fallback for providers without a property store.
            string? arguments = DesktopWindows.ReadString(link, DesktopWindows.LinkArgumentsKey);
            if (arguments == null)
            {
                link.GetArguments(text.Clear(), max);
                if (text.Length >= max - 1) return null;
                arguments = text.ToString();
            }
            link.GetWorkingDirectory(text.Clear(), max);
            var folder = text.ToString();
            return new(path, arguments, folder, DesktopWindows.ReadString(link, LinkTitle));
        }

        [ComImport, Guid("86BEC222-30F2-47E0-9F25-60D11CD75C28")]
        private class ApplicationDocumentLists { }

        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("3C594F9F-9F30-47A1-979A-C9E83D3D0A06")]
        private interface IApplicationDocumentLists
        {
            [PreserveSig] int SetAppID([MarshalAs(UnmanagedType.LPWStr)] string id);
            [PreserveSig] int GetList(Category type, uint count, in Guid iid, out IObjectArray? result);
        }

        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("92CA9DCD-5622-4BBA-A805-5E9F541BD8C9")]
        private interface IObjectArray
        {
            [PreserveSig] int GetCount(out uint count);
            [PreserveSig] int GetAt(uint index, in Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object? item);
        }
    }
}
