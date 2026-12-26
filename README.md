# Auto Clicker by Max

A small, portable auto clicker and macro tool for Windows. One `.exe` of about 1 MB, no installation, English and Vietnamese interface.

**[Download the latest version](https://github.com/tranthangminh/auto-clicker/releases/latest)** · [All versions](https://github.com/tranthangminh/auto-clicker/releases) · [Product page](https://tranthangminh.github.io/products/auto-clicker.html) · [Changelog](CHANGELOG.md)

![Asian Mode](https://tranthangminh.github.io/products/Windows%20Apps/Auto%20Clicker%20by%20Max%20-%20Asian%20Mode.png)

## Features

- **Free Mouse Mode:** clicks in the background without taking over your mouse.
- **Simple Mode:** click a list of points in order, or keep clicking wherever the cursor is.
- **Asian Mode:** build scripts from 14 kinds of steps, such as clicks, drag, key press, typing, color checks, image search and running another script.
- **Action Recorder:** press Record, work as usual, and the app turns what you do into steps.
- **Several scripts at once:** each tab runs on its own.
- **Overlay map:** see your points on the screen and drag them into place.
- **Target window:** tie a script to one window. If that window closes or is minimized, the script stops and tells you why.
- **Random jitter:** vary the position and the timing of every click.

## Install

1. Download the `.exe` from the [latest release](https://github.com/tranthangminh/auto-clicker/releases/latest).
2. Put it in a folder of its own and open it. Settings are saved next to it.

The app is not code signed, so Windows SmartScreen may show "Unknown Publisher". Choose **More info > Run anyway** to open it. Each release lists the SHA-256 of its file so you can check your download.

## Hotkeys

| Key | What it does |
| :--- | :--- |
| `Space` | Add the current mouse position as a point or step, while the app window is active |
| `F6` | Start or stop the open tab, from any window |
| `F7` | Stop every running script |

## Requirements

- Windows 10 or 11
- .NET Framework 4.x, already included in Windows 10 and 11

If clicks do not reach a game or app, turn off **Free Mouse Mode**. If the target app runs as administrator, run Auto Clicker as administrator too.

## Your data

Settings and scripts stay on your computer, in the `AutoClicker-Save&Load` folder next to the `.exe`. The app only goes online to check for a new version, at most once a day or when you ask.

## Build from source

Run `build.bat`. It uses the C# compiler that comes with Windows, so there is nothing else to install. Tests are described in [tests/README.md](tests/README.md).

Where things are in `src_Auto Clicker by Max`:

| Place | What is in it |
| :--- | :--- |
| Top level | The app frame and everything both modes share. The file name tells the group: `Core_`, `Feature_`, `Storage_`, `UI_` |
| `Simple/`, `Advanced/` | Code used by Simple Mode or Asian Mode only |
| `SpecialApps/` | Background clicking for browsers, emulators, File Explorer and others |
| `Common/` | Window frame, controls, theme and info pages shared with Book Forge by Max |
| `Localization/` | English and Vietnamese texts |

## Author

Made by [Trần Thắng Minh](https://tranthangminh.github.io).
