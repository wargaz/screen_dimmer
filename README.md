# screen_dimmer

Dims and tints the screen on Windows. Made by Claude Code.

A small tray app (it lives next to wifi and volume). Click the icon and a panel with two sliders pops up:

- **Brightness** – one slider that continues where Windows stops. From 100% to 0% it is the normal Windows brightness (the same one the Fn keys change). Below 0%, down to −80%, the picture is darkened further with a color filter.
- **Red tint** – from neutral, through warm orange, to fully red.

There is no schedule. The values stay where you put them.

## Install

1. Download `ScreenDimmer.exe` from [Releases](https://github.com/wargaz/screen_dimmer/releases/latest).
2. Put it in a folder of its own, not in Downloads. It starts with Windows from wherever it is.
3. Start it. The exe is not code signed, so Windows SmartScreen may warn. Click "More info" and then "Run anyway". To check the file first, compare `Get-FileHash ScreenDimmer.exe` with the SHA-256 on the release page.

**Update:** right click the tray icon and choose Exit, replace the exe and start it again. Your settings are kept.

**Uninstall:** turn off "Start with Windows" in the panel, exit, and delete the exe. The settings are in the registry under `HKCU\Software\ScreenDimmer`.

## How it works

It uses the Windows Magnification API (`MagSetFullscreenColorEffect`), which applies a color matrix to the whole screen. Brightness and tint are combined into one diagonal matrix, so the colors are really filtered instead of covered by a semi-transparent overlay.

## Features

- Tray icon, left click opens the panel, right click opens a menu
- Starts with Windows (can be turned off in the panel)
- **Ctrl+Alt+End** resets the screen if it gets too dark: no filter, and Windows brightness at 50% or more
- Brightens smoothly on reset and exit instead of in one step
- **Ctrl+Alt+PageDown** and **Ctrl+Alt+PageUp** make the screen darker or brighter in steps of 5, also below 0%. Hold to repeat
- Remembers the settings and reapplies them after sleep, unlock and display changes
- Follows the Windows light/dark theme and accent color

## Build

No install needed. It uses the C# compiler that ships with Windows (.NET Framework 4.8):

```powershell
powershell -ExecutionPolicy Bypass -File build.ps1
```

The result is `bin\ScreenDimmer.exe`. `test.ps1` runs the tests the same way.

## Limitations

- Does not work while Windows Magnifier is running.
- Does not apply to the UAC prompt (secure desktop).
- Windows can only control the brightness of built-in screens. On a computer without one, the slider is only the color filter, from 100% to 20%.
- Changes the mouse pointer trails setting while the screen is dimmed or tinted, so the pointer gets dimmed too. No trail is drawn. The setting is put back when you exit and is never saved.

## License

[CC0 1.0](LICENSE): public domain, do whatever you want with it.
