using ManagedShell;
using ManagedShell.AppBar;
using ManagedShell.Common.Logging;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;

namespace RetroBar.Utilities
{
    public class WindowManager : IDisposable
    {
        private static readonly object ReopenLock = new object();

        private bool _isSettingDisplays;
        private int _pendingDisplayEvents;
        private List<AppBarScreen> _screenState = new List<AppBarScreen>();
        private List<Taskbar> _taskbars = new List<Taskbar>();

        private readonly DictionaryManager _dictionaryManager;
        private readonly ExplorerMonitor _explorerMonitor;
        private readonly StartMenuMonitor _startMenuMonitor;
        private readonly ShellManager _shellManager;
        private readonly Updater _updater;
        private HotkeyManager _hotkeyManager;

        public WindowManager(DictionaryManager dictionaryManager, ExplorerMonitor explorerMonitor, ShellManager shellManager, StartMenuMonitor startMenuMonitor, Updater updater, HotkeyManager hotkeyManager)
        {
            _dictionaryManager = dictionaryManager;
            _explorerMonitor = explorerMonitor;
            _shellManager = shellManager;
            _startMenuMonitor = startMenuMonitor;
            _updater = updater;
            _hotkeyManager = hotkeyManager;

            _shellManager.ExplorerHelper.HideExplorerTaskbar = true;

            OpenTaskbars();

            _explorerMonitor.ExplorerMonitorStart(this, _shellManager);

            Settings.Instance.PropertyChanged += Settings_PropertyChanged;
        }

