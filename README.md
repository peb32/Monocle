<div align="center">

<img src="src/Assets/icon.png" width="112" alt="Monocle logo">

# Monocle

**Capture, annotate and share screenshots on Windows and macOS.**

![Windows](https://img.shields.io/badge/Windows-1D63A0)
![macOS](https://img.shields.io/badge/macOS-14%2B-1D63A0)
![.NET 10](https://img.shields.io/badge/.NET-10-6A4C9C)
[![License: MIT](https://img.shields.io/badge/License-MIT-2E8B57)](LICENSE)

<img src="docs/screenshot.png" width="860" alt="Monocle with an annotated screenshot: numbered markers, an arrow, a text label and a pixelated email address">

</div>

## Features

- **Five capture modes:** all monitors, current monitor, active window, window under the cursor, or an area
- **Edit on the screen:** drag out an area or click a window, and draw on it right there, without opening a window
- **Annotations:** pen, highlighter, line, arrow, rectangle, ellipse, pixelate, text and numbered markers. Move or delete any of them later
- **Always ready:** waits in the tray or menu bar for a shortcut, and you choose the keys
- **Saves by itself:** every screenshot goes to your screenshots folder, and areas are also copied to the clipboard
- **Update check:** optional, asks GitHub for a newer version when Monocle starts
- **Scriptable:** every capture mode works from the command line

## Install

Installers are on the **Releases** page of the GitHub mirror.

### Windows

Run the setup file. It installs for your user only and needs no admin rights.

> [!NOTE]
> The installer is not signed, so SmartScreen may warn. Choose **More info**, then **Run anyway**.

### macOS

Open the `.dmg` and drag Monocle to Applications. Pick `arm64` for Apple silicon or `x64` for Intel.

1. The app is not notarized. After the first blocked launch, go to **System Settings > Privacy & Security** and choose **Open Anyway**.
2. Allow **Screen Recording** when asked, then restart Monocle. You may have to allow it again after an update.
3. To start it automatically, turn on **Start at login** in Monocle's settings.

## Shortcuts

| Action | Windows and macOS |
|:--|:--|
| Select an area | <kbd>Ctrl</kbd> <kbd>Shift</kbd> <kbd>S</kbd> |
| Capture the current monitor | <kbd>Ctrl</kbd> <kbd>Shift</kbd> <kbd>1</kbd> |
| Capture the active window | <kbd>Ctrl</kbd> <kbd>Shift</kbd> <kbd>2</kbd> |
| Capture all monitors | <kbd>Ctrl</kbd> <kbd>Shift</kbd> <kbd>3</kbd> |
| Capture the window under the cursor | Off |

**Areas** are edited on the screen. **Done** saves and copies the result, <kbd>Esc</kbd> throws it away.

**Everything else** is saved at once and opens in Monocle. What you draw there is written to the same file when you leave the window. Use **Save as** to keep a separate copy.

Files go to `Pictures/Monocle` unless you pick another folder.

Change any of them, or turn them off, in **Settings**: open it from the tray menu or the button in the top right corner. The save folder and capture options are there too.

> [!NOTE]
> To use <kbd>Print</kbd> by itself on Windows 11, first turn off **Use the Print screen key to open screen capture** in **Settings > Bluetooth & devices > Keyboard** (on older versions, **Settings > Accessibility > Keyboard**). Otherwise it opens Snipping Tool.

<details>
<summary><b>Keys while selecting an area</b></summary>

| Key | Action |
|:--|:--|
| <kbd>Enter</kbd> | Done: save and copy |
| <kbd>Esc</kbd> | Cancel |
| Arrows | Move the selection |
| <kbd>Alt</kbd> + arrows | Resize the selection |
| <kbd>Shift</kbd> + arrows | Move by 1 pixel |
| <kbd>Ctrl</kbd> <kbd>Z</kbd> / <kbd>Ctrl</kbd> <kbd>Shift</kbd> <kbd>Z</kbd> | Undo / redo (<kbd>⌘</kbd> on macOS) |
| Right-click | Clear the selection, then cancel |

Click a window to select it, or drag out an area. Drag an edge to resize. Drag outside the selection to start a new one.

With the move tool, drag a drawing to move it. <kbd>Delete</kbd> removes the selected one.

</details>

## Command line

```sh
Monocle --region                                 # select an area, then open it
Monocle --background --fullscreen -o shot.png    # capture to a file and exit
Monocle --background --activewindow --copy-image # copy the active window
Monocle --help                                   # all options
```

On macOS the program is at `/Applications/Monocle.app/Contents/MacOS/Monocle`.

## Build

Needs the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```sh
dotnet run --project src      # run
dotnet run --project tests    # test
```

| Installer | Command | Needs |
|:--|:--|:--|
| Windows | see the top of `installer/windows.nsi` | [NSIS](https://nsis.sourceforge.io) |
| macOS | `bash installer/macos.sh 0.2.0 arm64` | a Mac |

Pushing a tag such as `v0.2.0` builds all installers on GitHub Actions and publishes a release there.

## Credits

Inspired by [KDE Spectacle](https://apps.kde.org/spectacle/), written from scratch. Not affiliated with or endorsed by KDE. Built with [Avalonia](https://avaloniaui.net) and [SkiaSharp](https://github.com/mono/SkiaSharp).

## License

[MIT](LICENSE). Bundled components: [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt).
