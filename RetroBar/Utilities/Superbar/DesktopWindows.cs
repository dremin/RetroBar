#nullable enable
using System;
using System.Runtime.InteropServices;
using System.Text;
using static ManagedShell.Interop.NativeMethods;

namespace RetroBar.Utilities.Superbar
{
    /// <summary>Window actions and shell properties for tasks provided by ManagedShell.</summary>
    internal static class DesktopWindows
    {
        internal static bool IsCurrent(WindowSnapshot window)
        {
            if (window.Handle == 0 || !IsWindowVisible(window.Handle) ||
                GetWindowThreadProcessId(window.Handle, out var pid) == 0) return false;
            return window.ProcessId == 0 || pid == window.ProcessId;
        }

        internal static bool Toggle(WindowSnapshot window, bool minimizeActive = true)
        {
            var hwnd = window.Handle;
            // ManagedShell and EnumWindows can legitimately disagree on the host path or
            // AppID of a packaged app. Verify the actual HWND owner at the point of use.
            if (window.ProcessId == 0 || window.ProcessId == Environment.ProcessId || !IsCurrent(window))
                return false;

            // Clicking the preview itself may already have taken focus from the target.
            if (IsIconic(hwnd))
            {
                if (!ShowWindowAsync(hwnd, WindowShowStyle.Restore))
                    return false;
            }
            else if (minimizeActive && window.IsActive && IsWindowEnabled(hwnd) && CanMinimize(hwnd))
            {
                return ShowWindowAsync(hwnd, WindowShowStyle.Minimize);
            }
            var popup = GetLastActivePopup(hwnd);
            if (popup != IntPtr.Zero && popup != hwnd && IsWindowVisible(popup) && IsWindowEnabled(popup) &&
                GetWindowThreadProcessId(popup, out var owner) != 0 && owner == window.ProcessId)
                hwnd = popup;
            return SetForegroundWindow(hwnd);
        }

        private static bool CanMinimize(nint hwnd)
        {
            if ((GetWindowLong(hwnd, WindowLongFlags.GWL_STYLE) & (int)WindowStyles.WS_MINIMIZEBOX) == 0) return false;
            var menu = GetSystemMenu(hwnd, false);
            if (menu == IntPtr.Zero) return true;
            var state = GetMenuState(menu, 0xf020, 0);
            return state == uint.MaxValue || (state & 3) == 0;
        }

        internal static void SystemCommand(WindowSnapshot window, int command)
        {
            if (window.ProcessId == 0 || window.ProcessId == Environment.ProcessId ||
                !IsCurrent(window) || !IsWindowEnabled(window.Handle)) return;
            if (command == 0xf020 && (IsIconic(window.Handle) || !CanMinimize(window.Handle))) return;
            if (command is 0xf000 or 0xf010) SetForegroundWindow(window.Handle);
            PostMessage(window.Handle, (uint)WM.SYSCOMMAND, (IntPtr)command, IntPtr.Zero);
        }

        internal static bool IsFolderWindow(WindowSnapshot window)
        {
            if (window.ProcessId == 0 || !IsCurrent(window)) return false;
            var name = new StringBuilder(64);
            return GetClassName(window.Handle, name, name.Capacity) > 0 &&
                name.ToString() is "CabinetWClass" or "ExploreWClass";
        }

        internal static readonly PROPERTYKEY LinkArgumentsKey = new() { fmtid = new("436F2667-14E2-4FEB-B30A-146C53B5B674"), pid = 100 };
        private static readonly Guid AppModel = new("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3");
        internal static readonly PROPERTYKEY AppIdKey = new() { fmtid = AppModel, pid = 5 };
        private static readonly PROPERTYKEY RelaunchCommandKey = new() { fmtid = AppModel, pid = 2 };
        private static readonly PROPERTYKEY RelaunchIconKey = new() { fmtid = AppModel, pid = 3 };
        private static readonly PROPERTYKEY RelaunchNameKey = new() { fmtid = AppModel, pid = 4 };

        internal static string? ReadRelaunchIcon(WindowSnapshot window) =>
            ReadWindowProperty(window, store => ReadString(store, RelaunchIconKey));

        internal static string? ReadRelaunchName(WindowSnapshot window) =>
            ReadWindowProperty(window, store =>
            {
                // Relaunch metadata requires an explicit window AppID and a command.
                // Only check for its presence. Launching still uses the original pin or executable.
                var id = ReadString(store, AppIdKey);
                if (string.IsNullOrWhiteSpace(id) ||
                    string.IsNullOrWhiteSpace(ReadString(store, RelaunchCommandKey))) return null;
                return ReadString(store, RelaunchNameKey);
            });

        private static string? ReadWindowProperty(WindowSnapshot window, Func<IPropertyStore, string?> read)
        {
            if (window.ProcessId == 0 || !IsCurrent(window)) return null;
            Guid iid = typeof(IPropertyStore).GUID;
            if (SHGetPropertyStoreForWindow(window.Handle, ref iid, out var store) < 0 || store == null)
                return null;

            try { return read(store); }
            finally { Marshal.ReleaseComObject(store); }
        }

        internal static string? ReadString(object source, PROPERTYKEY key)
        {
            if (source is not IPropertyStore store) return null;
            PropVariant value = default;
            try
            {
                store.GetValue(ref key, out value);
                return value.Type == VarEnum.VT_LPWSTR ? value.Value as string : null;
            }
            catch (COMException) { return null; }
            finally { value.Clear(); }
        }

        [DllImport("user32.dll")] private static extern uint GetMenuState(nint menu, uint command, uint flags);
        [DllImport("user32.dll")] private static extern bool ShowWindowAsync(nint hwnd, WindowShowStyle command);
    }
}
