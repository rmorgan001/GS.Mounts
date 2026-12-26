# Position reads: what to verify

On `main` since pull request #26. "Before" below means `main` at `bc7b77a`, without the change.
Everything below was tested against fake and simulated mounts only.

## 1. Automated (about 5 minutes)

```powershell
cd C:\Users\Robert\source\repos\GS.Mounts
dotnet build GS.Mounts.sln -c Release
dotnet test GS.Mounts.sln -c Release --no-build -m:1
```

Then the slow checks CI leaves out of a quick run:

```powershell
$env:GSM_FAULT_SECONDS = "600"
dotnet test tests/GS.Mounts.Drivers.Tests -c Release --no-build --filter FullyQualifiedName~FaultSoakTests
Remove-Item Env:GSM_FAULT_SECONDS
tests\Test-Conform.ps1     # registers the server; read the notes at its top first
tests\Test-Harness.ps1     # GS.TestHarness against a simulator slot, with motion and the extended checks
```

`Test-Harness.ps1` needs a clone of GS.TestHarness beside this repository. It refuses to start where the server is
already registered or `%ProgramData%\GreenSwampMounts` exists. Its reports go to `out\harness`. It shows the
position filter and limit changes as an ASCOM client sees them, not the Sky-Watcher ones.

Results on 2026-12-05:

| Check | Result |
|---|---|
| Fault soak, ten minutes | Passed |
| `Test-Harness.ps1`, on `main` after the merge: tier 1 with motion and extended checks, simulator slot | 242 passed, 0 failed, 0 errors, 0 warnings |
| Full CI workflow on `main` at `c911409` (run 47554802691), with the ten minute fault soak and Conform Universal | Passed |

On a computer where the server is registered for the machine and has settings, as the development computer does, the
registration has to be removed and the data folder renamed for the harness run, and both put back afterwards.

### Later on 2026-12-05, with CI turned off

The GitHub `build` workflow has been disabled since `c3aa832`, at the owner's request. `gh workflow enable build.yml`
turns it back on.

| Check | Result |
|---|---|
| CI build on `main` at `efb691a` (run 47575133977) | Failed: 1 of 546 driver tests, a race in the test itself (the simulated slew could end before the test looked). Fixed in `d6fdb3b` |
| CI build on `main` at `c3aa832` (run 47580705064) | Cancelled; no result |
| On the development computer, `c3aa832`: Release build, then the ten minute fault soak | No warnings; passed |
| On the development computer, `c3aa832`: publish and installer build | Succeeded; the installer was not run |
| On the development computer, `408c4df`: Debug build and all tests | No warnings; 3,308 passed |

Not run since the full CI workflow at `c911409`: installing and uninstalling on a clean computer, and Conform
Universal against the installed server.

### ConformU on the real mount

2026-12-05, 14:49 to 15:20, ConformU 4.6.0 on slot 6 (Sky-Watcher), with the server built from `949d9f5`:
**0 errors, 14 issues, 0 configuration alerts, 0 timing issues** (119 members timed). The pier side write flipped the
mount. The session log shows no rejected positions, safe stops, lost link or timeouts; its warnings seen were
refusals of ConformU's deliberately wrong requests.

All 14 issues are the smallest offset rate, 0.05 arc seconds a second for 10 seconds, against a 5% tolerance:

| Axis | Issues | Out by | Cause |
|---|---|---|---|
| Declination | 8 | 14 to 15% | Probably encoder resolution: the readings are 0.0431 or 0.0574, about one step apart over the test |
| Right ascension | 6 | 6 to 58% | Not established; most are about two steps over the test. Not compared with a run before the position-read change |

### Owner's report, 2026-12-09

A Sky-Watcher EQ6 Pro over USB **passed ConformU and GS.TestHarness**, and Cartes du Ciel connected to it. The build,
the ConformU issue count and whether the RA offset-rate issues above recurred were not recorded. Not yet used under
the night sky.

Reads checks 1 to 6 and the failure checks of section 4 have not been done as such. The changes made after
`949d9f5` have not been run on the real mount; among them, the position snapshot now says whether a slew is a flip or
an auto home.

### ConformU on the real mount, 2026-12-16

