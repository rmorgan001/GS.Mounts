# Rate Fault Test Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A standalone PowerShell 7 program that maps when a Sky-Watcher mount runs at the wrong speed after an advanced-set rate command, and records evidence for the manufacturer.

**Architecture:** One script. Everything that talks to the mount goes through a single transceive scriptblock (command string in, reply string out), which is a serial port in use and a stand-in in tests. Conditions are data; one runner executes them.

**Tech Stack:** PowerShell 7 on Windows, `System.IO.Ports.SerialPort`. No modules, no build.

**Spec:** `docs/specs/skywatcher-rate-fault-test.md`

## Global Constraints

- Branch `rate-fault-test` from `main`; the spec and this plan are committed there. `Tools/Measure-TrackingAfterGoTo.ps1` is separate work: leave it out.
- No GS Mounts, ASCOM or other dependency. Serial only: 8 data bits, no parity, 1 stop bit, no handshake, DTR and RTS off; baud 115200 unless given.
- Never send `:Q`.
- Nothing moves without `-MountIsClear`. Neither axis beyond 20 degrees from where the run started. Without the `goto` group nothing faster than 8 times sidereal.
- Wrong: measured speed differs from commanded by more than 0.05% of it.
- Speed only from the controller's counts and clock (`:X1000F`).
- Tests use the stand-in; no test opens a serial port.

## Protocol facts (from GS Mounts and today's logs)

| Item | Value |
|---|---|
| Frame | `:` command, axis `1`/`2`, hex data, CR. Reply `=data` CR, or `!n` CR. Skip any echoed line starting `:`. |
| `:e` | `032F24`: major 0x03, minor 0x2F, model 0x24 |
| `:a`, `:b`, `:g` | 24-bit, least significant byte first: `00B289` = 9024000 |
| Advanced set | version `(major<<16)\|(minor<<8)\|model` > 0x032200, not 0x038207, and not model 165 below 3.40 |
| `:X10002` | counts a revolution, 8 hex digits, most significant first: `0226C800` = 36096000 |
| `:X10001` | status: bit 0x01 running, 0x40 energised, 0x400 low voltage |
| `:X10505` | energise an axis that is not |
| `:X10F00000000` | axis 1 counts (8), axis 2 counts (8), controller microseconds (16) |
| `:X102` + 16 | run at a rate: signed, counts a second times 1024. Sidereal (86164.0905 s a turn) = `0000000000068BB0` |
| `:X104` + 8 + 16 zeros | GoTo target in counts |
| `:K1`, `:L1` | stop, stop at once |
| `:q1010000` | capability bits, recorded only |

## Review Focus

- The cable drops or the mount stops answering mid-trial: both axes are told to stop, and the data so far is kept.
- Ctrl+C mid-trial: both axes are told to stop.
- A mount already moving, or not at all advanced: refused before anything moves.
- A friend's mount with other counts per revolution: every rate and limit comes from what the mount reports.
- A window with too few readings (a slow link): the trial is marked unmeasured, never "ok".

---

### Task 1: Talking to the mount, and measuring

**Files:**
- Create: `Tools/skywatcher-rate-test/Test-RateFault.ps1`
- Create: `Tools/skywatcher-rate-test/tests/Test-Script.ps1` (plain asserts, run with `pwsh -File`; exit 1 on failure)
- Create: `Tools/skywatcher-rate-test/tests/StandIn.ps1`

**Interfaces:**
- Produces: dot-sourcing with `-LoadOnly` defines the functions and returns.
- `Send-Mount($mount, [string]$body)` → reply data without `=`; `$body` is command, axis, data (`X10001`). Throws on `!`, on silence; reads (`e a b g q X?00`) are tried 3 times, anything else once. Every exchange goes to `$mount.Trace`.
- `Get-Identity($mount)` → `Version, Firmware, Model, CountsPerRev[2], Advanced, Capabilities`.
- `Format-Rate([double]$countsPerSecond)` → 16 hex digits.
- `Read-Sample($mount)` → `Axis1, Axis2` (signed counts), `Micros` (uint64).
- `Measure-Speed($mount, [int]$axis, [double]$seconds)` → `Speed` (counts/s, least squares against `Micros`), `Samples`; `Speed` is `$null` with fewer than 6 samples.
- `StandIn.ps1`: `New-StandIn` → object with `Transceive` and settable fault plan: after a given kind of rate command, an axis runs at a factor of the commanded speed until stopped.

