![RetroBar screenshot](https://raw.githubusercontent.com/dremin/retrobar/master/retrobar-preview.png)

# RetroBar
[![Current release](https://img.shields.io/github/v/release/dremin/RetroBar)](https://github.com/dremin/RetroBar/releases/latest) ![Build status](https://github.com/dremin/RetroBar/workflows/RetroBar/badge.svg)  [![Discord](https://img.shields.io/badge/discord-white?logo=discord)](https://discord.gg/8bGuPmerxC)

Pining for simpler times? RetroBar teleports you back in time by replacing your modern Windows taskbar with the classic Windows 95, 98, Me, 2000, XP, or Vista style.

RetroBar is based on the [ManagedShell](https://github.com/cairoshell/ManagedShell) library for great compatibility and performance.

## Requirements
- Windows 7 SP1, Windows 8.1, Windows 10, or Windows 11
  - Fresh installs of Windows 7 may require additional Windows updates. See [#1319](https://github.com/dremin/RetroBar/issues/1319) for details.
- Microsoft .NET Desktop Runtime - When using the RetroBar installer, this is automatically downloaded and installed if necessary. If you're using the portable version, you will be prompted to download on first launch.

## Features
- Replaces default Windows taskbar with classic layout
- Native notification area with balloon notification support
- Native task list with UWP app support and drag reordering
- Quick launch toolbar
- Start button opens modern start menu
- Ability to show or hide the clock
- Ability to auto-hide the taskbar
- Locked and unlocked taskbar appearances
- Display taskbar on any side of the screen (even on Windows 11)
- Resizable taskbar with support for multiple rows
- Option to display the taskbar, notification area, and clock on multiple monitors
- Ability to show Vista-style window thumbnails
- Customizable XP-style collapsible notification area with drag reordering
- Input language and keyboard layout switcher
- Custom theme support

## Included themes
- System (Classic, XP, and Vista)
- Watercolor
- Windows 95-98
- Windows Me
- Windows 2000
- Windows XP:
  - Classic
  - Blue
  - Olive Green
  - Silver
  - Royale
  - Royale Noir
  - Embedded Style
  - Zune Style
- Windows Longhorn Aero
- Windows Vista:
  - Aero
  - Basic
  - Classic

Looking for more themes? [Check out the great community-made RetroBar themes on DeviantArt](https://www.deviantart.com/tag/retrobar), and the theme-repository channel on [our Discord](https://discord.gg/8bGuPmerxC)!

## Supported languages
- Arabic (العربية)
- Basque (euskara)
- Belarusian (беларуская)
- Bulgarian (български)
- Catalan (català)
- Chinese (Simplified) (中文(简体))
- Chinese (Traditional) (中文(繁體))
- Croatian (hrvatski)
- Czech (čeština)
- Danish (dansk)
- Dutch (Nederlands)
- English
- English (United Kingdom)
- Finnish (Suomi)
- French (français)
- German (Deutsch)
- Greek (ελληνικά)
- Hebrew (עברית)
- Hungarian (magyar)
- Icelandic (íslenska)
- Indonesian (Indonesia)
- Italian (italiano)
- Japanese (日本語)
- Korean (한국어)
- Latvian (latviešu)
- Lithuanian (lietuvių)
- Luxembourgish (Lëtzebuergesch)
- Macedonian (Македонски)
- Malay (Melayu)
- Maltese (Malti)
- Norsk (bokmål)
- Persian (فارسی)
- Polish (polski)
- Portuguese (português)
- Romanian (română)
- Russian (русский)
- Serbian (Cyrillic) (српски)
- Serbian (Latin) (srpski)
- Slovak (slovenčina)
- Spanish (español)
- Swedish (svenska)
- Thai (ไทย)
- Turkish (Türkçe)
- Ukrainian (українська)
- Vietnamese (Tiếng Việt)
- Welsh (Cymraeg)

## Custom languages and themes
RetroBar supports custom languages and themes. You may install community-made theme files that you have downloaded in RetroBar Properties > Advanced.

You may manually install custom languages or themes by creating a `Languages` or a `Themes` directory in `%localappdata%\RetroBar`, and placing valid `.xaml` language or theme files there.

Themes use the XAML `ResourceDictionary` format. When creating a new theme, [view the included example themes](https://github.com/dremin/RetroBar/tree/master/RetroBar/Themes) to get started.

## Open-Shell Menu users

You may need to adjust some Open-Shell Menu settings for the best compatibility with RetroBar. We recommend the following settings:

- Controls > Windows Key opens > Open-Shell Menu
- Menu Look > Align start menu to working area

## Customizations in this fork

This fork adds a few personal-use options on top of upstream RetroBar. All of them
live in **Properties** (right-click the taskbar → Properties).

### Preserve original taskbar pin order
*Properties → Taskbar → “Preserve original taskbar pin order”* (off by default).

When enabled, taskbar buttons are ordered the way your Windows taskbar pins are
ordered: pinned apps come first, in their exact pinned order, followed by the other
running windows.

The order is read from the same place Explorer keeps it:
`HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Taskband` — the binary
`FavoritesResolve` / `Favorites` values contain the ordered list of pinned shortcuts
(located in `%AppData%\Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar`).
The shortcuts are resolved with `IShellLink` so that windows can be matched by their
executable path, and UWP apps by their `AppUserModelID`. The list is refreshed
automatically when shortcuts change and re-read every few seconds, so pinning or
reordering in Windows is picked up without restarting RetroBar.

> The undocumented `IPinnedList3` COM interface (`0dd7984b-777b-4cc1-9013-0543bf60b75e`)
> exposes the same list, but its vtable changes between Windows builds; calling it from
> a third-party process is a good way to crash Explorer. The registry representation is
> the exact order Explorer writes and is what this implementation reads.

### Custom Start button text
*Properties → Taskbar → Start button → “Start button text”*.

Overrides the label drawn on the Start button (for example `MENU`, `Begin`, `Go`).
Leave the box empty (or press **Reset**) to fall back to the text defined by the
current theme. The setting applies instantly to the taskbar and to the preview.

### Dark menus and dialogs
*Properties → Advanced → “Theme:”* (menus and dialogs).

`Dark` (the default in this fork) gives RetroBar its own self-contained dark styling
for:

- every WPF `ContextMenu`/`MenuItem`/`Separator` (taskbar menu, task button menu,
  input language and IME menus),
- the **Properties** window and the **Customize Notifications** window: window
  background, text, check boxes, combo boxes, text boxes, buttons, sliders, tabs,
  group boxes and the notification list.

It also calls `DwmSetWindowAttribute(DWMWA_USE_IMMERSIVE_DARK_MODE)` (attribute 20, or
19 on Windows 10 builds before 20H1) so the native title bar turns dark as well, and
on Windows 11 sets matching caption/text/border colours.

Because the palette is explicit and does not use `SystemColors`, the dialogs stay
legible when a system dark mode or a Windhawk dark theme mod is active. The taskbar
itself is untouched — it keeps using the selected RetroBar theme. `Follow the RetroBar
theme (light)` restores the original behaviour.

The dark styling lives in `RetroBar/Styles/` (`DialogCommon.xaml`, `DialogsDark.xaml`,
`MenusDark.xaml`) and is applied from `Utilities/DialogThemeManager.cs`.

### Building a ready-to-install build
`.github/workflows/build-installer.yml` builds the app for x64/x86/ARM64 (and the
Windows 7/8 compatible `net6.0-windows` build) on Windows and compiles
`RetroBarInstaller.exe` with Inno Setup. Run it from **Actions → Build installer →
Run workflow** and download the `RetroBar Installer` (or `RetroBar Portable`)
artifact from the run summary.