13:30 to 14:04, ConformU 4.6.0-rc.1 on slot 6 (Sky-Watcher EQ6 Pro over USB), with a Debug build of `1759a31`:
**0 errors, 14 issues, 0 configuration alerts, 0 timing issues** (119 members timed). The same counts as on
2026-12-05. The session log shows no rejected positions, safe stops, lost link or timeouts.

All 14 issues are again the 0.05 arc seconds a second offset rate, for 10 seconds, against a 5% tolerance:

| Axis | Issues | Out by | Cause |
|---|---|---|---|
| Declination | 8 | 13.8% | Probably encoder resolution: the reading, 0.0431, is 3 steps in the 10 seconds where about 3.5 are due |
| Right ascension, hour angle +3 h and +9 h | 2 | 5.4 to 5.5% | Not established; just outside the tolerance |
| Right ascension, hour angle -9 h and -3 h | 4 | 52 to 58% | Not established. All read about 0.027 arc seconds a second the same way (0.18% of sidereal, the axis slow) |

Other warnings in the session log:

- `:W1060100` and `:W2060100` (full current at low speed) are refused by this mount on each connection, with no
  visible effect.
- "PEC: the mount did not say how many steps its worm has ... not connected", once, when the first connection was
  dropped after half a second. Fixed after this run: PEC says nothing about a mount that has gone.

### ConformU on the real mount, 2026-12-16, second run

15:40 to 16:13, ConformU 4.6.0-rc.1 on slot 6 (Sky-Watcher EQ6 Pro over USB), with a Debug build made between
`2e5ebef` and `3006d0c`: **0 errors, 14 issues, 0 configuration alerts, 0 timing issues** (119 members timed).

The 14 issues are the same offset rate, split between the axes as in the earlier run:

| Axis | Issues | Out by |
|---|---|---|
| Declination | 8 | 13.8 to 14.9% |
| Right ascension, positive rate | 4 | 53 to 54% |
| Right ascension, negative rate | 2 | 5.4 to 5.6% |

The session logs show no errors or critical entries, no rejected positions and no link faults. 95% of the status reads
(`:X10001`) answered within 1.2 ms. `:W1060100` and `:W2060100` were refused on each of three connections, as before.
The first connection was again dropped within a second, and this time PEC logged no warning, as intended.

### ConformU on the real mount, 2026-12-25

19:37 to 20:11, ConformU 4.1.0 on slot 6 (Sky-Watcher EQ6 over USB, COM5), on the owner's laptop with release
0.1.12 as installed: **0 errors, 6 issues, 0 configuration alerts, 0 timing issues** (119 members timed).

The 6 issues are the 0.05 arc seconds a second offset rate in right ascension, this ConformU measuring for 15
seconds, against a 5% tolerance. Declination at the same rate read 0.0479 each time, 4.3% out and so within it.

| Hour angle | Rate | Out by |
|---|---|---|
| -9 h | Positive | 9.6% |
| +3 h | Negative | 55% |
| +9 h | Positive and negative | 51% and 49% |
| -3 h | Positive and negative | 51% and 57% |

All but the first read about 0.025 arc seconds a second the same way, as on 2026-12-16. The cause is still not
established.

The session log shows no rejected positions, safe stops, lost link or timeouts; 99% of the status reads (`:X10001`)
answered within 2.4 ms. One false alert, "the right ascension axis is not turning at the tracking speed", is in
`OPEN-ITEMS.md` with its fix.

## 2. Review these changes in behaviour

| Change | Before |
|---|---|
| A tracking mount stops at the **second** reading past a limit | The first |
| A serial fault that cannot confirm a stop keeps the slot in fault and retries every 5 s | Disconnected after the reopen attempts |
| A slew or move with no good position for 2 s or more is stopped | Only after the link faulted |
| The older command set stops an axis, then reads twice, before a goto | Read once, then stopped |
| Reads may time out after 100 ms (serial) or 150 ms (Wi-Fi) once 20 replies are timed | The reply timeout, 500 ms |
| A hand controller moving the mount shows after the third read, not the first | At once |

