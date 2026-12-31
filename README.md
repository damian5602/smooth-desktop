# Smooth Desktop

Icon labels use the full cell width with a four-pixel margin on each side. Select a single icon to expand a long name.

Desktop icons, a clock and wallpaper for Smooth Shell on Windows. Part of [Smooth Shell](https://github.com/damian5602/smooth-shell).

Smooth stores desktop paths and standard shell icons in `%LOCALAPPDATA%\SmoothShell\desktop-icons-v1.bin` (up to 8 MiB). It uses the cache on launch and refreshes the icons in the background. Image and 3D model previews stay in memory.

Desktop icons and Windows context commands load in the background. If you open the menu before the commands are ready, they appear the next time you open it. The latest startup time from process launch to the primary desktop's first rendered frame is stored in `%LOCALAPPDATA%\SmoothShell\desktop-startup.log`.

Select one icon to expand its name. The grid fits each display and leaves room around the clock. Drop files onto an application or its shortcut to open them, onto a folder to copy them (Shift to move), or onto the Recycle Bin to confirm recycling. The bin icon reflects its contents. Right-click the background for **View**, **Sort by**, **New**, display and personalization settings, and **Show more options** for commands provided by Windows.

![Running demo desktop with the shared Glass clock](liquid-glass.png)

The clock uses the bar's live Glass renderer when available. It follows the desktop window and falls back to local shading when the bar stops. Icons sit directly on the wallpaper. Selecting one or more icons blurs the wallpaper behind them while keeping the icons and labels sharp. A single selection expands the full name.

Run `SmoothDesktop.exe --demo` for a window with sample icons. Only a managed session creates the bottom windows and reads the actual desktop folders. The primary display hosts the clock. Each display has an icon grid. Right-click for New folder, Refresh, Smooth Shell or the desktop directory. Right-click a display to choose its own wallpaper or return to the Windows image. The wallpaper and icon surface uses software rendering for reliability. The Glass clock stays on the shared renderer. The sample preview uses a gradient.

Single-click to select and double-click to open. Use **Ctrl** to toggle individual icons, **Shift** to select a range or drag a rectangle over several items. Drag the selection to rearrange icons or move them between displays. If a display is disconnected, its icons appear on the primary screen. Right-click the background to arrange icons by name or last modification date.

Drag files to an application or drop files from another application onto the desktop or a folder. Hold **Alt** while dragging within the grid to start a file transfer instead of rearranging icons. A drop into Smooth copies by default. Hold **Shift** and confirm to move files. Smooth keeps its own positions in `%LOCALAPPDATA%\SmoothShell\desktop-icons.json`. Moving icons on the grid leaves files in their original folders.

Right-click a file for **Cut**, **Copy**, **Rename**, **Share** and **Delete**. Rename requires one item. Share uses the Windows share command for files and falls back to the Windows menu if unavailable. **Shift + right-click** or **Show more options** opens the native menu. Desktop extensions depend on the apps installed on your PC.

Right-click the background and choose **My commands → Manage commands** to add a local executable and optional arguments. The menu also includes Windows Settings, display settings, personalization, screen snipping and shortcuts supplied by Windows. The file, background and Recycle Bin menus follow the desktop theme, including Glass.

Smooth menus expand from the pointer. Submenus grow from the parent row on either side of the screen. Turn off **Module animations** in **Smooth Shell → Personalization** to open them instantly. Clicking the desktop dismisses expanded bar islands. Clicking another app closes the desktop menu.

Drag a file onto the Recycle Bin to recycle it. Right-click the bin to toggle **Confirm drops into the Recycle Bin**. The Delete button still requests confirmation. Folder changes refresh the icon grid after a short delay, once any drag or open menu has finished. The demo uses temporary positions and disables file actions.

Choose **Smooth Shell → Personalization → Desktop** to follow the bar or use Light, Dark or Glass. The desktop and the demo window follow changes to this setting.

## Build and test

When using the combined installer with Explorer running, enable **Import Explorer icon positions**. Smooth places matching desktop files and shortcuts in nearby grid cells on the first sign-in. Names shared by multiple files are skipped. The previous layout is backed up as `desktop-icons.json.before-import.bak`. Later sessions use your latest arrangement.

Desktop icons show local photos, embedded 3MF previews and rendered binary or ASCII STL models. Large files, online placeholders and unsupported formats keep their standard icons.

Use Windows x64 and the .NET 10 SDK. Check out [smooth-shell](https://github.com/damian5602/smooth-shell) next to this repository. The shared Kit sources compile into this executable. There is no shared runtime DLL to replace.

```powershell
dotnet publish -c Release -o artifacts -p:DebugType=None
.\artifacts\SmoothDesktop.exe --self-test | Out-Null
if ($LASTEXITCODE) { throw 'Self-test failed' }
```

For independent updates, publish the executable as `SmoothDesktop.exe` on this repository's stable GitHub release. The tag must match the project version, for example `v0.1.1`. The manager verifies the GitHub asset digest and executable metadata. Building does not publish a release.

GPL-3.0. See [LICENSE](LICENSE).
