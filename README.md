<div align="center">

# GreenSwamp Mounts

**Keep and run up to six separate telescope profiles from one friendly app: set one up in minutes, then control it from your desk, a browser or your phone.**

[![build](https://github.com/rmorgan001/GS.Mounts/actions/workflows/build.yml/badge.svg)](https://github.com/rmorgan001/GS.Mounts/actions/workflows/build.yml)
[![Release](https://img.shields.io/github/v/release/rmorgan001/GS.Mounts?include_prereleases&label=download)](https://github.com/rmorgan001/GS.Mounts/releases)
[![Licence: GPL v3+](https://img.shields.io/badge/licence-GPL%20v3%2B-blue.svg)](LICENSE)

[Download](https://github.com/rmorgan001/GS.Mounts/releases) ·
[Website](https://greenswamp.org) ·
[Getting started](#getting-started) ·
[Features](#features) ·
[Questions](#questions) ·
[Support the project](#support-the-project)

![A mount connected to the simulator, with actions, hand control, gauges and a live 3D model](docs/images/mount-dark.png)

</div>

## What is it?

GreenSwamp Mounts is an ASCOM telescope server for Windows. It sits quietly in the notification area, near the
clock, and connects your telescope mounts to the software you already use for planetarium charts, imaging and
guiding.

You control everything from clear, modern pages: in their own desktop window or in any browser on the same computer,
and a simple hand control on your phone when you would rather stand beside the telescope. A built-in **simulator**
means you can explore every button without a telescope, so try it on a cloudy night.

New here? A **Setup wizard** walks you through a mount in five steps, and a **Quick start guide** button on the
Overview page lists the first steps. GreenSwamp Mounts is part of the [GreenSwamp](https://greenswamp.org) family of
astronomy tools, and it can bring over your settings from [GSServer](https://github.com/rmorgan001/GSServer).

## Features

**Made for observing**

- **Live 3D model** of your mount that moves as the real one does
- **Gauges** for each axis, altitude and azimuth, and charts you can pop out into windows of their own
- **Hand control** with a choice of rates, guide pulses and **gamepad** support
- **Hand control on your phone**: scan a code, open a big-button page over a secure connection, and move, park or
  stop the mount from beside the telescope. Each mount has its own switch, and an access code keeps others out
- **Phone alerts**: be told when a limit is hit, a link is lost, a park is done or the voltage drops
- **Spoken messages and beeps**, so you can keep your eyes on the sky
- **Night theme** in deep red to protect your dark-adapted vision, plus Day, Dark, Dusk and your own Custom theme
- **Bigger or smaller text** at the click of A+ and A−, and an **On top** option to keep the window in view

**Made for your setup**

- **Up to six telescope profiles at once**, each with its own settings and observing site
- **Setup wizard**: five steps from a blank slot to a mount ready to connect, and a **Quick start guide** that stays
  open in a window of its own
- **Works with your ASCOM software**: planetarium, imaging and guiding programs connect as usual
- **Observing sites** you can save and share between mounts, typed in or read from a GPS
- **Park, home, limits and tracking rates** set for each mount, with guide rates and periodic error correction (PEC)
- **Mount health and a client watchdog** that notice when something is wrong, and **Notices** that tell you in plain
  words
- **Import from GSServer**, so you can bring over the settings you already have
- **A mount API** for your own scripts
- **Five languages**: English, German, French, Italian and Chinese
- **Help built in**: the **?** button opens the help pages in their own tab

**Looking after itself**

- **Update check**: once a day it asks GitHub whether a newer release is out and tells you on the Overview page. It
  never downloads or installs anything, and you can turn it off or skip a version
- **Support package**: one button gathers the settings and recent logs, never your access code, to send when you
  ask for help
- **A signed installer**, so Windows can tell who made it

## See it in action

<table>
  <tr>
    <td width="50%"><img src="docs/images/mount-night.png" alt="The mount page in the red Night theme"></td>
    <td width="50%"><img src="docs/images/mount-day.png" alt="The mount page in the light Day theme"></td>
  </tr>
  <tr>
    <td align="center"><b>Night theme</b>: easy on your night vision</td>
    <td align="center"><b>Day theme</b>: for setting up in daylight</td>
  </tr>
</table>

![The Overview page, showing the health and clients of all six telescope profiles](docs/images/overview.png)
<p align="center"><b>Overview</b>: all your mounts, their health and their connected programs on one page, with the
setup wizard, update check, support package, website and quick start guide one click away</p>

<p align="center"><img src="docs/images/hand-control-phone.png" width="260" alt="The hand control on a phone, with big direction buttons, four rate buttons, Park, Tracking and Stop"></p>
<p align="center"><b>Hand control on your phone</b>: big buttons you can use in the dark, with a Stop that is always in reach</p>

## Getting started

### 1. What you need

- A 64-bit Windows 10 or 11 PC
- The free [ASCOM Platform](https://ascom-standards.org) 7 or later, so your astronomy programs can connect
- The [WebView2 runtime](https://developer.microsoft.com/microsoft-edge/webview2/) for the desktop window. It's
  already part of Windows 11 and current Windows 10. If it's missing, use **Open in browser** instead.

### 2. Install

Download the setup program from the [Releases page](https://github.com/rmorgan001/GS.Mounts/releases) and run it.

### 3. Take it for a spin

1. Start **GreenSwamp Mounts**. Its icon appears in the notification area, near the clock.
2. Right-click the icon and choose **Open Desktop**, or **Open in browser** if you prefer.
3. Open **GS Mount 1**, go to its **Setup** tab and choose the **Simulator**.
4. Press **Connect**, and watch the 3D model as you move the mount with the hand control.
5. When you're ready, connect your planetarium or imaging program to **GS Mount 1** through ASCOM.

Prefer to be guided? On the **Overview** page, press **Setup wizard** to set up a real mount, or **Quick start guide**
for the first steps in a window that stays open while you work.

## Everyday use

### Opening the pages

The server has no window of its own. Right-click the tray icon to open its pages:

| Menu item | What it opens |
|---|---|
| **Open Desktop** | The pages in their own app window |
| **Open in browser** | The pages in your default browser, or another one you choose |

You can also browse to <http://localhost:5050>. The full pages are only available on this computer. Other devices on
your network can reach only the phone hand control, and only for mounts where you switch **Phone access** on.

### The desktop window

- It remembers its size and position between sessions.
- Only one opens at a time. Starting another brings the first to the front.
- Press **F5** or **Ctrl+R** to reload it.
- Closing it leaves the server running. Closing the server closes it too, except when the server restarts.

### Choosing what opens

In **Tray Options** on the server page you can choose:

- what opens **On startup**, and **On first connect** to a mount: the desktop window, a browser, or nothing
- whether GreenSwamp Mounts **starts with Windows**

### Updates

Once a day, 30 seconds after the program starts, GreenSwamp Mounts asks GitHub whether a newer release is out. If
there is one, **Update available** appears on the Overview page, with the release notes and a link to its page. You
download and run the installer yourself: park and disconnect your mounts first. In **Server Settings**, under
**Updates**, you can turn the daily check off, include pre-releases, or clear a version you skipped. It sends no
personal information and never checks while you run a developer build.

### Where your data is kept

| What | Where |
|---|---|
| Settings and observing sites | `%ProgramData%\GreenSwampMounts` |
| Logs | The `GS.Mounts` folder in your Documents |
| Desktop window log | `%LocalAppData%\GreenSwampMounts\desktop.log` |

## Questions

**Which mounts does it support?**
The built-in simulator, and Sky-Watcher mounts. A Sky-Watcher EQ6 Pro connected by USB has passed the ASCOM
conformance checker (ConformU) and GS.TestHarness, and Cartes du Ciel controls it. Testing under the night sky comes
next. Celestron support is planned. See [open items](docs/OPEN-ITEMS.md) for the latest.

**Can I control a mount from my phone?**
Yes. On a mount's Setup tab, switch **Phone access** on and scan the code with your phone. The phone page is the only
part of the server that other devices on your network can reach, and it needs the access code you set in Server
Settings.

**Can I use it without a telescope?**
Yes. Choose the **Simulator** on a mount's Setup tab, and everything works as it would with a real mount.

**My script can read the mount but can't move it. Why?**
New mounts are set to **ASCOM only**, which lets scripts read the mount but not move it. Change **Control** on the
mount's Setup tab.

**Can I run two copies?**
No, only one copy runs at a time. It already handles up to six telescope profiles.

**Why are some messages in English when I chose another language?**
The pages, tray menu, spoken messages and help are translated. Server error messages and log entries are in English
only.

**Someone asked me for my settings to help with a problem. How do I send them?**
Zip up the `%ProgramData%\GreenSwampMounts` folder. They can open it with the `/datadir` option (see
[Command line](#command-line)).

## Scripting

[`samples/scripts/MountApi.vbs`](samples/scripts/MountApi.vbs) is a short example that connects to a simulated mount,
reads its position and moves one axis. The server must be registered, and the mount's **Control** setting must allow
it to move (see [Questions](#questions)).

## Command line

Most people never need these. They are handy for testing and support.

| Argument | What it does |
|---|---|
| `/register`, `/unregister` | Add or remove the machine-wide COM and ASCOM registration (asks for elevation) |
| `/registeruser`, `/unregisteruser` | The same for the current user only, without elevation, for testing |
| `/unprofile` | With `/unregister`, remove the ASCOM Profile entries too |
| `/simulate-all` | Run every configured mount on the simulator and save no settings |
| `/datadir <folder>` | Use the data in another folder, such as a copy sent for support. Give the full path of an existing folder; logs go to `Logs` inside it |
| `/noopen` | Open nothing at startup. The Windows sign-in start uses `/atlogin`, which does the same |
| `/en`, `/de`, `/fr`, `/it`, `/zh` | Use this language for this run |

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
from `dotnet run` too. The window can also be started alone: `GS.Mounts.Desktop.exe [address]` (default
`http://localhost:5050`).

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

### Documentation

- [Open items](docs/OPEN-ITEMS.md): what is not done or not verified
- [Progress](docs/PROGRESS.md): detailed history and decisions
- [Threading and ownership rules](docs/ADR-001-threading.md): read before changing mount, COM or UI code
- Specifications: [settings](docs/specs/settings.md), [observing sites](docs/specs/sites.md),
  [import from GSServer](docs/specs/gsserver-import.md)

## Support the project

GreenSwamp Mounts is free and open source. If it helps you under the stars, you can support its development on
[GoFundMe](https://www.gofundme.com/f/green-swamp-server). Bug reports and ideas are welcome in
[Issues](https://github.com/rmorgan001/GS.Mounts/issues).

More about the family of GreenSwamp astronomy tools is at **[greenswamp.org](https://greenswamp.org)**.

## Licence

Copyright © 2019–2026 Rob Morgan. Licensed under the [GNU General Public License](LICENSE), version 3 or later.
