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

## No change needed

- The line format with the mount column is read by the session and monitor log readers.
- Guide pulses are matched per mount (`Services/PulseGuideTracker.cs`).
- The chart viewer reads both chart logs. Each mount has its own file.

## To wait for

The Sky-Watcher driver does not exist yet. When it does, check the firmware, tracking and axis position checks
against its logs before changing anything for them.
