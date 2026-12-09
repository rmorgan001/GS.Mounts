# GreenSwamp Mounts

An ASCOM telescope server for Windows that serves up to six mounts, each with its own settings and its own web
pages. It sits in the notification area, serves ASCOM clients over COM, offers scripts a mount API, and shows its
user interface in a browser.

> [!WARNING]
> **Early development: simulator only.** The Sky-Watcher driver is written and tested against a stand-in controller,
> and the Celestron driver project is empty. Nothing has run on a real mount. The installer has not been run by hand;
> CI builds, installs and uninstalls it. See [open items](docs/OPEN-ITEMS.md).

## Requirements

- 64-bit Windows 10 or later
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) (see `global.json`)
- [ASCOM Platform](https://ascom-standards.org) 7 or later, for ASCOM clients
- The [WebView2 runtime](https://developer.microsoft.com/microsoft-edge/webview2/) (part of Microsoft Edge), for the
  desktop window. It comes with Windows 11 and current Windows 10; without it, use **Open in browser** from the tray
- For the installer only: [Inno Setup 6](https://jrsoftware.org/isinfo.php)

## Build and test

From the repository root:

```powershell
dotnet build GS.Mounts.sln
dotnet test GS.Mounts.sln
```

Warnings are treated as errors.

## Run

```powershell
dotnet run --project src/GS.Mounts.LocalServer
```

The server itself has no window. Its pages open in the desktop window (`GS.Mounts.Desktop`, a native window that
shows the web pages), which the tray icon's **Open Desktop** item starts. **Open in browser** in the same menu uses
your default or another installed browser, and you can also browse to <http://localhost:5050> (the default port).
The pages are served to this computer only. To try a mount, open its setup page and choose the simulator.

A Debug build copies the desktop window beside the server, so the tray item works from `dotnet run` too. The window
can also be started alone: `GS.Mounts.Desktop.exe [address]` (default `http://localhost:5050`). Only one desktop
window opens; starting another brings the first forward. It remembers its size and place, takes its title-bar
colours from the page theme, and reloads from the title-bar icon menu, **F5** or **Ctrl+R**. Its log is
`%LocalAppData%\GreenSwampMounts\desktop.log`.

The **Tray Options** section of the server page sets what opens **On startup** and **On first connect** to a mount
(desktop window, browser or nothing; nothing opens if the desktop window is already open) and whether the server
starts with Windows.

| Data | Location |
|---|---|
| Settings and observing sites | `%ProgramData%\GreenSwampMounts` |
| Logs | `GS.Mounts` in your Documents folder |

Only one copy of the server can run at a time.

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

The pages, tray menu, spoken messages and help are in English, German, French, Italian and Chinese. Server error
messages and log entries are in English only.

## Scripting

[`samples/scripts/MountApi.vbs`](samples/scripts/MountApi.vbs) connects to a simulated mount through the mount API,
reads its position and moves one axis. The server must be registered. A new mount is set to **ASCOM only**, which
lets a script read it but not move it; change **Control** on the mount's setup page first.

## Installer

```powershell
dotnet publish src/GS.Mounts.LocalServer -c Release -o out/server
dotnet publish src/GS.Mounts.Desktop -c Release -o out/server
& "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe" installer\GreenSwampMountsSetup.iss
```

The setup program is written to `out\installer`.

## End-to-end checks

These scripts need PowerShell 7 and a Release build. Each registers the server, changes data on this computer and
removes what it added. Read the notes at the top of a script before running it.

| Script | Checks | Also needs |
|---|---|---|
| `tests/Test-Com.ps1` | COM hosting from 64-bit and 32-bit clients, and the mount API from VBScript | ASCOM Platform |
| `tests/Test-Conform.ps1` | ASCOM conformance of a simulated mount | ASCOM Platform, Conform Universal |
| `tests/Test-Harness.ps1` | A simulated mount, with motion | ASCOM Platform, a clone of GS.TestHarness beside this repository |

## Layout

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
