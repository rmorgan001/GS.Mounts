# GreenSwamp Mounts

**One ASCOM telescope server for up to six mounts, each with its own settings and its own web pages.**

[![build](https://github.com/rmorgan001/GS.Mounts/actions/workflows/build.yml/badge.svg)](https://github.com/rmorgan001/GS.Mounts/actions/workflows/build.yml)
[![Release](https://img.shields.io/github/v/release/rmorgan001/GS.Mounts?include_prereleases&label=pre-release)](https://github.com/rmorgan001/GS.Mounts/releases)
[![Licence: GPL v3+](https://img.shields.io/badge/licence-GPL%20v3%2B-blue.svg)](LICENSE)

GreenSwamp Mounts runs quietly in the Windows notification area. Your planetarium, imaging and guiding programs
connect to it through ASCOM, your scripts drive it through the mount API, and you control everything from a
desktop window or any browser on the same computer.

> [!WARNING]
> **Early development: simulator only.** The Sky-Watcher driver is written and tested against a stand-in
> controller, and the Celestron driver project is empty. Nothing has run on a real mount yet, and the installer has
> not been tried by hand. See [open items](docs/OPEN-ITEMS.md) for what is not done or not verified.

## Contents

- [Features](#features)
- [Getting started](#getting-started)
- [Using the server](#using-the-server)
- [Scripting](#scripting)
- [For developers](#for-developers)
- [Documentation](#documentation)
- [Licence](#licence)

## Features

- **Up to six mounts at once**, each with its own settings, observing site and pages
- **ASCOM over COM** for planetarium, imaging and guiding software
- **A mount API** for your own scripts, in VBScript or any COM-capable language
- **Web pages for everything**, shown in a native desktop window or your favourite browser
- **A built-in simulator**, so you can try every feature without a telescope
- **Five languages**: English, German, French, Italian and Chinese
- **Import from GSServer** to bring over your existing settings

## Getting started

### 1. Check the requirements

- 64-bit Windows 10 or later
- [ASCOM Platform](https://ascom-standards.org) 7 or later, for ASCOM clients
- The [WebView2 runtime](https://developer.microsoft.com/microsoft-edge/webview2/) for the desktop window. It comes
  with Windows 11 and current Windows 10. Without it, use **Open in browser** from the tray instead.

### 2. Install

Download the setup program from the [Releases page](https://github.com/rmorgan001/GS.Mounts/releases) and run it.
Releases are pre-releases for now. To build from source instead, see [For developers](#for-developers).

### 3. Try a mount

1. Start **GreenSwamp Mounts**. Its icon appears in the notification area.
2. Right-click the icon and choose **Open Desktop** (or **Open in browser**).
3. Open a mount's setup page and choose the **simulator**.
4. Connect from your ASCOM software, or move the mount from its page.

## Using the server

The server has no window of its own. Its pages open in two ways, both from the tray icon menu:

| Menu item | Opens |
|---|---|
| **Open Desktop** | A native window that shows the pages |
| **Open in browser** | Your default browser, or another installed browser |

You can also browse to <http://localhost:5050> (the default port). The pages are served to this computer only.

### The desktop window

- Only one desktop window opens. Starting another brings the first to the front.
- It remembers its size and position, and takes its title-bar colours from the page theme.
- Reload it with **F5**, **Ctrl+R** or the title-bar icon menu.
- Start it on its own with `GS.Mounts.Desktop.exe [address]` (default `http://localhost:5050`).
- Its log is `%LocalAppData%\GreenSwampMounts\desktop.log`.

### Tray Options

The **Tray Options** section of the server page sets:

- what opens **On startup** and **On first connect** to a mount: the desktop window, a browser or nothing (nothing
  opens if the desktop window is already open)
- whether the server starts with Windows

### Where your data lives

| Data | Location |
|---|---|
| Settings and observing sites | `%ProgramData%\GreenSwampMounts` |
| Logs | `GS.Mounts` in your Documents folder |

Only one copy of the server can run at a time.

### Languages

The pages, tray menu, spoken messages and help are in English, German, French, Italian and Chinese. Server error
messages and log entries are in English only.

### Command line

| Argument | Effect |
|---|---|
| `/register`, `/unregister` | Add or remove the machine-wide COM and ASCOM registration (asks for elevation) |
| `/registeruser`, `/unregisteruser` | The same for the current user only, without elevation, for testing |
| `/unprofile` | With `/unregister`, remove the ASCOM Profile entries too |
| `/simulate-all` | Run every configured mount on the simulator and save no settings |
| `/datadir <folder>` | Use the data in another folder, such as a copy sent for support. Give the full path of an existing folder; logs go to `Logs` inside it |
| `/noopen` | Open nothing at startup. The Windows sign-in start uses `/atlogin`, which does the same |
| `/en`, `/de`, `/fr`, `/it`, `/zh` | Use this language for this run |

## Scripting

[`samples/scripts/MountApi.vbs`](samples/scripts/MountApi.vbs) connects to a simulated mount through the mount API,
reads its position and moves one axis. The server must be registered.

> [!TIP]
> A new mount is set to **ASCOM only**, which lets a script read it but not move it. Change **Control** on the
> mount's setup page before running a script that moves the mount.

## For developers

### Build requirements

- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) (see `global.json`)
- For the installer only: [Inno Setup 6](https://jrsoftware.org/isinfo.php)

### Build, test and run

From the repository root:

```powershell
dotnet build GS.Mounts.sln
dotnet test GS.Mounts.sln
dotnet run --project src/GS.Mounts.LocalServer
```

Warnings are treated as errors. A Debug build copies the desktop window beside the server, so **Open Desktop** works
from `dotnet run` too.

### Build the installer

```powershell
dotnet publish src/GS.Mounts.LocalServer -c Release -o out/server
dotnet publish src/GS.Mounts.Desktop -c Release -o out/server
& "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe" installer\GreenSwampMountsSetup.iss
```

The setup program is written to `out\installer`. Pushing a version tag such as `v0.2.0` makes CI build that version
and publish it as a GitHub pre-release with the installer attached.

### End-to-end checks

These scripts need PowerShell 7 and a Release build. Each registers the server, changes data on this computer and
removes what it added. Read the notes at the top of a script before running it.

| Script | Checks | Also needs |
|---|---|---|
| `tests/Test-Com.ps1` | COM hosting from 64-bit and 32-bit clients, and the mount API from VBScript | ASCOM Platform |
| `tests/Test-Conform.ps1` | ASCOM conformance of a simulated mount | ASCOM Platform, Conform Universal |
| `tests/Test-Harness.ps1` | A simulated mount, with motion | ASCOM Platform, a clone of GS.TestHarness beside this repository |

### Project layout

| Project (under `src`) | Contents |
|---|---|
| `GS.Mounts.Core` | Domain model, pointing, tracking and slewing |
| `GS.Mounts.Abstractions` | Interfaces between the layers, and settings types |
| `GS.Mounts.Infrastructure` | Settings, logging, alerts, GPS and support files |
| `GS.Mounts.Drivers.*` | Mount drivers: Simulator and Sky-Watcher; the Celestron project is empty |
| `GS.Mounts.Api.Contracts` | Mount API interfaces (.NET Standard 2.0) |
| `GS.Mounts.LocalServer` | The server: COM, mount sessions, tray icon and web host |
| `GS.Mounts.WebUI` | The web pages |
| `GS.Mounts.Desktop` | The native window that shows the web pages (Avalonia) |
| `GS.Mounts.Localization` | Translated text |

Tests are in `tests`. `SolutionLayoutTests` holds the references between projects to the rules of the build
specification.

## Documentation

- [Open items](docs/OPEN-ITEMS.md): what is not done or not verified
- [Progress](docs/PROGRESS.md): detailed history and decisions
- [Threading and ownership rules](docs/ADR-001-threading.md): read before changing mount, COM or UI code
- Specifications: [settings](docs/specs/settings.md), [observing sites](docs/specs/sites.md),
  [import from GSServer](docs/specs/gsserver-import.md)

## Licence

Copyright © 2019–2026 Rob Morgan. Licensed under the
[GNU General Public License](LICENSE), version 3 or later.
