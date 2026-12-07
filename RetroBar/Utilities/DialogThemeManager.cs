using ManagedShell.Common.Logging;
using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace RetroBar.Utilities
{
    /// <summary>
    /// Applies RetroBar's own (optional) dark styling to WPF dialogs and context menus.
    ///
    /// RetroBar's themes only describe the taskbar itself. The dialogs and menus are
    /// plain WPF windows/popups, so their colours normally come from Windows'
    /// light-only system palette. When a system dark mode (or a Windhawk dark theme
    /// mod) is active this produces the washed out / inverted / unreadable results
    /// people run into. Merging the dictionaries below gives us a self-contained,
    /// predictable palette that cannot be broken by anything hooking into the system
    /// theme.
    /// </summary>
    internal static class DialogThemeManager
    {
        private const string DarkMenusUri = "/RetroBar;component/Styles/MenusDark.xaml";
        private const string DarkDialogsUri = "/RetroBar;component/Styles/DialogsDark.xaml";

        // DWM window attributes used to darken the native title bar.
        private const int DwmwaUseImmersiveDarkMode = 20;
        private const int DwmwaUseImmersiveDarkModeBefore20H1 = 19;
        private const int DwmwaBorderColor = 34;
        private const int DwmwaCaptionColor = 35;
        private const int DwmwaTextColor = 36;

        private static ResourceDictionary _darkMenus;

        public static bool UseDarkTheme => Settings.Instance.DialogTheme == DialogThemeOption.Dark;

        /// <summary>
        /// Merges/unmerges the dark context menu styles in the application resources.
        /// Must always run after the RetroBar theme dictionaries have been loaded so
        /// that the dark implicit styles take precedence.
        /// </summary>
        public static void ApplyMenuTheme()
        {
            System.Collections.ObjectModel.Collection<ResourceDictionary> dictionaries = Application.Current?.Resources?.MergedDictionaries;

            if (dictionaries == null)
            {
                return;
            }

            if (_darkMenus != null)
            {
                dictionaries.Remove(_darkMenus);
                _darkMenus = null;
            }

            if (!UseDarkTheme)
            {
                return;
            }

            try
            {
                _darkMenus = new ResourceDictionary { Source = new Uri(DarkMenusUri, UriKind.Relative) };
                dictionaries.Add(_darkMenus);
            }
            catch (Exception e)
            {
                _darkMenus = null;
                ShellLogger.Error($"DialogThemeManager: Unable to load dark menu styles: {e.Message}");
            }
        }

        /// <summary>
        /// Merges the dark dialog styles into a window. Safe to call more than once;
        /// the dictionary is only added if it is not already present.
        /// </summary>
        public static void ApplyDialogTheme(Window window)
        {
            if (window == null || !UseDarkTheme)
            {
                return;
            }

            foreach (ResourceDictionary dictionary in window.Resources.MergedDictionaries)
            {
                if (dictionary.Source != null && dictionary.Source.OriginalString == DarkDialogsUri)
                {
                    return;
                }
            }

            try
            {
                window.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri(DarkDialogsUri, UriKind.Relative) });
            }
            catch (Exception e)
            {
                ShellLogger.Error($"DialogThemeManager: Unable to load dark dialog styles: {e.Message}");
            }
        }

        /// <summary>
        /// Asks DWM to render the window frame in dark mode. On Windows 10 1809+ the
        /// attribute is 20, on earlier builds it is 19; both are best effort and a
        /// failure simply leaves the standard frame in place. Windows 11 additionally
        /// supports explicit caption/text/border colours, which keeps the frame
        /// consistent with the dialog background.
        /// </summary>
        public static void ApplyWindowChrome(Window window)
        {
            if (window == null || !UseDarkTheme)
            {
                return;
            }

            IntPtr handle = new WindowInteropHelper(window).Handle;

            if (handle == IntPtr.Zero)
            {
                return;
            }

            try
            {
                int enabled = 1;

                if (DwmSetWindowAttribute(handle, DwmwaUseImmersiveDarkMode, ref enabled, sizeof(int)) != 0)
                {
                    DwmSetWindowAttribute(handle, DwmwaUseImmersiveDarkModeBefore20H1, ref enabled, sizeof(int));
                }

                if (Environment.OSVersion.Version.Build >= 22000)
                {
                    int caption = ToColorRef(0x20, 0x20, 0x20);
                    int text = ToColorRef(0xF0, 0xF0, 0xF0);
                    int border = ToColorRef(0x3E, 0x3E, 0x3E);

                    DwmSetWindowAttribute(handle, DwmwaCaptionColor, ref caption, sizeof(int));
                    DwmSetWindowAttribute(handle, DwmwaTextColor, ref text, sizeof(int));
                    DwmSetWindowAttribute(handle, DwmwaBorderColor, ref border, sizeof(int));
                }
            }
            catch (DllNotFoundException)
            {
                // Very old Windows versions: keep the default frame.
            }
            catch (EntryPointNotFoundException)
            {
                // Very old Windows versions: keep the default frame.
            }
        }

        private static int ToColorRef(byte r, byte g, byte b)
        {
            return r | (g << 8) | (b << 16);
        }

        [DllImport("dwmapi.dll", PreserveSig = true)]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int attributeValue, int attributeSize);
    }
}
