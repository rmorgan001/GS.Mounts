# GreenSwampMounts progress

Spec: "GreenSwampMounts – Build Specification". Status date: 2026-11-27.

## Section 18 checklist

### 18.1 Phase 1a
- [x] 1. COM spike — closed 2026-11-27; the CI activation check moves to step 8 (see below)
- [ ] 2. Solution skeleton — **built, awaiting review**; the CI workflow has never run (no remote)
- [ ] 3. Core + Abstractions
- [ ] 4. Infrastructure
- [ ] 5. Simulator
- [ ] 6. LocalServer
- [ ] 7. WebUI
- [ ] 8. Installer + CI with Conform, including COM activation with no interactive logon

### 18.2 Milestone 1
- [ ] Not started

### 18.3 Phase 1b, 18.4 Phase 2
- [ ] Not started

## Step 2: solution skeleton

- 10 source and 3 test projects (section 4). `SolutionLayoutTests` fails the build if references or
  publish settings drift from the spec.
- Added beyond the spec: `global.json` (builds with the .NET 10 SDK although SDK 11 is installed),
  `.editorconfig` (file-scoped namespaces), `LICENSE` (GPL v3, copied from GSServer).
- Not yet created: `installer/GreenSwampMountsSetup.iss` (step 8) and `Com/ComIds.cs` (step 6). Take the
  GUIDs from `spike/com` or generate new ones before the first release.
- `Infrastructure.Tests` and `Drivers.Tests` have no tests yet.

## COM spike results

The spike code, including every `spike/` script named below, is on branch `spike/com`.

Machine: Windows 11, .NET 10.0.15 (self-contained publish), ASCOM Platform 7.1, ConformU 4.6.0-rc.1.
Registration used: per-user (`/registeruser`, HKCU, not elevated), then machine-wide (`/register`, HKLM,
elevated). Both were removed afterwards.

| Item | Result | Evidence |
| --- | --- | --- |
| Create by ProgID, 64-bit and 32-bit clients | Pass (per-user and machine-wide) | `spike/latebound.vbs` under both `cscript.exe` |
| IDispatch late binding without a type library | Pass with fix B | See problem 1 |
| Calls on MTA threads; blocked slot does not stall another | Pass | Slot 2 answered in 1 ms while slot 1 blocked 5 s |
| Object counting, GC timer, ExitIf | Pass | Server exited 5–10 s after last release; also after a 55 s Conform session |
| ASCOM Profile registration from .NET 10 | Pass | Late-bound `ASCOM.Utilities.Profile`, not elevated |
| Conform can connect | Pass through a settings file | See problem 2 |
| One process for elevated + non-elevated clients (`RunAs = Interactive User`) | Pass, whichever client starts it; the server runs non-elevated | `spike/Test-Elevated.ps1` |
| HKLM registration and removal (`/register`, `/unregister /unprofile`) | Pass: self-elevates, writes both registry views, leaves no keys or Profile entries | Registry checked |
| Activation on a CI runner with no interactive logon | **Not tested** | Needs a runner |

Conform result with fix A or B: 0 errors, 2 issues. `SiderealTime` and `DestinationSideOfPier` come from the spike's fixed values and stubs.

Packages (spec section 3 question): `ASCOM.DeviceInterfaces` 7.1.2 and `ASCOM.Exception.Library` 7.1.2,
both `netstandard2.0`. `ITelescopeV4`, `StateValue` and the ASCOM exceptions work from .NET 10.

## Problem 1: `SupportedActions` did not reach clients (resolved: B)

Decision (2026-11-27): option B. It is now the only implementation (`Com/ActionList.cs`); option A and
the build switch were removed.

`ITelescopeV4.SupportedActions` returns `System.Collections.ArrayList`, which .NET 10 does not expose
to COM. A `[ComVisible]` subclass of `ArrayList` alone did not help. Two fixes were built and tested.

- **A. Own declaration of `ITelescopeV4`** (generated copy, same IID and member order), returning a
  COM-visible list.
- **B. Platform interface kept.** An `ArrayList` subclass implements `ICustomQueryInterface` and answers
  the IDispatch query with a COM-visible list.

Results for `SupportedActions` unless stated (`spike/Test-Clients.ps1`):

| Client | No fix | A | B |
| --- | --- | --- | --- |
| VBScript, 64-bit and 32-bit | Fail | Pass | Pass |
| .NET Framework `DriverAccess`, x64 and x86 | Pass | Pass | Pass |
| .NET 10 `ASCOM.Com` 3.1.0 (NINA 3.3's library) | Fail | Pass | Pass |
| PowerShell 7 | Fail | Fail, and `Name` and `Action` fail too | Pass |
| .NET Framework early-bound cast to `ITelescopeV4`, x64 and x86 | Fail | Fail | Fail |
| Conform Universal | 1 member failing | No `SupportedActions` issue | No `SupportedActions` issue |
| `spike/Test-Spike.ps1` | `SupportedActions` only | Blocking test fails: "Type library is not registered" | All pass |

**Why B:** it passes everything A passes, plus PowerShell, with far less code. Its risk:
the object returned for IDispatch is not the same COM identity as the list. No tested client was affected.

Known gap: a .NET Framework client that casts directly to `ITelescopeV4` gets
"Return argument has an invalid type". `DriverAccess` works. NINA the application was not run.
Whether GSServer passes this early-bound test was not checked.

## Problem 2: Conform's command line rejects numbered ProgIDs (resolved)

Decision (2026-11-27): ProgIDs are `ASCOM.GS.Mounts.Telescope1` to `...Telescope6`.
`conformu conformance <ProgID>` rejects them as invalid, because they end in a number.
`conformu conformance-settings` accepts them: use `spike/Test-Conform.ps1` with
`spike/conform.settings.json`. CI must read `ErrorCount` from the results file, because the exit code
also counts issues. The spike implements slots 1 and 2.

## Notes
- The server often stays running after `spike/Test-Clients.ps1`. Once it was left alone it exited after
  about 6 minutes, when its last object was released; the other times it was stopped by hand. The likely
  cause is COM cleaning up after a client that ended without releasing the driver. Not confirmed, and the
  client is not identified.
- `GreenSwampAlpaca` (`C:\Users\Robert\source\repos\GreenSwampAlpaca`) is a second read-only reference,
  already on .NET 10. Do not use its Alpaca-specific code.

## Running the spike (on branch `spike/com`, from the repo root)
```powershell
dotnet publish src/GS.Mounts.LocalServer -c Release --self-contained true -o out/server
Start-Process out/server/GS.Mounts.LocalServer.exe /registeruser -Wait
pwsh -File spike/Test-Spike.ps1
pwsh -File spike/Test-Clients.ps1    # the two .NET Framework early-bound runs are expected to fail
pwsh -File spike/Test-Conform.ps1
Start-Process out/server/GS.Mounts.LocalServer.exe /unregisteruser -Wait

# Machine-wide (permission prompts)
Start-Process out/server/GS.Mounts.LocalServer.exe /register -Wait
pwsh -File spike/Test-Elevated.ps1
Start-Process out/server/GS.Mounts.LocalServer.exe /unregister,/unprofile -Wait
```