- [ ] **Step 1: Write the failing tests**

```powershell
Assert-Equal (Format-Rate (36096000 / 86164.0905)) '0000000000068BB0'
Assert-Equal (Format-Rate (-36096000 / 86164.0905)) 'FFFFFFFFFFF97450'
$id = Get-Identity $mount                       # stand-in answers e=032F24, X0002=0226C800
Assert-Equal $id.Firmware '3.47'; Assert-Equal $id.Model 0x24
Assert-Equal $id.CountsPerRev[0] 36096000; Assert-Equal $id.Advanced $true
$s = Read-Sample $mount                         # reply 0089B2020089B20000000000E93FB8DA
Assert-Equal $s.Axis1 9024002; Assert-Equal $s.Axis2 9024000; Assert-Equal $s.Micros 3913267418
Assert-Near (Measure-Speed $mount 1 2).Speed 418.92 0.3      # stand-in running at sidereal
```

Also: an echoed command line before the reply is skipped; `!2` throws naming the code; a silent read is retried 3 times and a silent `X102` is sent once; firmware `032200` and `038207` give `Advanced` false.

- [ ] **Step 2: Run** `pwsh -NoProfile -File Tools/skywatcher-rate-test/tests/Test-Script.ps1`. Expected: FAIL, script not found.
- [ ] **Step 3: Implement** the interfaces.
- [ ] **Step 4: Run again.** Expected: all pass.
- [ ] **Step 5: Commit** — `Rate fault test: talk to the mount and measure its speed`.

### Task 2: Moving it safely

**Files:** modify the three files of Task 1.

**Interfaces:**
- `Start-Axis($mount, [int]$axis, [double]$countsPerSecond)`.
- `Stop-Axis($mount, [int]$axis)` → returns when status bit 0x01 is clear; throws after 10 s.
- `Stop-All($mount)` → `K` both; on failure `L` both; never throws.
- `Assert-InBounds($mount, $sample)` → throws when either axis is more than 20 degrees (from `$mount.Origin`); called on every sample.
- `Reset-Travel($mount)` → when an axis is more than 15 degrees out, runs it back at 8 times sidereal and stops it past the origin.
- `Initialize-Mount($mount)` → identity; refuses a non-advanced mount or a running axis; energises; records `Origin`.

- [ ] **Step 1: Write the failing tests:** start then stop leaves the stand-in stopped; a stand-in that never stops makes `Stop-Axis` throw; a sample 21 degrees out throws, 19 does not; `Reset-Travel` from 16 degrees ends within 1 degree and never commands more than 8 x sidereal; `Initialize-Mount` refuses a running axis and a non-advanced version with no motion command in the trace; `Stop-All` on a stand-in that refuses `K` sends `L1` and `L2`.
- [ ] **Step 2: Run.** Expected: the new ones FAIL.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run.** Expected: all pass.
- [ ] **Step 5: Commit** — `Rate fault test: start, stop and hold the travel bound`.

### Task 3: Conditions, trials and what is written

**Files:** modify the three files.

**Interfaces:**
- `Get-Conditions` → objects `Name, Group, Axis, Start` (multiple of sidereal, signed), `At` (seconds from start to the action), `Action` (scriptblock list), `Expect` (multiple of sidereal afterwards).

