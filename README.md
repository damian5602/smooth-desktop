# Smooth Desktop

Desktop icons, a clock and wallpaper for Smooth Shell on Windows. Part of [Smooth Shell](https://github.com/damian5602/smooth-shell).

![Smooth Desktop with sample data](preview.png)

Run `SmoothDesktop.exe --demo` for a window with sample icons. Only a managed session creates the bottom windows and reads the actual desktop folders. The primary display hosts the clock and icons. Right-click for New folder, Refresh, Smooth Shell or the desktop directory. The desktop uses the same wallpaper image across displays. The sample preview uses a gradient.

This first version uses a fixed grid. It does not reproduce Explorer's shell extensions or saved icon positions.

Choose **Smooth Shell → Appearance → Desktop** to follow the bar or use Light, Dark or Glass. The desktop and the demo window follow changes to this setting.

## Build and test

Use Windows x64 and the .NET 10 SDK. Check out [smooth-shell](https://github.com/damian5602/smooth-shell) next to this repository. The shared Kit sources compile into this executable. There is no shared runtime DLL to replace.

```powershell
dotnet publish -c Release -o artifacts -p:DebugType=None
.\artifacts\SmoothDesktop.exe --self-test | Out-Null
if ($LASTEXITCODE) { throw 'Self-test failed' }
```

For independent updates, publish the executable as `SmoothDesktop.exe` on this repository's stable GitHub release. The tag must match the project version, for example `v0.1.0`. The manager verifies the GitHub asset digest and executable metadata. Building does not publish a release.

GPL-3.0. See [LICENSE](LICENSE).