Tests changed to match: the two-sample limit (`MountStateServiceTests`), the older goto's command order, and a
goto pulse whose reply is lost (now confirmed; the failing case is a start that never arrived).

The setting **Position jump allowance (°)**, in the Advanced section of a mount's setup page, loosens the position
check if it rejects good reads. Check that it shows there with the driver's other advanced settings, that its **?** button
shows the description, that it saves, and that the help entry reads well.

## 3. Simulator

`dotnet run --project src/GS.Mounts.LocalServer`, then choose the simulator for a slot.

| # | Do | Expect |
|---|----|--------|
| 1 | Connect, track, slew, flip, park, unpark, home | No fault, no `Position rejected` in the log |
| 2 | Sync, then sync again a few degrees off | Position follows at once |
| 3 | Hand control: move fast each way, stop | No rejected positions, including as it slows |
| 4 | Track into the meridian limit | Stops, or parks if so chosen |
| 5 | Pulse guide from PHD2 for 15 minutes | As before |

Results on 2026-12-05, by hand, with the server built from the code of `c911409`: steps 1 to 4 work. Step 5 not run
(no guiding available).

The simulator does not take part in the confirmed safe stop; that is Sky-Watcher only.

## 4. Real Sky-Watcher mount

Unloaded, clutches locked, a hand on the power switch. Keep the session log. Stop at the first surprise.

### Reads

| # | Do | Expect in the log |
|---|----|-------------------|
| 1 | Connect (advanced firmware) | One `:X10F00000000` after `:e1` `:e2`; polls are `:X10F`, `:X10001`, `:X20001` |
| 2 | Goto, and move by steps | One `:X10F` before each `:X104`; no `:X10003` or `:X20003` |
| 3 | Switch `advancedCommandSet` off, goto while tracking | `:K1`, `:f1`, then `:j1` twice, then `:G1` |
| 4 | Fast slew each way, then abort at speed | No `Position rejected`, no stop for a lost position |
| 5 | Move with the handset, if one can be connected beside the program | `The position jumped and stayed`, then the position follows |
| 5a | Sync while tracking, then sync again a few degrees off | The position follows at once; no `Position rejected` |
| 6 | Track and guide for an hour | No timeouts or resyncs beyond what `bc7b77a` shows; a `Summary` line each minute |

If step 6 shows new timeouts, switch off **Shorten the wait for reads to suit the mount** and note the `Summary` figures.

### Failures (slow slew running, room to coast)

| # | Do | Expect |
|---|----|--------|
| 7 | Pull the USB cable for about a second | `SafeStop` lines; after replug, `at rest:True`, link restored, tracking off with a fault |
| 8 | Pull the cable and leave it out | Mount **keeps moving** (it cannot be reached); critical alert "may still be moving"; a try every 5 s |
| 9 | Plug it back in | Mount stops within about 5 s, alert clears, slot shows disconnected |
| 10 | Repeat 8, then press disconnect while it is still trying | The slot disconnects within seconds without hanging |
| 11 | Switch the mount off, then on, during tracking | Stop confirmed, then "lost power; connect it again"; no resume |
| 12 | Abort while the cable is half out or Wi-Fi is weak | The stop is sent without waiting for the late read |
| 13 | Wi-Fi: drop it for 10 s during a slew | As 7 to 9 |

Have the power switch ready for 8 and 10: a mount that cannot be reached carries on.

## 5. Not done

| From the ideal design | State |
|---|---|
| Baud rate auto-detect | Not built |
| Read quality, link state and position age on the pages | Quality is in the snapshot; the pages do not show it |
| KPI counters | Latency percentiles and safe-stop rounds are logged; no snapshot-age, utilisation or time-per-level figures; no log replay |
| Capability rules as a table | The rules are unchanged |
| `!2` answered by stop and status | Unchanged |
| Halving the poll rate | A degraded link already polls at the idle interval |
| PC sleep through the safe stop | Unchanged |
| Confirmed safe stop on other drivers | Sky-Watcher only |

Where this differs from the ideal on purpose: the shortest read wait is 100 ms, not 30; a stop cuts short only a
read that is 50 ms overdue; `:J` and rates are never resent (resending a rate to a running axis has left your mount
running fast).