| Group | Names |
|---|---|
| control | `control` |
| same | `resend-0.2`, `resend-1`, `resend-3.5`, `resend-10` |
| repeats | `resend-twice` (two, back to back) |
| change | `change-up-0.33` , `change-down-0.33`, `change-up-1`, `change-and-back` (1% and back after 2 s) |
| speed | `control-0.5x`, `resend-0.5x`, `control-2x`, `resend-2x`, `control-8x`, `resend-8x` |
| direction | `control-reverse`, `resend-reverse` |
| dec | `control-dec`, `resend-dec` (axis 2) |
| workaround | `stop-first-same`, `stop-first-change`, `other-axis` (RA running, a rate of 0.05"/s given to declination, nothing to RA; RA measured) |
| goto | `goto-control`, `goto-resend` (2 degree RA GoTo, wait stopped, then as above); only with `-IncludeGoTo` |

- `Invoke-Trial($mount, $condition)` → `Condition, Group, Axis, Commanded, Before` (`$null` when `At` < 2), `After, ErrorPercent, Result` (`ok`, `WRONG`, `unmeasured`), `Repair` (speed after stop and start, only when wrong), `RepairResult`.
- Script parameters: `-Port, -Baud 115200, -MountIsClear, -Groups` (default all but goto), `-Repeats 10, -IncludeGoTo, -MeasureSeconds 10, -Seed, -OutDir, -Transceive` (stand-in), `-LoadOnly`.
- Output folder: `trace.log` (time, sent, reply), `trials.csv`, `summary.md` (identity, settings, seed, per condition: tried, wrong, unmeasured, mean error of the wrong ones with sign, repaired), written also after a stop or failure.

- [ ] **Step 1: Write the failing tests:** a run with a stand-in that runs 1.00167 times fast after any rate to a running axis gives `control` 0 wrong and `resend-3.5` all wrong, repaired, error +0.17 ± 0.01; a factor of 0.99710 is recorded as −0.29; `stop-first-same` and `other-axis` 0 wrong; the same `-Seed` gives the same order, and every condition appears `-Repeats` times; without `-IncludeGoTo` no `X104` and no commanded speed above 8 x sidereal is in the trace; a stand-in that goes silent mid-run ends the script with an error, `K1`/`K2` or `L` attempted, and `trials.csv` and `summary.md` holding the finished trials; without `-MountIsClear` nothing is sent; too few samples gives `unmeasured`.
- [ ] **Step 2: Run.** Expected: the new ones FAIL.
- [ ] **Step 3: Implement.** `Stop-All` in a `finally` that covers every motion.
- [ ] **Step 4: Run.** Expected: all pass.
- [ ] **Step 5: Commit** — `Rate fault test: conditions, trials and results`.

### Task 4: For someone else to run

**Files:**
- Create: `Tools/skywatcher-rate-test/README.md`

- [ ] **Step 1: Write the README:** what the fault is; what is needed (PowerShell 7, USB or EQDIR cable, port name and baud, nothing else using the port); the mount at home and free to move 20 degrees each way on both axes; Ctrl+C; the control run first (`-Groups control -Repeats 3`), then `-Groups control,same`, then all; roughly how long each takes (measured with the stand-in); `Unblock-File` for a downloaded script; what to send back (the whole output folder).
- [ ] **Step 2: Check** the README's three commands run against the stand-in with `-Transceive` added. Expected: each ends with a summary.
- [ ] **Step 3: Zip** `Compress-Archive` the script and README to `out/skywatcher-rate-test.zip` (not committed); list its contents. Expected: the two files.
- [ ] **Step 4: Commit** — `Rate fault test: how to run it`.

### Task 5: On the owner's mount (with the owner there)

- [ ] **Step 1:** The owner disconnects GS Mounts from Mount 6 and closes anything else using COM3, and puts the mount at home.
- [ ] **Step 2: Control only**, on the owner's go-ahead: `-Port COM3 -MountIsClear -Groups control -Repeats 3`. Expected: 3 ok, speeds within 0.01% of commanded.
- [ ] **Step 3: Control and same**, on the owner's go-ahead. Expected: `control` 0 wrong; whether the resends go wrong is the finding, whatever it is.
- [ ] **Step 4:** The remaining groups, on the owner's go-ahead.

Tasks 1 to 4 are reviewed before Task 5. The report (`docs/skywatcher-rate-fault-report.md`, with the zip for the friend) is written from Task 5's folders and today's logs, and is not planned further until those results exist.