        private void Settings_PropertyChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName is nameof(Settings.ShowMultiMon) or nameof(Settings.ShowSuperbarMultiMon) &&
                AppBarScreen.FromAllScreens().Count > 1)
            {
                ReopenTaskbars();
            }
        }

        public void ReopenTaskbars()
        {
            lock (ReopenLock)
            {
                CloseTaskbars();
                OpenTaskbars();
            }
        }

        public void NotifyWorkAreaChange()
        {
            ShellLogger.Debug($"WindowManager: Work area change notification received");
            HandleDisplayChange();
        }

        public void NotifyDisplayChange(ScreenSetupReason reason)
        {
            ShellLogger.Debug($"WindowManager: Display change notification received ({reason})");
            HandleDisplayChange();
        }

        private void HandleDisplayChange()
        {
            lock (ReopenLock)
            {
                _pendingDisplayEvents++;

                if (_isSettingDisplays)
                {
                    return;
                }

                _isSettingDisplays = true;

                try
                {
                    while (_pendingDisplayEvents > 0)
                    {
                        // Skip re-opening taskbars if the screens haven't changed
                        ResetScreenCache();
                        List<AppBarScreen> newScreens = AppBarScreen.FromAllScreens();
                        if (!HaveDisplaysChanged(newScreens))
                        {
                            _pendingDisplayEvents--;
                            continue;
                        }

                        // update our knowledge of the displays present
                        _screenState = newScreens;

                        ProcessDisplayChanges();

                        _pendingDisplayEvents--;
                    }
                }
                finally
                {
                    _isSettingDisplays = false;
                    ShellLogger.Debug($"WindowManager: Finished processing display events");
                }
            }
        }

        private void ProcessDisplayChanges()
        {
            HashSet<string> openScreens = _taskbars.Select(t => t.Screen.DeviceName).ToHashSet(StringComparer.OrdinalIgnoreCase);
            HashSet<string> sysScreens = _screenState.Select(s => s.DeviceName).ToHashSet(StringComparer.OrdinalIgnoreCase);

            // abort if we have no screens or if we are removing all screens without adding new ones
            if (sysScreens.Count == 0)
            {
                return;
            }

            // In single-monitor mode, just use the primary screen and early-return
            if (!Settings.Instance.CurrentMultiMon)
            {
                if (_taskbars.Count > 0)
                {
                    ShellLogger.Debug($"WindowManager: Updating taskbar on primary screen");
                    _taskbars[0].Screen = AppBarScreen.FromPrimaryScreen();
                    _taskbars[0].UpdatePosition();
                }
                else
                {
                    OpenTaskbar(AppBarScreen.FromPrimaryScreen());
                }
                return;
            }

            // if we have the same screen names before and after, skip setup and just refresh with updated screen information
            if (openScreens.SetEquals(sysScreens))
            {
                RefreshTaskbarScreens();
                return;
            }

            // close windows associated with removed screens
            ProcessRemovedScreens(openScreens.Except(sysScreens, StringComparer.OrdinalIgnoreCase).ToHashSet(StringComparer.OrdinalIgnoreCase));

            // refresh existing window screen properties with updated screen information
            RefreshTaskbarScreens();

            // open windows on newly added screens
            ProcessAddedScreens(sysScreens.Except(openScreens, StringComparer.OrdinalIgnoreCase).ToHashSet(StringComparer.OrdinalIgnoreCase));
        }

        private void RefreshTaskbarScreens()
        {
            foreach (var screen in _screenState)
            {
                if (GetMonitorTaskbar(screen.DeviceName) is Taskbar taskbar)
                {
                    ShellLogger.Debug($"WindowManager: Updating taskbar on screen {screen.DeviceName}");
                    taskbar.Screen = screen;
                    taskbar.UpdateMonitorControls();
                    taskbar.UpdatePosition();
                }
            }
        }

        private void ProcessAddedScreens(HashSet<string> addedScreens)
        {
            foreach (var screen in _screenState)
            {
                if (addedScreens.Contains(screen.DeviceName))
                {
                    OpenTaskbar(screen);
                }
            }
        }

        private void ProcessRemovedScreens(HashSet<string> removedScreens)
        {
            foreach (var name in removedScreens)
            {
                if (GetMonitorTaskbar(name) is Taskbar taskbar)
                {
                    ShellLogger.Debug($"WindowManager: Closing taskbar from screen {taskbar.Screen.DeviceName}");
                    taskbar.AllowClose = true;
                    taskbar.Close();
                    _taskbars.Remove(taskbar);
                }
            }
        }

        public bool IsValidHMonitor(IntPtr hMonitor)
        {
            foreach(var screen in _screenState)
            {
                if (screen.HMonitor == hMonitor)
                {
                    return true;
                }
            }

            return false;
        }

        public Taskbar GetMonitorTaskbar(IntPtr hMonitor)
        {
            foreach (var taskbar in _taskbars)
            {
                if (taskbar.Screen.HMonitor == hMonitor)
                {
                    return taskbar;
                }
            }

            return null;
        }

        public Taskbar GetMonitorTaskbar(string deviceName)
        {
            foreach (var taskbar in _taskbars)
            {
                if (string.Equals(taskbar.Screen.DeviceName, deviceName, StringComparison.OrdinalIgnoreCase))
                {
                    return taskbar;
                }
            }

            return null;
        }

        public Taskbar GetPrimaryTaskbar()
        {
            foreach (var taskbar in _taskbars)
            {
                if (taskbar.Screen.Primary)
                {
                    return taskbar;
                }
            }

            return null;
        }

        private void CloseTaskbars()
        {
            ShellLogger.Debug($"WindowManager: Closing all taskbars");

            foreach (var taskbar in _taskbars)
            {
                taskbar.AllowClose = true;
                taskbar.Close();
            }

            _taskbars.Clear();
        }

        private void OpenTaskbars()
        {
            _screenState = AppBarScreen.FromAllScreens();

            ShellLogger.Debug($"WindowManager: Opening taskbars");

            if (Settings.Instance.CurrentMultiMon)
            {
                foreach (var screen in _screenState)
                {
                    OpenTaskbar(screen);
                }
            }
            else
            {
                OpenTaskbar(AppBarScreen.FromPrimaryScreen());
            }
        }

        private void OpenTaskbar(AppBarScreen screen)
        {
            ShellLogger.Debug($"WindowManager: Opening taskbar on screen {screen.DeviceName}");
            Taskbar taskbar = new Taskbar(this, _dictionaryManager, _shellManager, _startMenuMonitor, _updater, _hotkeyManager, screen, Settings.Instance.Edge, Settings.Instance.AutoHide ? AppBarMode.AutoHide : AppBarMode.Normal);
            taskbar.Show();

            _taskbars.Add(taskbar);
        }

        private bool HaveDisplaysChanged(List<AppBarScreen> newScreens)
        {
            if (_screenState.Count == newScreens.Count)
            {
                bool same = true;
                for (int i = 0; i < newScreens.Count; i++)
                {
                    AppBarScreen current = newScreens[i];
                    if (!(_screenState[i].Bounds == current.Bounds && string.Equals(_screenState[i].DeviceName, current.DeviceName, StringComparison.OrdinalIgnoreCase) && _screenState[i].Primary == current.Primary && _screenState[i].HMonitor == current.HMonitor))
                    {
                        same = false;
                        break;
                    }
                }

                if (same)
                {
                    ShellLogger.Debug("WindowManager: No display changes");
                    return false;
                }
            }

            return true;
        }

        private void ResetScreenCache()
        {
            // use reflection to empty screens cache
            const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic;
            var fi = typeof(Screen).GetField("screens", flags) ?? typeof(Screen).GetField("s_screens", flags)
                ?? throw new Exception("Can't find & reset screens cache inside winforms");
            fi.SetValue(null, null);
        }

        public void Dispose()
        {
            _shellManager.ExplorerHelper.HideExplorerTaskbar = false;
            Settings.Instance.PropertyChanged -= Settings_PropertyChanged;
        }
    }
}
