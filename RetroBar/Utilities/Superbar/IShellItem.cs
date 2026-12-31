#nullable enable
using System;
using System.Runtime.InteropServices;

namespace RetroBar.Utilities.Superbar
{
    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE")]
    internal interface IShellItem
    {
        [PreserveSig] int BindToHandler(nint context, in Guid handler, in Guid iid,
            [MarshalAs(UnmanagedType.Interface)] out object? result);
        [PreserveSig] int GetParent(out IShellItem parent);
        [PreserveSig] int GetDisplayName(uint format, [MarshalAs(UnmanagedType.LPWStr)] out string? name);
    }
}
