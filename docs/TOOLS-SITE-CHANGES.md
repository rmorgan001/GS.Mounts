# Tools site changes wanted later

Changes to `Tools.GreenSwamp.org` so that it handles GS.Mounts logs properly. **Not to be made yet** (owner,
2026-11-29): this is only the list. Found by reading the site's code on 2026-11-29 at commit `625efda`; paths are
under `src/Tools.GreenSwamp.org`.

"Seen" means it showed on logs from a simulated mount. "From the code" means it has not been tried.

## Wrong results

| # | Change | Where | Why | How known |
|---|---|---|---|---|
| T1 | Keep each mount apart in the session diagnostics, by the column after the ID | `Services/GssDiagnosticAnalyzer.cs` (`Run` holds one state) | The column is read past but not used, so with two mounts connection, pier side, slews, GoTos and pulses would mix | From the code; only one slot was tried |
| T2 | Keep each mount apart in the logged settings, and check the serial connection timeline for the same | `Services/LoggedSettingsAnalyzer.cs`, `Services/SerialConnectionAnalyzer.cs` | Neither uses the mount number, so one mount's setting or recovery would stand for another's | From the code |
| T3 | Apply the high-memory finding only to a 32-bit process (`64-bit Process: False`) | `Services/EnvironmentLogAnalyzer.cs`, near "a lot of memory for a 32-bit program" | A 64-bit process reserves a very large virtual memory, which is reported as a problem | Seen |

## Recognising GS.Mounts

| # | Change | Where | Why | How known |
|---|---|---|---|---|
| T4 | Read the version from the GS.Mounts start entry (`Ui\|Interface\|.ctor\|GS.Mounts.LocalServer, Version=…`) | `Rules/GssDiagnosticRules.cs` (`VersionPattern`), `Services/ActivityAnalyzer.cs` (looks for `GS.Server,`) | The site shows no version, though GS.Mounts now writes the entry | Seen |
| T5 | Recognise GS.Mounts starting and shutting down | `Services/ActivityLifecycle.cs` (`.cctor` "Loading SkyServer", `Main` "GSServer: Shutdown") | Restarts and shutdowns would not be seen in the activity analysis. The alternative is for GS.Mounts to write entries it matches | From the code |
| T6 | For a GS.Mounts environment log, do not expect a 32-bit program or the .NET Framework | `Services/EnvironmentLogAnalyzer.cs` | It notes a 64-bit build as unusual, and its runtime wording is about .NET Framework 4.8.1 | From the code |
| T7 | Name the program as the log's own, not always "GS Server" | `Services/EnvironmentLogAnalyzer.cs` and the pages' text | Findings tell the reader to reinstall or restart GS Server | Seen |

## Added to the logs on 2026-12-02

GS.Mounts writes these; the site reads them (see Status below).

| # | Change | Where | Why | How known |
|---|---|---|---|---|
| T8 | Take the mount from the file name and folder: `Documents\GS.Mounts\Mount1Logs\GSSessionLog1-2026-12-02-09.txt` (and `GSErrorLog1-…`). Slot 0 is `ServerLogs\GSSessionLog0-…` | the file prompts and help text ("GSSessionLog*.txt" still matches) | Each mount has its own session and error log | From the code |
| T9 | Read the `Identity` entry that begins every session log: `Server\|Server\|Information\|…\|Identity\|GS.Mounts\|Mount\|1\|ASCOM ProgID\|ASCOM.GS.Mount1.Telescope\|API ProgID\|GS.Mount1.MountApi`; each mount's log also begins with the `.ctor` entry (T4) | `Services/GssDiagnosticAnalyzer.cs`, `Services/ActivityAnalyzer.cs` | Tells a GS.Mounts log from GSServer's, and which driver wrote it | From the code |
| T10 | Mount API calls are `Telescope\|Interface\|Information` entries (`AxisGoTo`, `AxisSlew`, `AxisStop`, `AxisPulse`, …, message `Api\|<instance>\|<arguments>`), refusals are warnings | `Services/ActivityAnalyzer.cs` | Moves made through the API show as "Mount slew" from an unknown source | From the code |
| T11 | Dashboard actions are `Ui\|Interface` entries as GSServer's: `ClickConnectCommand`, `ClickTrackingCommand`, `ClickPark`, `AcceptRaGoToDialog`, `ClickStopCommand`, `AcceptHomeDialogCmd`, `SyncCmd`, `AcceptFlipDialogCommand`; the rest (`PulseGuide`, snap, PHD, park positions) have no GSServer name and are not read. The hand control writes GSServer's own: `Ui\|Interface\|Execute\|HcMouseDown<Left,Right,Up,Down,NE,NW,SE,SW>Command` and `HcSpeedupCommand`/`HcSpeedDownCommand`, then `Server\|Server\|HcMoves\|<speed>\|Moving\|Slew<direction>\|<axis 1>\|<axis 2>` (ending `SlewNoneRa`/`SlewNoneDec` per axis) and `set_HcSpeed\|<speed>` | `Services/ActivityAnalyzer.cs` | Speeds are the place in the slot's move rates (up to 10). **Done 2026-12-02:** the site now reads speeds 1 to 10 (`TryParseControllerSpeed`) | From the code |

## No change needed

- The line format with the mount column is read by the session and monitor log readers.
- Guide pulses are matched per mount (`Services/PulseGuideTracker.cs`).
- The chart viewer reads both chart logs. Each mount has its own file.

## To wait for

The Sky-Watcher driver does not exist yet. When it does, check the firmware, tracking and axis position checks
against its logs before changing anything for them.

## Status (2026-12-02)

T1 to T11 are done in the Tools site (T6 and T7 were already done in commit 2b3c816; the rest in d8b4ab0 and 4698c0c).
For T5, GS.Mounts now also writes `Server|Server|Information|Main|GS.Mounts: Shutdown` as it shuts down, which the site lists
as "GS.Mounts shutdown"; the start is the slot 0 program entry. None of this has been checked against a live session yet.
