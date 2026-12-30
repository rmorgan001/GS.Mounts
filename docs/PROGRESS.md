# GreenSwampMounts progress

Spec: "GreenSwampMounts – Build Specification". Status date: 2026-11-27.

## GoTo side near the meridian (owner, 2026-12-29) — built on `goto-side`

Design `docs/specs/goto-side.md`, with what was built otherwise under "Differences"; the words are in
`docs/specs/goto-side-words.md`. A setting for each German equatorial mount chooses the side of the pier for a GoTo
near the meridian: Keep current side (default), Normal side, Normal side, keep for small moves, or Shortest move.
Settings stay schema 3.

With it: a guard that keeps a GoTo from a side with less than 10 minutes left before the meridian limit; a flip made
just past the west limit, within the tracking limit; the notice that no flip has been asked for; the side shown in the
GoTo dialog and by `GetGotoSide`; time checks before a PEC capture and a drift stage; the Simulator's meridian test;
session log lines and `GotoSide.txt` in the support package; the wizard's question, a help section and the tour "How
meridian flips work", in five languages; `tools/verify.ps1 -ConformSides`.

Not yet seen on a screen or on a real mount, and the ConformU runs have not been made: see
`docs/mount-tests-to-run.md`. How NINA, SGP and APT ask for a flip is not checked (`docs/OPEN-ITEMS.md`).

## Mount health (owner, 2026-11-30) — built on `mount-health`

Design `docs/specs/mount-health.md`, plan `docs/plans/2026-11-30-mount-health.md`. Settings are schema 3. No driver
raises the device-error, adapter or voltage alerts yet, and no driver adds health checks. Not yet seen on a real mount.

"Last Captured" (owner, 2026-12-20): the Overview shows, for each mount, a button such as "Red ×1" or "Amber ×3" (worst
colour and number of runs of Amber or Red). It opens a list of each run (start, worst colour, time Amber and Red, still
going) with a **Clear** button that empties it for every viewer. Kept in memory per server (a restart clears it); the
latest 100 runs are listed. `HealthEpisodeLog`, fed by `MountHealthService` with the colour it shows. Spec section
"Last Captured", plan Task 15.

Reconnect attempts (owner, 2026-12-21): a mount's Setup has **Reconnect attempts** (1 to 20, default 3), the number of times
a failing connection is reopened before the slot is disconnected; it applies the next time the mount connects. The Mount
health help has "When the connection drops" in all five languages: 3 failed requests Amber, 10 Red, the reopen attempts
with waits doubling from 0.25 s, and the limit of 5 recoveries in 10 minutes.

## Section 18 checklist

### 18.1 Phase 1a
- [x] 1. COM spike — closed 2026-11-27; the CI activation check moves to step 8 (see below)
- [x] 2. Solution skeleton — committed 2026-11-27; the CI workflow has never run (no remote)
- [x] 3. Core + Abstractions — committed 2026-11-27
- [x] 4. Infrastructure — committed 2026-11-27; logging since replaced (see Logging)
- [x] 5. Simulator — part 1, pointing layer and the simulator gaps committed 2026-11-27
- [x] 6. LocalServer — committed 2026-11-27; 6a to 6g have had no code review
- [ ] 7. WebUI — 7a and 7b committed 2026-11-27
- [ ] 8. Installer + CI with Conform, including COM activation with no interactive logon

### 18.2 Milestone 1
- [ ] Not started

### 18.3 Phase 1b, 18.4 Phase 2
- [ ] Not started

## Logging (decision 2026-11-27: option A) — committed 2026-11-27
- Serilog removed. `MountMonitor` follows the GSServer Monitor; spec sections 3, 4, 5, 13.1 and 14.2 updated.
- Superseded 2026-11-29: see "Logs as GSServer writes them" below.

## Logs as GSServer writes them (owner, 2026-11-29)

The monitor, its line format and its messages follow GSServer, so that tools.greenswamp.org reads these logs. The
slot column stays.
- The logs page shows the live monitor in ID order (it was sorted by the performance counter), local times and
  the thread.
- Line: `time|ID|slot|device|category|type|thread|method|message`, local time to the millisecond. Messages are
  trimmed and otherwise written as they are, `|` and further lines included.
- **ID** (second column, GSServer's index) is the entry's key: one number per entry, the same in the session, error
  and monitor logs and the live view, going on from the logs already in the folder. GSServer numbers each file by
  itself. The logs page shows it first.
- Devices and categories have GSServer's lists (Focuser and Notes added, unused). Old logs are aged by creation.
  The "Include position polls" switch is gone: polls are logged like any command.
- Entries: the telescope driver's members (`Telescope|Driver`, `Com/DriverRecords.cs`); `SendRequest` and
  `ReceiveResponse`; `PulseGuide`, `AxisPulse_Enter`, `AxisPulse_Exit`; `MountStart`, `MountConnect`, `MountStop`,
  `SerialRecovery`, `set_` settings, `SlewMount`, `SkyGoTo`, `GoToAsync`, `AbortSlew`, `StopAxes`, `set_Tracking`,
  `SetTracking`, `SyncToTargetRaDec`, `set_AtPark`, `set_IsSideOfPier`, `set_LimitAlarm`, `CheckAxisLimits`.
  `LimitStop` and `LimitRest`, the two lines that start `Limit:`, are the program's own names, not GSServer's.
  `ListenerFailed`, the warning for a part of the program that failed when told of something the mount did, is too.
- Chart logs: `GSPlotChartLog{slot}-{yyyy-MM-dd-HH}.txt` and `GSPulsesChartLog…`, GSServer's lines, a file per slot.
- Environment file: `.log`, GSServer's first line and section headings.
- Checked with the site's analyzers on logs from a simulated slot: 20 of 20 guide pulses matched with no parse
  issues, both chart logs read with no bad lines, and the session and environment logs were recognised.

What still differs:
- Only the simulator exists, so mount commands are its own; GSServer's Sky-Watcher commands (`:j1`, `:X…`,
  firmware reads, `AxisSlew_Advanced`) will come with that driver. The site's tracking and firmware checks need them.
- GSServer's entries for its WPF windows, hand pad, game pad, PEC, alignment and voice are not written. Entries of
  the parts GSServer lacks (mount API, alerts, link health, startup facts) keep their own text.
- The `.ctor` entry names GS.Mounts, not GS.Server, so the site shows no version yet
  (`TOOLS-SITE-CHANGES.md`, T4).
- No shortest-pulse setting, so those columns of `AxisPulse_Enter` are 0.
- The link tries once to reopen a faulty line, so `SerialRecovery` only ever has `SerialIoAttempt:1`.
- A value refused for something other than its range (an unreachable target, a rate) is logged under the member,
  not as GSServer's `CheckReachable` or `CheckRate`.
- The monitor still starts with some devices, categories and types ticked; GSServer starts with none.
- The site's environment page calls the 64-bit server's virtual memory high for a 32-bit program.

## Step 5, part 2: pointing layer

| Piece | Status |
| --- | --- |
| 2a. Axis geometry: sky to axis angles, two solutions, flip choice, pier side, destination pier side, fork limits | Committed 2026-11-27 |
| 2b. Slew planning: limits checks, coarse slew and fine correction | Committed 2026-11-27 |
| 2c. Tracking: rates and offsets, alt-az rates | Committed 2026-11-27 |
| 2d. Park, unpark, home | Committed 2026-11-27 |
| 2e. Sync (no alignment model) | Committed 2026-11-27 |
| 2f. `PointingLayer` and its ASCOM state rules, over the actuator interfaces | Committed 2026-11-27 |
| Simulator gaps: mount type, switchable capabilities, home sensors, auto-home | Committed 2026-11-27 |

Separate east and west hour angle limits (requested 2026-11-27) — committed:
- Replace GSServer's single hour angle limit in the geometry, and the single meridian limit in the
  tracking test and slot settings. Spec section 9.2 updated.
- East and west are by the sky, in both hemispheres. Near the lower meridian the same axis angles apply, so
  there the sides are mirrored in hour angle.
- Range 0 to 90 degrees each. With equal values the flip zone matches GSServer's.
- Not yet connected: the slot's settings to `GeometryOptions`, and the tracking test to tracking (2c, 2f).

ITelescopeV4 parking (2026-11-27, spec section 11.7) — committed:
- `MountParking.Park` returns at once with `Slewing` true and `AtPark` false, and sets `AtPark` before
  clearing `Slewing`. A parked mount returns a finished task; a second call joins the running park.
- A failed park is kept in `LastParkError`, for the COM layer to report when the client reads `Slewing`
  (step 6). An abort is not recorded as a failure.
- For 2f: `Slewing` on the telescope must include this; refuse motion and `Unpark` during a park, or abort
  the park first (today `Unpark` during a park does nothing and the park completes); have `AbortSlew` cancel
  it; treat `FindHome` the same asynchronous way.

2e (`MountSync`) follows GSServer's sync without an alignment model. **Decision 2026-11-27: no alignment
model.** Spec sections 9.2 and 19 say so.
- Sync redefines the axis positions, choosing the solution a slew would take. Slots save a sync limit,
  default 30 degrees, or none.
- Equatorial sync needs tracking on; altazimuth sync needs it off. Parked mounts refuse.
- Differences: if the second axis cannot be set, the first is put back and tracking stays off. GSServer's
  "no sync past meridian" option, which refuses every sync while a limit is on, is not ported.
- The monitor still has GSServer's Alignment category, which nothing uses.

2d (`MountParking`, `DefaultPositions`) follows GSServer's park, unpark and home.
- Default home and park: German (90, 90); altazimuth (0, 0); fork facing the equator at altitude 5 (home)
  and 0 (park). At home is GSServer's circle of about 0.119 degrees.
- Slots now save the parked state, the selected park name and "track after unpark" (default on).
- Park positions are stored as mount axis angles. GSServer stores a different form (and altitude/azimuth for
  forks), so the Phase 1b settings import must convert them.
- Difference: the mount is marked parked only if the slew ends on target; GSServer marks it parked when the
  slew completes.
- Not included: home sensors and auto-home, and refusing other motion while parked. 2f calls
  `RequireUnparked` for that, saves the state on `ParkedChanged`, and builds the home and park positions from
  slot settings.

2c (`Tracking`, `AltAzTracker`) follows GSServer's `SetTracking`, rate direction rules and predictor.
- Tests drive the axes at the computed rates and check the pointing: equatorial mounts hold position and
  move by the offsets in both hemispheres and on both pier sides; altazimuth tracking stays within 0.1 arcsec
  over ten minutes of updates every 2.5 s (ideal axes, no mount delays).
- Differences: tracking off gives no motion even with rate offsets set; offsets use the same sidereal
  constant as tracking (GSServer multiplies by a slightly different factor, 1.0027304323); altazimuth rates
  are capped at 4 degrees per second near the zenith.
- Not ported: PEC, custom gearing offsets, and altazimuth guide pulses.
- These are calculations only. Applying rates to a mount, repeating altazimuth updates, restarting tracking
  after a slew and acting on the hour angle limit belong to 2f.

2b (`SlewPlanner`, `SlewGoal`) follows GSServer's goto and precision goto.
- Real-clock simulator slew of about 3 degrees: one correction, error 0.3 arcsec in RA, 0.0 in declination.
- One planner serves both mount types; Sky-Watcher's correction overshoot is an option (0.25 and 0.1).
- The slew timeout is section 15's (twice expected plus 10 s), replacing GSServer's fixed 120 s.
- A missed target after five corrections is reported in the result; GSServer reports success.
- The planner does not restart tracking, raise the slot fault or monitor the meridian limit while tracking:
  those belong to 2c and 2f. It needs a position reader, which the state service provides (step 6).

2a (`GS.Mounts.Core.Pointing.AxisGeometry`) is ported from GSServer `Axes.cs` and `SkyServer`.
- Only the simulator's axis convention. The Sky-Watcher conventions and fork "left" mode are Phase 1b.
- Defaults are GSServer's: hour angle limits 0 (so a German mount never has a choice until set), axis 1 limit
  210, axis 2 limits -10 to 80.
- Differences: a forced flip with no second solution returns nothing (GSServer then slews to the first
  solution); the "flip on next goto" request is an argument, not shared state.
- 2026-12-03: ported GSServer `09243f2`. Inside the flip limits a German mount keeps its side of the pier, takes the
  normal side from home or the pole, and takes the other side for a forced flip. Sync and destination pier side use
  the same choice. Altazimuth and fork mounts are unchanged. The near-pole test of the flip limits uses mount
  angles (GSServer passes application angles), so that unequal east and west limits apply correctly.
- 2026-12-03: unlike GSServer's choice above, a sync with the counterweight up keeps a solution within 30 degrees of
  the mount, and slew corrections stay on the side of pier chosen when the slew began. The hour angle limit excess is
  measured from axis 1.
- GSServer `Axes.RaDecToAxesXy` replaces a supplied sidereal time with zero; the port takes an hour angle.
- Tests check every solution points back at its target in both hemispheres, and hand-worked axis values.
  They have not been compared against a running GSServer.

## References (read-only)
- GSServer, GreenSwampAlpaca (no Alpaca-specific code), GS.Point3DWeb (Babylon.js).
- GS.TestHarness: sample code for ASCOM compliance tests (spec section 17). Use it from step 6, when a slot
  can be reached through COM.

## Step 5, part 1: simulator and pulse guiding

- `VirtualController`, `SimulatedTransport`, `SimulatorDriver`, `PulseWorker`.
- Real-clock test (115200 baud, continuous polling, both axes pulsed together, 5 runs on this PC):
  pulse length error median 0.29-0.31 ms, worst 0.33 ms. Target is +/-2 ms.
- **Express wait misses the Milestone 1 target:** average 2.3-2.4 ms, maximum 5.5-5.6 ms; the target is an
  average under 1 ms. This load is heavier than 10 ms polling, but a second axis pulsed at the same moment
  waits for the first axis's exchange whatever the poll rate. Decide: relax the criterion, or measure it
  against polls only.
- Removing wire-time compensation, restoring tracking on shutdown, or capturing the tracking rate at pulse
  start each makes a test fail.

Differences from the spec text, to confirm:
- `PulseStart` and `PulseRestore` return the requests they submit, so the worker can time and check them.
- A poll is four exchanges (two positions, two statuses), as a real mount needs.
- Acceleration applies to slews to a target and to braking them; rate commands change speed at once.
- A zero-length pulse sends nothing. A failed start is reported to the caller after a restore is sent.
- `Drivers.Tests` also references `Infrastructure`.

Not ported: `spw`, `factorsteps`, `hc`, `gotorate`, `snapport` (nothing needs them yet), and `ISimulatorApi`
(step 6). Axis rate in a poll is measured at parse time; the state service should use sample times (step 6).

## Step 4: Infrastructure

- `MountClock`, `HighResolutionWaiter`, throttling opt-out.
- `MountLink` (section 7, with the section 8 hold-off and the section 15 emergency path), tested against
  `ScriptedTransport` on a fake clock. Removing the drain, the stale-byte check, express priority or the
  motion no-retry rule each makes a test fail.
- `SettingsService` and validation, including one connection per slot.
- Logging (replaced, see above) and startup information.
- J2000 conversion (decision 2026-11-27: ASCOM library). `ICelestialTransform` is in Core,
  `AscomCelestialTransform` in Infrastructure; spec section 4 is updated.

Differences from the spec text, to confirm:
- `ITransport.ExclusiveKey` identifies a device for the connect-time duplicate check; `TransportClaims`
  holds the claims.
- `MountResponse.Flagged` marks a read accepted without its terminator.
- Retries apply to Query, Set and Stop only. Pulse and Raw requests are sent once, like Poll and Motion.
- A failed request abandons the rest of its group.
- During an emergency shutdown only Stop requests are written. If the link thread is stuck past half the
  deadline, the stops are written anyway.
- The default web port is 5050; the spec names none.
- A damaged settings file is copied aside and defaults used; a bad slot does not discard the others; a file
  from a newer version stops startup and is not changed.

Not in this step:
- Serial and UDP transports and `UsbPortResolver` (Phase 1b). The duplicate check therefore compares stored
  adapter and port names, not the port an adapter resolves to.
- The 7.6 slow-polling response to a degraded link belongs to the poll loop (step 6).
- The clock-source display of section 6 belongs to the WebUI (step 7).
- The hold-off estimates a normal exchange as 1.5 times the average round trip. Check this against the
  +/-2 ms pulse target in step 5.
- Throttling opt-out is confirmed set; its effect with no window open is a Milestone 1 check.
- `ASCOM.AstrometryTools` brings `ASCOM.Common.Components` and `ASCOM.Exception.Library` 7.1.2 into the
  server, the same exception package the spike used.

## Pointing layer 2f and the simulator gaps

Committed 2026-11-27. Release build with no warnings; 1,096 tests, three runs without a
failure. Three of them run the whole chain on the real clock (all three mount types) and take about 50 s.
Conform has not run: it needs COM access (step 6). One automated code review (below); none of the earlier steps.

What is there:
- `PointingLayer` (Core): slews, abort, move axis, pier side, tracking, limits and faults, park, unpark, set
  park, asynchronous find home, auto-home, sync, guide pulses, J2000 targets.
- `PointingOptionsFactory` and `PulseControl` (Infrastructure). Slots now save a home position and the
  equatorial system.
- Simulator: mount type, every ASCOM `Can*` switchable (`MountCapabilities` replaces the old driver flags),
  `homesensor`, `homesensorreset`, `capabilities`, and `IHomeSensor` in Core.

Decisions by the owner (2026-11-27):
- `Unpark` during a park is refused; `AbortSlew` is the way to cancel.
- Altazimuth guide pulses are supported.
- Smart drivers are deferred to Phase 2, when one exists to test with.

Differences from GSServer or the spec, and choices made here, to confirm:
- Home sensors: the simulator keeps the true axis angle apart from the position counter, so a sync does not
  move the sensor. The sensors are at the home position unless set otherwise.
- Auto-home is GSServer's simulator search. It checks no limits while searching. A search that ends without a
  trip fails; GSServer can go on to a stale trip position. It is separate from ASCOM `FindHome`.
- GSServer's declination offset for side saddles is an argument of `AutoHome`: German equatorial only, -90 to
  90 degrees (GSServer's dialog offers 0, -90 and 90). It is not saved; the caller passes it (steps 6 and 7).
- On connecting, the position is set only if the mount is parked or both counters read about zero.
- An altazimuth guide pulse moves the tracked target and aims the axes at it over the pulse length (at least
  200 ms). GSServer slews to it.
- A new slew replaces the one running.
- A limit hit stops tracking and both axes. A move-axis command is stopped only when it goes further past a
  limit, so a mount can be moved back.
- Horizon limit: as GSServer, a German mount tracking on the west side of the pier ignores it. GSServer's limit
  options were brought across on 2026-11-28 (see "Limit options").
- A slot with no saved limits has hour angle limits of 0, so a German mount stops tracking at the meridian and
  cannot be moved past it. Conform's move-axis tests may meet this in step 6.
- Slots do not save axis travel. Forks use GSServer's Polar profile (axis 1 +/-115, axis 2 -90 to 90): with the
  geometry's defaults the fork home position was out of reach. Altazimuth uses +/-210 and -10 to 80.
- A slew that misses its target is reported in `LastError` without a fault.
- `MoveAxis(axis, 0)` returns when the axis has stopped. It stops only motion started by `MoveAxis` on that axis and
  restores the earlier tracking, with any rate offsets; it does not end a slew (owner, 2026-12-04).
- ADR rule 1: the layer holds its own per-session locks while a driver waits for replies. The transport has no
  lock. Emergency stop and abort send their stops before taking them. Confirm this reading of the rule.

Code review (2026-11-27, one automated pass over these changes, findings not separately verified by it). Fixed,
each with a test seen to fail:
- A move-axis command that ended an altazimuth slew went on tracking the target from before the slew.
- A guide pulse that would not end left a stop, a fault stop or tracking off half done.
- A pulse fault during a slew, park or home stopped the axes but the motion carried on. It now ends the motion.
- Auto-home took a missed move for arrival. It now fails without setting the counters.
- If tracking could not be resumed after a motion, an axis could be left turning with no limit checks.
- A stop that failed could leave an altazimuth mount tracking an out of date target.
- Find home left tracking on when already at home. Tracking is now refused while finding home.

Left as it is: auto-home gives up with too many restarts after a change of sensor direction without a trip,
without searching the new way. GSServer's `AutohomeSim` does the same. The simulator cannot produce the case.

Not covered by a test: the locking around the start of a guide pulse.

## Starting step 6 (handoff)

Each `MountSession` must:
- build the options with `PointingOptionsFactory`, two `PulseWorker`s whose desired rate is
  `PointingLayer.DesiredRate`, and a `PulseControl`; send `PulseControl.Faulted` to `ReportFault`;
- call `Start` after the driver initialises, and `Update` after every poll. Altazimuth rates are aimed over
  2.5 s, so updates further apart than that overshoot;
- give a position reader that never returns a sample older than the last command: sync, connect and slew
  starts read it straight after commanding the mount (the tests poll the mount on every read);
- save the parked state on `ParkedChanged` and the park position on `ParkPositionChanged`. Guide rates and
  the tracking rate have no event and are not saved;
- map exceptions: `CapabilityException` to not implemented, `MountParkedException` to parked,
  `TargetNotSetException` to value not set, `ArgumentOutOfRangeException` to invalid value, other
  `InvalidOperationException` to invalid operation; report `LastError` when `Slewing` is read.

Disposing the layer stops the mount, tracking included.

Open for the owner: the express-wait criterion of Milestone 1 (see step 5, part 1), and whether to keep the
monitor's unused Alignment category.

Working practice so far: tests first and seen to fail; clean Release build with no warnings and all tests
before reporting; each piece reviewed by the owner and committed only when asked; no Claude co-author line;
GSServer, GreenSwampAlpaca, GS.Point3DWeb and GS.TestHarness are read-only; differences from the spec or
GSServer are listed here.

## Step 6: LocalServer

Plan approved 2026-11-27, with a fourth test project (`GS.Mounts.LocalServer.Tests`, from 6b) and per-user COM
registration for tests, removed after each run.

| Piece | Status |
| --- | --- |
| 6a. State service: poll loop, snapshots, projection, stale data, slower polling on a degraded link | Committed 2026-11-27 |
| 6b. `MountSession`, `SlotManager`, connection registry | Committed 2026-11-27 |
| 6c. COM hosting: GUIDs, registration, class factories, lifetime | Committed 2026-11-27 |
| 6d. The six telescope classes | Committed 2026-11-27 |
| 6e. The six mount API classes and the simulator API | Committed 2026-11-27 |
| 6f. Tray icon; stopping the mounts on crash, sign-out and sleep | Committed 2026-11-27 |
| 6g. Conform Universal and GS.TestHarness against simulator slots | Committed 2026-11-27 |

6a (`MountStateService`, Infrastructure). Release build with no warnings; 1,115 tests, three runs without a
failure. Not code reviewed.
- Changed from the approved plan: the layer's position reader asks the mount directly (`ReadFreshPosition`)
  instead of waiting for the next poll, which could deadlock against the poll thread. Each such read is one
  more poll's worth of traffic.
- Each poll hands its position to `PointingLayer.Update(position, sentTimestamp)`, so limits and altazimuth
  rates need no second read. A poll sent before a sync or other change of the counters is ignored.
- Rates are worked out from sample times. Projection moves the axis angles at those rates; GSServer's
  `SkyPredictor` is not ported.
- Stale means older than five times the present poll interval, or 2 s if longer.
- For 6b: call `Refresh` after every command so that it can be read at once; `Current` and `Read` throw
  `PositionStaleException` before the first poll.

6b (`LocalServer/Sessions`). Release build with no warnings; 1,147 tests, three runs without a failure. Not code
reviewed. Ten of its tests take real time (a serial fault, a lost link, disconnecting a moving mount).
- `IMountDriverFactory` (Abstractions) creates a slot's driver and transport; `SimulatorDriverFactory` keeps
  each slot's controller so that a simulated mount keeps its position between connections.
- `MountSession` connects and disconnects in the order asked, opening the mount for the first client and closing
  it after the last. `MountConnection` builds and takes down the link, state service, pulse workers and layer.
- Disconnecting waits for the queued stops to be sent before closing the link; without that, a slow link
  dropped them and the mount kept moving.
- A serial fault stops tracking and raises a slot fault (spec 7.6 says "resume"; polling resumes, tracking does
  not). A port that cannot be reopened disconnects every client.
- A closed pointing layer refuses every command that could move the mount (`ObjectDisposedException`).
- `PulseWorker.Completed` sends each pulse to the monitor. `ReportPulseFault` is now `ReportFault`.
- The fourth test project is not in spec section 17 or section 4; the layout test lists it.

For 6c to 6e:
- Build `SessionServices` with one `MountClock` (as both clock and time provider) and call `Release` from COM
  finalizers. `Command` runs a layer command and measures afterwards.
- Exceptions to map as well as the layer's: `MountNotConnectedException` (and its
  `SlotNotConfiguredException`) to not connected, `PositionStaleException` to driver exception,
  `ObjectDisposedException` to not connected.
- Control mode, and applying changed settings to a connected slot, are not done.

6c (`LocalServer/Com` and `Hosting`). Release build with no warnings; 1,187 tests, three runs without a
failure. Not code reviewed.
- `tests/Test-Com.ps1` passed on this PC with per-user registration: 64-bit and 32-bit clients created
  telescopes in one process, the server exited after the last release, and nothing stayed registered. It writes
  to HKCU and the ASCOM Profile, so it refuses to run where the server is already registered.
- Not tested: machine-wide registration, self-elevation, and elevated with non-elevated clients.
- New GUIDs are in `Com/ComIds.cs`; the installer needs its own in step 8. The API classes are added in 6e.
- The telescope classes have no interface yet (6d), so late-bound script clients cannot create them.
- Added `/registeruser` and `/unregisteruser`, for tests. An unknown argument is refused.
- A server that COM starts and never uses exits after 30 s.
- Spec 11.4 asks for the generic host here. The services are built by hand in `Hosting/Server.cs`; the host
  comes with Kestrel in step 7. `MonitorLoggerProvider` is wired up then too.
- Monitor settings changes are applied while running.
- Not yet: the language argument is read but unused; the Chooser description is written at registration only
  (a save updates it in step 7); crash and sign-out handlers are 6f.

6d (`TelescopeComBase`, `Rates`, `ActionList`, `AscomErrors`). Release build with no warnings; 1,214 tests,
three runs without a failure. `tests/Test-Com.ps1` passed with a VBScript client, 64-bit and 32-bit, operating a
simulated slot. Not code reviewed. Conform has not run (6g), and no .NET client has operated a telescope through
COM yet.
- All of `ITelescopeV4` is answered. Not implemented: `SetupDialog` (step 7), the `Command*` methods, actions
  (the list is empty), aperture, focal length, and setting `DoesRefraction`, `UTCDate` or the site (the time is
  the computer's; the site is changed on the setup page). `DoesRefraction` reads false.
- Reads come from the snapshot. Positions are refused when stale; `AtPark`, `Tracking` and the rates are not.
- A failed motion makes `Slewing` throw a driver exception until the next motion command, including after a
  synchronous slew that already threw.
- Under API control, motion commands are refused. `AbortSlew`, targets and the settle time are allowed.
- `SlewSettleTime` is new on the layer (0 to 100 s) and is not saved.
- In VBScript the first tracking rate is `TrackingRates.Item(1)`; `TrackingRates(1)` fails. Whether other drivers
  accept the short form was not checked.

6e (`Api.Contracts`, `MountApis`, `SimulatorApi`). Release build with no warnings; 1,240 tests, three runs without
a failure. `tests/Test-Com.ps1` passed: the sample `samples/scripts/MountApi.vbs` ran against a simulated slot from
64-bit and 32-bit VBScript. Not code reviewed. No typed .NET client of the contracts has been tried through COM.

Choices made here, where the spec names members but not behaviour, to confirm:
- Axes are numbered 1 and 2. Angles are mount angles. Step counts are 32-bit, as VBScript cannot take 64-bit ones.
- `AxisStop` ends any slew, park or home and switches tracking off; another axis moving by command goes on.
  Stopping is allowed in every control mode.
- `AxisGoTo` and `AxisMoveSteps` switch tracking off, return once moving, and are refused if the end is past a
  limit. The path there is not checked.
- `AxisPulse` adds a rate to an axis; it is refused if it would end further past a limit.
- Raw commands send the text as given and are not subject to limits. They are logged with their own sequence
  numbers, from 1,000,000,000. The one exception: a driver may refuse text (`IRawCommandGuard`), and the Sky-Watcher
  driver refuses any holding the bootloader command, `:Q`.
- Under ASCOM-only control the API cannot move, send raw commands or reach the driver's extension.
- The simulator API changes the running mount until the slot's settings change.
- Errors are the same ASCOM exceptions the telescopes raise.
- Not all GUIDs are in `ComIds.cs` as spec section 1 asks: the contract interfaces' are in `Api.Contracts` and
  `SimulatorApi`'s in the simulator project, which cannot refer to the server.

6f (`SafetyHandlers`, `WindowsEvents`, `TrayMenu`, `TrayIcon`). Release build with no warnings; 1,253 tests,
three runs without a failure. `Test-Com.ps1` passed with the tray running. Not code reviewed.
- **Not tried for real:** sleep and wake, sign-out, shutdown, console signals, a crash, and clicking the tray
  menu. The handlers are tested with events raised by the tests.
- Ending the process stops every mount through the link's emergency path (500 ms), each slot on its own thread.
- Sleep stops the mounts and refuses commands, stop commands included; waking reconnects, keeps the clients,
  and leaves tracking off. A slot that cannot reconnect disconnects its clients.
- The tray has STOP ALL and Exit, in English. "Open UI" and the setup entries come with step 7, as does
  localisation. The icon is the Windows application icon.

Added 2026-11-27 after the PC slept during a Conform run: while any mount is connected the server holds a
Windows power request, so the computer does not sleep through inactivity (GSServer does the same; the spec does
not mention it). That run also showed the sleep handler working for real: the server logged the sleep, stopped
the mount and refused commands. Waking with a mount connected has still not been seen.

Working practice from 2026-11-27 (owner): each finished piece is committed without waiting, and work carries on
without stopping for review.

6g, Conform Universal 4.6.0-rc.1 against slot 1 as a simulator, per-user registration
(`tests/Test-Conform.ps1`, output in `out/conform`). Release build with no warnings; 1,273 tests.

| Mount type | Errors | Issues |
| --- | --- | --- |
| German equatorial | 0 | 0 |
| Fork (axis 1 travel set to 180 degrees) | 0 | 0 |
| Altazimuth | 0 | 10: slow tracking rates off by up to 1 arcsecond in 10 s |

Found by Conform and fixed, each with a test seen to fail:
- A position measured before a motion ended could be reported as not slewing. Such a sample now reads as
  settling.
- The simulator driver rounded positions to whole steps. It now polls `degrees`.
- An altazimuth mount was still correcting towards its target after a slew had ended. It now closes on the
  target for a second as part of the slew.
- Altazimuth rates worked out from a polled position took no account of its age.
- Slots now save fork and altazimuth axis travel (`AxisTravel`), as Conform's targets at hour angles of 9 hours
  are beyond a fork's default travel.

The remaining altazimuth issues are not a Milestone 1 criterion (slot 1 as shipped is German equatorial, with no
errors). The hour angle limits for these runs were 20 degrees; with the default of 0 Conform has not been run.

GS.TestHarness (`tests/Test-Harness.ps1`: tier 1, motion, SetPark and extended checks, from a temporary clone,
reports in `out/harness`) passed 233 of 233 against slot 1, and German equatorial Conform was then still at no
errors and no issues. Release build with no warnings; 1,277 tests. The harness's first run found two problems,
fixed:
- Rate offsets still read non-zero at the lunar, solar and King rates. Leaving the sidereal rate now clears them.
- `DoesRefraction` was not implemented. It reads false; setting it is not implemented.

## Step 7: WebUI

Built in pieces, each committed when finished (owner, 2026-11-27).

| Piece | Status |
| --- | --- |
| 7a. Web server, layout, overview, STOP ALL, night theme, tray "Open UI" | Committed 2026-11-27 |
| 7b. Mount dashboard | Committed 2026-11-27 |
| 7c. Slot setup, `SetupDialog`, Chooser description | Committed. Its tests were written with the code and not seen to fail first. |
| 7d. Server settings | Committed |
| 7e. Logs | Committed |
| 7f. The five languages | Committed |

7a. Release build with no warnings. Not code reviewed, and not looked at in a browser by a person.
- The server project now uses the web SDK. Blazor's script is only collected for `Exe` projects, so a build step
  calls the server `Exe` while that happens; a test checks the program built is still windowed.
- Kestrel listens on 127.0.0.1 only. If the port is in use the mounts are still served and the error logged.
- An open browser keeps a COM-started server alive (spec 11.5). `MonitorLoggerProvider` is now wired up.
- The web host is separate from the rest of the server, which is still built by hand rather than on the generic
  host.
- Strings are in `Localization/Strings.resx`, English only until 7f. The tray menu is not localised yet.
- The side bar lists the slots without links until their pages exist.

7b (`/mount/{slot}`). Release build with no warnings; 1,311 tests. A headless browser connected a simulator,
switched tracking, held and released a direction button, closed its tab with the button down, pressed STOP ALL
and disconnected, all as expected. Not code reviewed; its tests were written first but could not run until the
code existed, so only the two faults found afterwards had tests seen to fail.
- The interface is one client of a slot, shared by all browsers. It may command in any control mode.
- A held direction button is released when the page closes or the browser's connection drops: Blazor keeps a
  page whose browser has gone for some minutes. A network that fails silently takes about 30 s to be noticed,
  which matters once LAN access exists (Phase 2).
- Targets are typed as decimal hours and degrees. The guide buttons send 0.5 s pulses.
- Spec 13.1 puts the control mode on the dashboard: it is shown there and set on the setup page (7c).
- ASP.NET messages below Warning are no longer logged.

Code review of 6a to 7b (2026-11-27, one automated pass). Ten findings, all confirmed and fixed, each with a
test seen to fail. Release build with no warnings; 1,329 tests.
- The mount stood untracked for the settle time after a slew.
- A German axis could be sent turns away by the mount API. A move now goes at most a half turn, within one turn of
  zero.
- A COM-started server could exit while the dashboard held a tracking mount.
- STOP ALL could wait behind a command from the same page. Page commands now run off its dispatcher, and button
  moves are sent in order.
- Raw commands got through while the computer was going to sleep, and a command overtaken by sleep could leave the
  mount moving.
- A web page elsewhere could reach the interface by giving its own name this computer's address. Only localhost
  names are served.
- A server started while the last was closing exited at once. An embedded start now waits up to 30 s.
- `Slewing` read false while axes were still braking after a stop.
- A sync showed as a huge axis rate.

## Settings, as the owner specified them (2026-11-27)

Instructions: `docs/specs/settings.md`. Built, with the tests seen to fail first. Release build with no warnings;
1,407 tests. The setup page was checked in headless Edge.

- The file layout follows the instructions and is schema version 1. Nothing had been released and no
  `settings.json` existed on the owner's PC, so there is no step from the earlier layout.
- Kept beyond the listed slot fields, because GSServer's behaviour needs them: `homePosition`, `equatorialSystem`,
  `syncLimitDegrees`, `axisTravel`. `atPark` and `trackAfterUnpark` are inside `park`.
- An update that cannot be accepted is refused and changes nothing. Only loading resets values to defaults.
- A reset value is logged and does not raise the Overview warning; damaged, newer and unmigratable files do.
- Live under a connected mount: site, horizon, meridian and sync limits, guide rates, poll intervals, control mode,
  raw commands. During a motion they wait until it ends. A site in the other hemisphere waits for the next
  connection, as the mount's angles run the other way there; removing the site leaves the one in use.
- A guide rate a client has set survives a save unless the saved rate changed.
- All simulator fields are locked while connected.
- `MountApi` writes no settings. `SetPark` and parking still save the park position and state, as ASCOM requires.
- For step 8: the installer never installs, overwrites or deletes `settings.json`; uninstall keeps the folder unless
  the unchecked "remove settings" task is chosen.
- `/settings` (server section, with the restart notice for port and LAN) is step 7d.

The GSServer import that was to follow is recorded below.

## Import from GSServer, as the owner specified it (2026-11-27)

Instructions: `docs/specs/gsserver-import.md`.

### GSServer's settings stores (read from its source)

All are .NET Framework `ApplicationSettingsBase` classes, saved by `GSServer.SaveAllAppSettings`. User-scope values
go to `%LocalAppData%\<company>\GS.Server.exe_Url_<hash>\<version>\user.config`, as
`configuration/userSettings/<section>/setting[@name]/value`; defaults are in `GS.Server.exe.config` beside the
program.

| Saved by | Section | Settings |
|---|---|---|
| `Properties.Server` | `GS.Server.Properties.Server` | 45, user |
| `Properties.SkyTelescope` | `GS.Server.Properties.SkyTelescope.<SettingsKey>`; the key is the mount type, `algGermanPolar`, `algPolar` or `algAltAz`. Older versions had no key | 149, user |
| `Properties.Gamepad` | `GS.Server.Properties.Gamepad` | 31, user |
| `Properties.Alignment` | `GS.Server.Properties.Alignment` | 8, user |
| `Settings.Settings.Save` | saves `Properties.Server` again | |
| `Shared.Settings.Save` | `GS.Shared.Properties.Monitor` | 21, user |
| (not in `SaveAllAppSettings`) | `GS.Server.Properties.Profile`: `Current` is the mount type in use | 3, user |
| (also) | `GS.Server.Properties.Focuser` | 6, user |
| Mount type defaults | `applicationSettings/GS.Server.Properties.Profiles.AltAz`, `.Polar`, `.GermanPolar` in the program config | 24 each, application |

Formats: numbers invariant; `BaudRate` is an enum name such as `ps9600`; `Port` is `COMn` or `address:port`;
`ParkPositions` is JSON `[{"Name","X","Y"}]`, in application axis angles for German and altazimuth mounts and as
azimuth and altitude (negative azimuth: through the pole) for a fork; `GuideRateOffsetX/Y` are fractions of the
tracking rate; `HourAngleLimit` is degrees.

### What was built

20 tests, seen to fail first, on fixture configs in `tests/GS.Mounts.Infrastructure.Tests/GsServerFixtures` that the
tests arrange into folder trees. GSServer's own `App.config`, copied, was read without a rejected value and the page
was checked in headless Edge. **Correction:** this first said that no GSServer settings existed on the owner's PC; the search that found none
was faulty. The server's session log shows the owner importing from a real GSServer `user.config` on 2026-11-28
(UTC): site, park positions, guide rates, connection and limits. Those park positions have not been checked against
the mount.

Choices and limits:
- Values are looked for in: the current mount type's section; that type's profile in the program config; the
  program config's user defaults. Other mount types' sections are not read, and the report says so.
- Imported: site; park positions and the selected one (turned into this server's axis angles for the slot's
  hemisphere); guide rates (sidereal fraction to degrees a second); port or address and speed; meridian limit
  (German), horizon, sync limit, axis travel (fork and altazimuth).
- No field here yet, so reported as not imported: minimum pulse durations, backlash, declination pulse as GoTo, home
  position (not asked for). PPEC, encoders and the advanced command set import only into a driver with fields
  `pPec`, `encoders`, `advancedCommandSet`; the simulator has none.
- A USB adapter is not identified: there is no adapter picker until a serial driver exists. The COM port is saved as
  `fallbackPort`.
- Park and limits are blocked when the slot is set to a different mount type from GSServer's.
- "Browse for user.config" is the browser's file chooser, so such a file has no known path or version in the log.


## Step 7d: server settings page (2026-11-27)

`/settings`: language, web port with the restart notice, monitor switches (applied at once), and the clock with its
difference from the Windows clock. Network access is shown and disabled: LAN mode is Phase 2, so nothing here
enables it. The chosen language takes effect with step 7f. Tests seen to fail first.

## Step 7e: logs page (2026-11-27)

`/logs`: the live monitor (sorted by the performance counter) or one log file, filtered by slot, category and level,
with a view of mount traffic only. The newest 500 matching entries are shown and the rest counted. A file is read
when chosen or reloaded; only the server's own logs can be read. Tests seen to fail first.

## Step 7f: five languages (2026-11-27)

en-US, de-DE, fr-FR, it-IT and zh-CN for the pages and the tray. The saved language applies when a page is next
loaded; the tray takes it when the server starts. `--lang` on the command line holds for that run over the saved
one. Tests seen to fail first.

- Where GSServer has the same text its translation was the starting point; wrong or untranslated ones were replaced.
  The translations are otherwise the assistant's.
- Still English: messages built outside the pages (refusals from the settings service and the view models, the
  GSServer import's field names and notes, the logs, ASCOM errors) and the names of monitor devices, categories and
  types.
- Fixed on the way: a driver number saved as 3.5 showed as such and saved as 35 where the comma is the decimal
  point, and saved switches did not show in their lists.

## Owner's changes while the sites manager was begun (2026-11-27)

- A driver switch left to its default shows True and offers no "Default"; nothing is saved for it.
- The meridian limits are labelled "Flip Angle East of meridian" and "Flip Angle West of meridian".
- Guide rates are entered as a percentage of sidereal, with the degrees a second shown beside it. The file and ASCOM
  still use degrees a second. The GSServer import preview shows both.
- The largest sync is chosen from a list: 20 to 60 degrees, 30 unless chosen, or "No limit", which is what
  GSServer's switch gives. A saved value outside the range returns to 30 and is logged.
- The flip angles are chosen from lists of 0 to 45 degrees and are 15 where nothing is saved, which the mount now
  uses too (it was 0, so tracking stopped at the meridian). The lowest altitude is a list of -45 to 45 degrees or
  "No limit" (saved as -90).
- The moving poll interval is a list of 50 to 250 ms in tens, 50 by default. The file still takes 10 to 500, as
  Milestone 1 runs six slots at 10 ms; a saved value outside the list is shown in it.
- A new slot's control mode is "ASCOM only" (it was shared): the mount API can read it and not command it until the
  mode is changed. Slots already saved keep theirs.
- The simulator's mount type shows German polar where nothing is saved, and its number boxes show the values in
  use: fastest rate 4, acceleration 2, latency 2 ms, jitter 1 ms. Nothing is saved for a field left alone.
- Home sensors are no longer on the setup page: the server asks the mount, as before. The simulated mount still reads
  `homeSensor` from its driver settings, true unless the file says otherwise, so tests can build a mount without.
- The setup page offers a slot with no driver the Simulator, and a slot with no name "Mount n". Neither is saved
  until Save is pressed, so a slot stays "not configured" until then.
- The notes on the poll intervals and the guide rates are tooltips.
- Guide rates are chosen from lists of 0 to 100 %, showing 50 where nothing is saved. The file accepts 0 to the
  sidereal rate, so 0 is now allowed and faster than sidereal is not. A saved value between the steps is listed too.
- Latitude and longitude show degrees, minutes and seconds under the box, which holds decimal degrees; either form
  can be typed. (The owner had the decimal figure removed from the line under the box.)
- Settings are schema version 2: a slot's site is a link or its own values (`docs/specs/sites.md`).

## Observing sites manager, as the owner specified it (2026-11-27)

Instructions: `docs/specs/sites.md`. Built, with the tests seen to fail first. Settings are schema version 2;
`JsonStore<T>` now carries both files.

Choices and differences:
- Coordinates are entered in decimal degrees and shown in degrees, minutes and seconds below, as the owner asked
  later. Degrees, minutes and seconds typed into a box are still read and turned into decimal degrees.
- Writing a site property with the value already in force changes nothing, so an application that writes the site as
  it connects leaves a linked slot linked.
- ASCOM gives no client name: the dashboard notice says "ASCOM client n". The notice lasts until the slot is linked
  again or the server restarts.
- A client's elevation must be within ASCOM's -300 to 10000 m; a saved site may be -500 to 10000 m.
- A change across the equator waits for the mount's next connection, as for any site, so a client that writes one
  reads the old value until then.
- A sites entry that cannot be used stays in the file, and no id in the file or linked by a slot is given out again.
- The driver settings heading names the driver.

The GSServer import links the slot to a saved site within 0.000001 degrees and 1 m of the imported place, and
otherwise creates "Imported from GSServer", numbered if the name is taken.

## STOP MOUNT removed; Abort acts at once (owner, 2026-11-28)

- The "STOP MOUNT n" button under the name is gone, from the mount page and the hand control window. Its code and words
  are removed. **No button now stops one mount's tracking at one press**: Actions' Stop and the pad's Abort end motion
  and leave tracking on; STOP ALL stops every mount, tracking too.
- The pad's Abort no longer asks. The other stop buttons still do.

## Settings files (owner, 2026-11-28)

Each mount's setup page and the Settings page export their saved settings as JSON and import such a file, after asking.
A mount's file goes into any slot; it is refused while that mount is connected, and does not say whether the mount is
parked. A saved site travels as its values and name, and is linked again where one of that name has the same values. The
server's file leaves out the access code; the code and LAN access are never taken from a file. The section is headed
**Mount Settings** on a setup page and **Settings file** on the Settings page.

## Coordinates on the 3D view (owner, 2026-11-28)

As GS Point3D Web: Individual, a panel Left, Right, Top or Bottom, or Button only (the default), with each coordinate
(ticked by default) tickable, the mount state (unticked) chosen apart from the layout with each of its parts
tickable, and Ra in hours (default) or degrees; double-click Ra
switches. A Connect / Disconnect button is part of every layout. Figures are formatted by the page's own `CoordinateBarViewModel`.
The back also has its **Camera** section: the saved view's rotation, tilt, zoom and pan, with Save current view, Reset
to saved view and Clear saved view.

## Alerts (owner, 2026-11-28; spec 13.5)

`AlertService` (last 500 in memory, each new one logged; every other Error entry of the monitor becomes one, as there
is no Serilog), `AlertWatcher` for lasting conditions, header badge and panel, `/alerts` with CSV, messages in the
corner, menu dots, tray picture, tooltip, notifications and menu entry. A mount's fault alerts resolve only on seen
recovery (no fault, at rest, tracking or parked; the link's once it answers), never on disconnect, so one can stay
until acknowledged. A crash stop is Critical; sleep and sign-out are Warnings.

## Notices (owner, 2026-11-29; docs/specs/notices.md)

Alerts grew into Notices: an Information level; events beside lasting conditions; quiet notices for what a page
refused; a menu entry with the unread count; `/notices` grouped by mount with Unread and All (`/alerts` redirects);
`notices.json` in the data folder, kept across restarts and in support packages. Code names stay `Alert*`. **Build
specification section 13.5 awaits updating to match.** Not yet seen by hand: marking read by clicking, the light
themes, and the tray.

## Review fixes (2026-11-28)

A limit's park is dropped if any stop overlaps or follows it, axis stops included; a hand move answers only for what
its own axis does, tracking on the other keeping its allowance and actions; limits that park at a position follow its
rename, and a name that matches none is refused; the monitor runs without logs if its folder cannot be used.

## Support snapshots and data folder override (owner, 2026-11-28; spec 14.1.5, 14.1.2, 11.2)

- `SnapshotService`: `Documents\GS.Mounts\Latest` and `BackupSettings\{stamp}_{trigger}` (20 kept), triggers startup,
  save (5 s debounce), migration, shutdown, support; access code hash stripped. `Create support package` takes a
  support snapshot, then zips Latest and two days of logs.
- `/datadir "<path>"`, or `datadir.override` for a COM-started run (`DataLocation`): everything, logs in
  `<path>\Logs`. A bad override runs on defaults and writes nothing. No snapshots with an override.
- `/simulate-all` (`ServerData.Simulated`): no settings or sites file is written, and no snapshots are taken.
- Tray **Support** submenu: package (no separate copy button, there or on the Settings page), and with
  **Changed 2026-12-29:** these entries are now on the Developer card of the Settings page, and the tray keeps only use
  my own data (docs/specs/settings.md). As first built: with
  **Show developer options** (`support.json` in the usual folder, off by default): use support data, recent folders (5), simulate all (line 2 of `datadir.override`), use my
  own data; then Restart now? (clean shutdown, started again with only the language argument).
  **Differs from the first support spec, to confirm:** `datadir.override` is now read by every run, not only
  COM-started ones, since the restart is not `-Embedding` and "Later" must apply on the next start. The command line
  still comes first.
- `EnvironmentFile`: `GSSEnvironment{date}_{time}.txt` in the log folder at each start, GSServer's sections (WPF
  replaced by the screens, an ASCOM line added), names masked, three kept; the newest goes into a support package.
- Backups: `name.json.bak` is the previous save (used first for recovery); `name.vN.bak` before an upgrade, three kept.

## Log folder (owner, 2026-11-28)

All logs go to `Documents\GS.Mounts` of the person running the server (`Server.LogFolder`), no longer
`%ProgramData%\GreenSwampMounts\Logs`; settings and sites stay in ProgramData. Old logs are not moved.

## Limit options (owner, 2026-11-28)

`LimitActionSettings` on the slot, in Setup's Limits section: limits on, meridian tracking limit (0 to 15 degrees),
what tracking does at the meridian (or axis) and horizon limits (stop, nothing, park at a saved position), whether the
horizon limit applies to slews, and axis travel. The defaults behave as before. Actions apply to tracking; a move by
command into a limit always stops unless limits are off. A park started by a limit is dropped if a stop or abort
arrives first, and its position becomes the chosen one. Not done: the GSServer import does not yet bring these across
(it still folds the two horizon switches into the lowest altitude).

## Charts and Snap (owner, 2026-11-28)

**Charts** and **Snap** are flip cards with every option on the back, each on a tab of the connect bar and able to
open in a window of its own. They replace the mount page's guide pulse card. The bar (`MountBar`, also on the setup
tab, unless an application is waiting for it) is Connect, the clients, then Main, Charts, Snap, 3D Model, Setup and
Stats; the control mode is no longer shown there. Main has Actions, Hand control, Gauges (GSServer's RaDec and AltAz gauges, `Gauges` and `GaugesCard`) and the 3D model; Stats the
communications statistics. The tab is in the address (`?tab=`); Setup keeps `mount/{slot}/setup`, which applications are sent to, but is a tab of the mount page (`SlotSetup` is drawn by `MountDashboard`), so charts go on gathering behind it. While the mount is not connected, by anyone, only the Setup tab is offered, over Green Swamp's moon (`wwwroot/images/moon.jpg`, from greenswamp.org). The Actions card has **Mount info** (GSServer's dialog; `IMountInformation` on a driver). It also has **Flip SoP** (Flip Polar, Flip Az), as GSServer, which asks first and sets the side of pier.

- **Charts** is GSServer's Plot and Pulses tabs: `ChartsViewModel` gathers while the window is open, keeps what was
  measured (so a change of scale redraws it) and `ChartDrawing` writes SVG; no charting library. Left out: GSServer's
  quality, animation and smoothing settings, and its chart-file replay logs; logged points go to the monitor as Data.
- **PHD2**: `Phd2Client` (guide steps, pixel scale, dither and settle), `PhdFeed` per slot.
- **Dec backlash** (`DecBacklashSteps`, 0 by default): a declination guide pulse that reverses is lengthened, in the
  pointing layer. Not applied to altazimuth mounts, as GSServer.
- **Snap**: `ISnapPorts` on a driver, `SnapSequencer` owned by the connection, so sequences end on disconnect and sleep
  but not when the window closes, and not on Stop All. Simulator only so far: the Sky-Watcher driver, when written,
  needs GSServer's `:O` command (`:X` on the advanced set). The ASCOM raw command `:O` is not offered.

## Windows broken out (owner, 2026-11-28)

The Actions, hand control, coordinates and 3D windows are headed by the Chooser name alone ("GS Mount 1"),
without the ProgId and details.

## Review of the 3D view, voice and settings files (2026-11-28)

All 8 findings fixed: the 3D view follows a change of theme; a failed model or change is retried and its message
clears (`Model3DSync`); a mount not connected is drawn at home; a refused command says "error" without ending a slew's
announcements; waking says nothing unless the reconnection fails; the setup page
notices connections made elsewhere; an imported site keeps its name.

## 3D view, from GS Point3D Web (owner, 2026-11-28)

A **3D Model** card beside the hand control on a mount's page, and in a window of its own (`/mount/n/model`). The viewer,
Babylon.js bundle (Apache 2.0), models, compass pictures and backgrounds are copies in `WebUI/wwwroot/model3d`; the
choice of model and the pose (`WebUI/Model3D/Model3DScene.cs`) are ported from its `Model3D.cs` and `Axes.cs`.
Choices are per mount (`model3d` in the settings), on the back of the card, saved as made, with the viewpoint.
The owner chose this over a section on the setup page, which was removed (2026-11-28).
Not ported: coordinates over the model (the page has its bar), a picture of one's own as background.
A mount not connected is drawn as German equatorial and does not move.

## Top bar across the window (owner, 2026-11-28)

As in GS Test Harness, the top bar spans the window, with the name and version at its left; the menu and page are
beneath it. The menu is headed **Menu**, with arrows beside it that collapse it. Sites, Settings and
Logs take the window's whole width. `theme.js` measures the bar so that the menu stays just under it.

## Voice prefix (owner, 2026-11-28)

The Voice card has **Prefix**, said before each announcement and by Test voice. `voicePrefix` is null for the usual
(the slot's number), empty for nothing, or up to 20 characters.

## Voice names the mount by number (owner, 2026-11-28)

Every announcement, and **Test voice**, begins with the bare number ("1, connected"); the mount's own name is no longer spoken.

## Tray icon (owner, 2026-11-28)

The notification area shows GSServer's Green Swamp icon (`LocalServer/Resources/greenswamp.ico`), not Windows' blank one.

## Voice areas (owner, 2026-11-28)

Spoken announcements now cover the pages' buttons, in ten areas ticked under **Announce** in a mount's Voice card
(`voiceMuted` lists the unticked ones; empty by default, so all are spoken). The master switch is still off by default.

| Area | Spoken |
|---|---|
| Connection | the mount opening and closing (not a further client joining) |
| Slewing | slews, completion, abort, stop, spiral new, in, out, clear |
| Tracking | on, off, rate |
| Park and home | parked, unparked, park set, chosen, saved, deleted, home, auto home |
| Hand control | direction, move rate, one click, flips: page buttons only |
| Guide pulses | guide buttons (once a press) and pulse rate: page buttons only |
| Sync and pier side | synced, pier east and west |
| Errors | faults, failed slews and commands refused on the mount's pages |
| Limits | an axis limit passed or reached, said "limit" (its own area since 2026-12-07, so that errors can be muted and it still heard) |
| Setup | saved, imported, reset to defaults |

Silent: theme, text size, breakout, help, dialog openers and Cancel, Sites, Logs, Settings page, STOP ALL's button itself
(each mount still says "stop").

A master switch, **Voice on for all mounts** (server settings, on by default, 2026-12-07), silences every mount at once without
changing any mount's own voice settings. Beeps are not affected.

## GPS with no serial port (owner, 2026-11-28)

The GPS dialog says **No serial ports found** when Windows reports none. The list is read each time the dialog opens.

## Reset to defaults (owner, 2026-11-28)

The Move rates, Pulse rates and driver settings dialogs have **Reset to defaults**. It fills the boxes only: Save keeps
the values and Cancel undoes it. Driver fields locked while connected are left alone.

## Coordinates bar and slot label (owner, 2026-11-28)

On a mount's page and in the coordinates window the Chooser name, ProgId and details are on one line above the
coordinates bar, all in one size of the monospace face with the name bold, close under the top bar; the bar is as wide as the window. The window now follows its content's height only.
The simulator talks through no port, so none is shown for it; a port left in its settings is kept.

## Second review of the whole codebase (owner, 2026-11-28)

`/code-review xhigh` over the working tree before `711559b` gave 16 findings; all but the old voice choice are fixed.
Among them: a mount left tracking when disconnected during a serial fault (questions now wait out the recovery, and
closing does too); an abort that waited between its two axes; a one-click move losing its hold; a refused spiral command
leaving tracking on; a second sleep during a wake; one mount's volume applied to another's announcement (each is now
speech markup with its own voice and volume). A half-done equatorial sync still leaves tracking off, as designed, and now
raises a fault saying so. **Register server** removes this user's own registration once the one for all has worked.

## Review of the whole codebase and screen changes (owner, 2026-11-28)

`/code-review xhigh 4b825dc..b342a1e` gave 25 findings, 13 important; all were changed in code. The main changes of
behaviour: a stop is watched until the axes report rest and sent again meanwhile; a failed rate change stops the mount;
after a serial fault the stop is sent again once the line is open, nothing else queued is sent, and a mount that does not
confirm it is disconnected; `SetPark` on a parked mount is refused; an import of park positions or a site waits for a
mount to stop.

Screen changes the owner asked for the same day:

- **Slot labels (spec 13.1):** "GS Mount N", the ProgId (with a copy button on the mount and setup pages) and name,
  driver and port, from `SlotLabel`, which registration also uses. **This replaces** the Chooser names "GS Mounts N"
  below. A mount with no name of its own is saved with none.
- Setup: Guide rates and Voice have cards of their own; Name heads the first card. Voice, volume and **Test voice** are
  per mount and left the Settings page; voices are listed once each. An earlier server-wide choice is not carried over.
  A named mount is announced by its name.
- Monitor settings moved from Settings to a dialog on Logs.
- Settings has **Register names again**, which writes the six telescopes to the ASCOM Profile (not the COM
  registration).
- Then one **Register** button opening a dialog: the person chooses the Chooser's names only or `/register` elevated;
  what the check finds needed is chosen to start with. **Check registration** opens a dialog with the ASCOM and Windows
  records. This replaces the two buttons and the report on the page. A note shows without administrator rights.
- The section is headed "ASCOM and Windows registrations". **Register** is refused, by the server too, while any mount
  is connected (owner chose registration only; other saves work as before).
- **Check registration** compares Windows' classes (both views) and the ASCOM Profile with the running server. It only
  reads; a difference outside the Chooser needs `/register`.
- Header: **STOP ALL MOUNTS**, and A− / A+ text size (80 to 160 %).
- Breakout windows for Actions and the coordinates bar; all such windows follow the text size, with a zoomed browser too.
- Translations done and the help guide written in German, French, Italian and Chinese.
- Every page and dialog is drawn at the mount page's three quarters (dialogs followed on the owner's later word).
- Actions' button reads **Stop** again (it was briefly "Stop All"), still asking first.

## Actions' Stop stops one mount, tracking too (owner, 2026-11-28)

The Actions card's **Stop** is now an emergency stop of that mount alone: slewing, moving and tracking, whoever
connected it. It is never disabled, parked or not. This replaces the second sentence of the first bullet above. First
asked to act at one press, then the owner added the confirmation ("Stop Mount n, including its tracking?"). The pad's
Abort still leaves tracking on and does not ask.

The owner then had the button labelled **Stop All**, and chose that it still stops this mount only (not every mount, as
the header's STOP ALL does). The pad's Abort stays as it is.

## Third code review (2026-11-28)

The owner asked for a deep review and every recommendation fixed. `/code-review xhigh 0051bc2..HEAD` gave 27 findings;
all were changed in code, with tests where the fault could be reached by one. Among them: a mount able to move again
after Abort; fast guide pulses passing limits; a park position changed during a park; the STOP ALL question cut off;
the spiral search freezing the page's Abort; one mount's pad switches following to another. Also, announced as an abort,
a slew ended by stopping one axis. What remains is in `OPEN-ITEMS.md`.

## Voice announcements (owner, 2026-11-28)

- Per mount (`voice`, off by default), on its setup page; voice and volume (GSServer's 50) on the Settings page with a
  test button. Spoken on the server's computer by System.Speech, each prefixed "Mount n".
- From GSServer: parked, unparked, tracking on and off, the four rates, slewing to coordinates, park and home, slewing
  complete, home, pier side, abort, stop, synced, park set, error.
- Not ported: spiral search messages, limit warning as its own phrase (a limit says "error"), hand control speed, PEC,
  alignment, gamepad and mouse-lock messages, and a server-wide on/off (the mounts' switches serve).
- A held direction button says nothing. The Windows synthesiser has not been heard: tests use a stand-in.

## GPS (owner, 2026-11-28)

A GPS button on the observing site reads a serial NMEA receiver (ported from GSServer GpsHardware; package
System.IO.Ports added). Differences: a sentence with no fix is ignored, a line is bounded, RMC leaves the elevation,
and **GSServer's option to set the computer's clock is not ported**. The serial port code has not been run against a
receiver.

## Site temperature, refraction, tracking rates, sync switch (owner, 2026-11-28)

- Sites and a slot's own site have a temperature (default 20 °C as GSServer, -50 to 60), shown in °C or °F; the unit is
  one choice per browser. The GSServer import takes `Temperature`.
- Refraction per slot, **on by default (owner's choice)**, ported as GSServer's: it only affects conversions from and to
  J2000, so **with topocentric coordinates, the default, nothing changes**. `DoesRefraction` reads true for a J2000 slot
  with it on; ASCOM still cannot set it.
- Base tracking rates per slot (GSServer's defaults, 10 to 20 ″/s), applied live. Guide-rate percentages and ASCOM rate
  offsets keep the standard sidereal constant.
- "Sync limit on" switches the existing largest sync.
- **Left out on the owner's choice:** encoders, alternate PPEC, GoTo Dec pulse and full current, until a Sky-Watcher
  driver exists.

## Setup dialogs (owner, 2026-11-28)

Move rates, pulse rates and the driver settings are dialogs opened from a "Rates and driver" card. A dialog's Save saves
the page and closes if accepted; Cancel puts its own boxes back.

## An X on notifications (owner, 2026-11-28)

Every message box on every page and dialog has an X. A closed refusal or "Saved" is forgotten, so the next one shows.
A closed fault or "position stale" stays away while it is the same, and returns if it changes or comes back after
clearing. Field errors on the Sites form and the Overview's fault column are not boxes and have none.

## Setup cards all as tall (owner, 2026-11-28)

Every card on a mount's setup page is as tall as the tallest, in every row. The driver settings across the foot keep
their own height.

## Setup page size (owner, 2026-11-28)

A mount's setup page is drawn at 75 %, as its mount page is. The pulse chart has even columns, so values are not cut off. Sites, Settings, Logs and the Overview keep full size.

## Abort in the pad, window size, narrower menu (owner, 2026-11-28)

- An Abort button in the middle of the direction pad, the same stop as Actions' Stop, asking first like every stop.
- The hand control window sizes itself to its contents (name, stop button, card) and follows them. A browser may hold a
  window to a minimum size, and ignores this for a tab.
- The left menu is as wide as its icons and words, up to the old 230 px; a longer mount name is cut short.

## Park positions on the setup page (owner, 2026-11-28)

The park card moved from the mount page to a "Park" card on its setup page, with the park position and Track after
unpark. Changes to positions are saved at once; the two settings with the page. The mount page keeps the names beside
Park and Unpark. This replaces the first bullet of the entry below.

## Park card (owner, 2026-11-28)

- A "Park positions" card adds, edits and deletes the slot's named positions (axis angles) and holds "Set park here",
  which left the Actions card. "Use current position" fills the angles from the mount.
- Actions has the list of names above Park and Unpark; it chooses the position (the same setting as on the setup page).
  It is disabled while parked, and a choice is refused during a slew, since it would not apply until the slew ended.
- Names are 1 to 64 characters, unique whatever the case; angles within 360 degrees, and within axis travel for a
  connected fork or altazimuth mount. **A German mount's typed angles are not checked against collisions.**
- A parked mount's chosen position cannot be changed, renamed or deleted.

## Hand control window (owner, 2026-11-28)

An icon at the top of the Hand control card opens `/mount/n/hand`: the hand control, the mount's stop button and, when
not connected, Connect. The card is now one component used by both. Each window keeps its own one-click state; the
switches are read when it opens. `OpenHandWindow` waits for translation.

## Translations wait (owner, 2026-11-28)

The owner: "do the translations later". The words added since the header work are English in every language. They are
listed in `AwaitingTranslation` in `LanguageTests`, which leaves them out of its count of untranslated words; empty that
list when they are translated. The help guide waits too.

## Spiral search dialog (owner, 2026-11-28)

"Like the old one": GSServer's Spiral Search window as a dialog opened from the Actions card (the owner moved the button
there; the panel in the hand control is gone). In, Out, Abort, New, Clear, Calculate; width and height in arc seconds
(4800); Limits On; the 7 by 7 map with N, S, E, W, the path, visited and current points, the distance and go-to on a
click; the field of view calculator with GSServer's figures (3460 and 57.3, whole seconds). Not remembered after leaving
the page. The dialog covers STOP ALL; Abort in it stops the mount, after the usual question. New words to translate.

## Version and mount state moved (owner, 2026-11-28)

The version is at the foot of the left menu, which now stands the height of the window. The mount state, pier side and
UTC are under the coordinates again; the status bar keeps the axis angles and motion.

## One click, direction switches, spiral search, equal heights (owner, 2026-11-28)

- **One click** (GSServer "One Click Start"): a click starts, the next on any direction stops. Also ended by Stop,
  STOP MOUNT, unticking, leaving the page, a lost connection or a refused move. **The mount keeps moving with nothing
  held**; after a stop from elsewhere (STOP ALL, a limit) the next click only clears the button.
- **Flip E/W, Flip N/S** (as GSServer): the pad only, not the guide buttons. All three are kept per browser per mount.
- **Spiral search**, ported from GSServer SkyTelescopeVM: 49 points, 80' steps by default (4800"), tracking turned on,
  no meridian flip, a new spiral once outside its reach. As GSServer, the right ascension step is not widened towards
  the poles. Kept by the page, so leaving forgets it. GSServer's point map, go-to-point and camera calculator are not
  ported.
- The Actions and Hand control cards are the same height.
- New words to translate later: `OneClick`, `FlipEastWest`, `FlipNorthSouth`, `SpiralSearch`, `SpiralOut`,
  `SpiralIn`, `SpiralNew`, `SpiralWidth`, `SpiralHeight`, `SpiralPoint`.

## Diagonal hand control buttons (owner, 2026-11-28)

The four corners of the pad move both axes at the chosen rate while held. A corner is disabled unless both axes can be
moved, and if either axis refuses, the other is stopped. The two commands go one after the other, not at one instant.

## Text sizes (owner, 2026-11-28)

The header, left menu and status bar use the Communications Statistics' sizes: 0.7125 rem (11.4 px) for text, 0.8625 rem
for the menu title. The status bar no longer shrinks with the window; in a narrow one it scrolls sideways.

## Size and wording (owner, 2026-11-28)

The mount page is now at 75 % (replacing 50 %). The header's count reads "Total Clients:", and "Link statistics" is
"Communications Statistics".

## GoTo dialog (owner, 2026-11-28)

The Target card is gone. Actions has a GoTo button that opens a dialog with the target and Slew, Sync and Cancel. It
closes when a command is accepted and stays open with the reason when refused. Enter does not slew.

## Mount page at half size (owner, 2026-11-28)

Everything on a mount's page, its status bar included, is drawn at 50 %. The header, the menu, other pages and the stop
questions keep their size. The figure is `.mount-page { zoom: .5 }` in app.css, with the status line's font size.
Text is then about 6 to 8 px.

## Status bar on one line (owner, 2026-11-28)

State and axis positions share one line. The text shrinks with the window; in a very narrow window the line scrolls
sideways instead of wrapping (this replaces the wrapping asked for earlier).

## Hand control (owner, 2026-11-28)

The Move card is headed "Hand control" and its move rate sits above the arrows. The German, French, Italian and Chinese
words are in with the other translations.

## Guide pulses in degrees, timed, repeating (owner, 2026-11-28)

Replaces the percent-of-sidereal pulse list of earlier the same day.

- Each mount has ten guide pulses (`guidePulses`): rate in °/s (above 0 to 20), duration (1 to 30000 ms) and interval
  (0 to 60000 ms), edited as a chart on the setup page. Defaults: the move-rate defaults, each 1000 ms and 1000 ms.
- The Move card lists them by rate, after "Mount setting" (the guide rate, 1000 ms, 1000 ms), which is the default.
  The 500 ms pulse is gone.
- Owner's choices: the timing is per row; a click sends one pulse and a held button repeats after pulse plus interval.
- Repeating ends on release, the pointer leaving, Stop, STOP MOUNT, leaving the page, a lost browser connection, or a
  refused pulse (STOP ALL turns tracking off, so the next one is refused). The pulse under way finishes unless a stop
  ends it. From the keyboard a button sends one pulse.
- **Note:** the larger defaults are far above any guiding speed (up to 4 °/s for a second is 4°). They are what was
  asked; a mount refuses one above its own maximum.
- A `pulseRates` list saved by the earlier build is ignored and left in the file.
- New words to translate later: `RateHeading`, `DurationHeading`, `IntervalHeading`, `PulseTiming`.

## State in the status bar (owner, 2026-11-28)

The state flags, side of pier and UTC moved from under the coordinates to the status bar, above the axis positions.
`Position` is no longer used as a label.

## Pulse rates; Actions and Target cards (owner, 2026-11-28)

- The Move card's guide pulses have their own rate list: ten per mount (`pulseRates`, percent of sidereal, above 0 to
  100; defaults 10 to 100 by ten), set on the setup page. "Mount setting" is the default and uses the guide rate. A
  chosen rate applies to that pulse only: the guide rate that ASCOM clients read and use is unchanged.
- The Tracking card is now "Actions": tracking, tracking rate, park, unpark, set park, find and auto home in one thin
  column. Target, with Slew and Sync, is a card of its own; Stop heads the Actions column (owner, same day).
- New words to translate later: `Actions`, `MountSetting`, `PulseRates`, `PulseRateNumber`.

## Move rates and a thinner Move card (owner, 2026-11-28)

Each mount has ten move rates, set on its setup page and offered by its dashboard's Move card. Stored as `moveRates` in
the slot, above 0 to 20 °/s; they may be changed while connected. Chosen defaults: 0.004, 0.01, 0.03, 0.1, 0.25, 0.5,
1, 2, 3, 4. A missing or unusable list becomes the defaults, so the schema version stays 2. A rate above the mount's own
maximum is refused when used, not at setup. The Move card is narrower and the pulse chart sits beside it. New words to
translate later: `MoveRates`, `MoveRateNumber`.

## Status bar (owner, 2026-11-28)

A mount's page has a bar along the bottom of the window with Axis 1, Axis 2 and Motion; it replaces the Position card.
It stays there while the page scrolls and wraps as the window narrows.

## Stops ask first (owner, 2026-11-28)

STOP ALL (pages and tray), STOP MOUNT n and the dashboard's Stop ask before acting. Stop has the keyboard, so Enter
confirms. **This puts a step between an emergency and the stop**, which spec 13.1 does not have. Not asked: releasing a
direction button; the stops the server makes itself (sleep, exit, sign-out, limits); ASCOM and mount API aborts. Exit
asks once, as before. New words to translate later: `ConfirmStopAll`, `ConfirmStopMount`, `ConfirmStopMotion`.

## One mount's stop button (owner, 2026-11-28)

Each mount's page has "STOP MOUNT n" at the top: the emergency stop STOP ALL sends, to that slot only. It stops
tracking too, is never disabled and works whoever connected the mount. `StopMount` is to translate later.

## Chooser names (owner, 2026-11-28, spec 11.3)

`/register` gives all six telescopes to the ASCOM Profile as "GS Mounts 1" to "GS Mounts 6", set up or not. Saving
setup no longer touches the Profile; the updater is removed. **This replaces** spec 13.3's description with the mount's
name and port, and the line of `docs/specs/settings.md` that has a save update it. Already registered PCs show the new
names after registering again. The telescope's ASCOM `Name` property is the same text (owner, 2026-11-28).

## Coordinates bar (owner, 2026-11-28)

Beside the mount's name, after GS Point3D Web: Ra, Dec, Az, Alt, Lha and Lst, with the state under them (tracking,
slewing, parked, at home, guiding, side of pier, UTC). Double-clicking Ra switches hours and degrees, kept per browser.
The Position card keeps only the axis angles and motion. New words, to translate later: `Live`, `Offline`, `Slewing`,
`RaUnitsNote`, `StateYes`, `StateNo`.

## Code review of everything after 7b (2026-11-28)

One automated pass over `66ab09d..b248a11`. Nine findings, all confirmed in the code and fixed with tests seen to fail
(the sleep case of the third was already refused by another route).
1. A parked mount's park position could be changed, and the next connection would then take the axes to be there.
   Refused until unparked.
2. A failed button stop was never sent again. The axis stays held until a stop gets through.
3. An ASCOM client could change the site of a mount under API control.
4. Park position, "track after unpark" and axis travel saved under a connected mount were ignored. They apply now; the
   coordinate system and mount type still wait for the next connection.
5. A settings or sites file repeating a name stopped the server. It is treated as damaged.
6. An old setup page undid a site or park name chosen since. Unchanged boxes keep the saved values.
7. Limits were not watched during a slew's settle time.
8. `SiteElevation` accepted -500 to -300 m, which ASCOM refuses. Now -300 to 10000; the owner raised a saved site's
   upper limit from 9000 to 10000 m.
9. Releasing a button cleared the reason its move was refused.

Conform has not run since the site properties became writable.

## Header, as in GS Point3D Web (owner, 2026-11-28)

- The version shows beside "GS Mounts" at the top left. The program is now 0.1.0, the installer's number.
- The header totals the clients of all mounts, these pages' own connections among them.
- "On top" keeps the browser window above others while its tab is showing; it works only for a browser on the
  server's computer. It has not been tried on a real browser window (tests use a stand-in for Windows).
- A language menu saves the server's language and reloads the page.
- **To translate (owner: later):** `ClientsNote`, `OnTop`, `OnTopNote`, `OnTopFailed`, `Version`, and the help
  guide, which are English in every language.

## Help (owner, 2026-11-28)

A help button at the far right of the header opens `/help` in its own window, laid out as in GS Point3D Web: contents
at the left, the guide at the right. **The guide is in English only**, shown for every language; GS Point3D Web has one
for each.

## Advanced driver settings (owner, 2026-11-28)

A driver marks the settings that are seldom needed; the setup page folds them under "Advanced", closed to begin with.
For the simulator: fastest rate, acceleration, controller latency and latency jitter.

## Menu (owner, 2026-11-27)

The menu is headed "GS Mounts". Each entry of the left menu has a drawn icon beside its name; a mount's carries its number. A button folds the menu to
the icons, with the names as tooltips; each browser remembers the choice. A mount shows no "Mount n" text, which is
its tooltip; a name the owner gave it shows beside the icon.

**Added 2026-12-29:** the Menu Items card of the Settings page chooses which entries the menu shows, all to start
with. A hidden mount shows while it is connected, Settings always; nothing but the menu changes
(docs/specs/settings.md). The help, the quick start and the tours say so. Not yet tried by the owner.

## The Green Swamp look (owner, 2026-11-27)

The header carries the colour switch of GS Point3D Web, Day, Dark, Dusk, Night and Custom, with its palettes, its
Barlow fonts (served by this server, SIL Open Font License in `wwwroot/fonts/OFL.txt`) and its style of cards, tables
and buttons. Dark is now the default. Each browser keeps its choice; an earlier "Night" choice carries over.

Layout: pages are centred and no wider than 1360 px; boxes in a card share a width; the dashboard has a toolbar with
state chips, grouped target and park buttons, and guide pulses laid out as a compass; Save stays at the foot of the
setup and settings pages.

Differences from GS Point3D Web: the night theme's reds have no green or blue at all; the own-colours panel has five
pickers and "Start from", without export and import.

## Step 8: installer and CI (2026-11-27)

`installer/GreenSwampMountsSetup.iss`, tests of its contents seen to fail first, compiles with the Inno Setup 6.2.1 on
the owner's PC after `dotnet publish src/GS.Mounts.LocalServer -c Release -o out/server`. `.github/workflows/build.yml`
builds, tests, runs the fault soak for ten minutes, builds the installer, installs it, runs Conform against it
(`tests/Test-Conform.ps1 -Installed`) and uninstalls it.

**Not verified:**
- The installer has not been run: installing needs administrator rights.
- The CI workflow has never run (no remote). Its silent-install arguments for the ASCOM Platform and Conform are the
  likeliest fault. It uses Conform 4.5.3, the latest release; the local runs used 4.6.0-rc.1.
- `Test-Conform.ps1 -Installed` has not been run.

Choices: Inno Setup before 6.3 gets `x64` for `x64compatible`. The "remove my settings" task is remembered in the
registry; an upgrade tells the old uninstaller to keep the settings. The language setup passes to `/register` is
accepted and not saved, as setup never writes settings.

## Step 3: Core and Abstractions

- Core: domain types, the actuator interfaces for the pointing layer, and sidereal time, precession,
  refraction, coordinate conversion, tracking rates, pier side, and horizon and meridian limits.
- Abstractions: link, transport, clock, driver, state, settings and setup contracts. XML documentation is
  required in both projects.
- Astronomy tests use the worked examples in Meeus, *Astronomical Algorithms*.

Differences from the spec text, to confirm:
- `IMountActuator` (Core) holds `Stop` and `EmergencyStopAll`. `IMountDriver`, `IAxisActuator` and
  `IRaDecActuator` extend it, so the calls are not ambiguous on a driver. Section 9.1 declares them on
  `IMountDriver`.
- `IMountLink` adds `SubmitGroup`, `ReserveExpress` and `EmergencyShutdown` for the rules in sections 8
  and 15, which name no signatures.
- `ITransport`, the settings records and the setup records have shapes chosen here.

Limits of the astronomy:
- `Precession` converts between J2000 and *mean* coordinates of date only. Use `ICelestialTransform` for
  J2000 targets (step 4).
- UTC is used as UT1 (error under 0.9 s of time, about 14 arcseconds of hour angle).
- Refraction returns 0 below -1 degree altitude.
- Pier side and the meridian limit are the simple hour-angle rules. Flip decisions belong to the pointing
  layer (step 5).
- `GreenSwampAlpaca` `Time.Lst` passes degrees to `Math.Sin` in its nutation term. That code was not ported.

## Step 2: solution skeleton

- 10 source and 3 test projects (section 4). `SolutionLayoutTests` fails the build if references or
  publish settings drift from the spec.
- Added beyond the spec: `global.json` (builds with the .NET 10 SDK although SDK 11 is installed),
  `.editorconfig` (file-scoped namespaces), `LICENSE` (GPL v3, copied from GSServer).
- Not yet created: `installer/GreenSwampMountsSetup.iss` (step 8) and `Com/ComIds.cs` (step 6). Take the
  GUIDs from `spike/com` or generate new ones before the first release.
- `Drivers.Tests` has no tests yet.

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

## Auto home dialog (owner, 2026-11-29)

**Auto home** opens GSServer's dialog instead of searching at once: search distance (20 to 179 degrees, 100 each
time), side saddle offset (0, -90, 90) and sensor positions (85.0 to 95.0 degrees) for a German mount, Reset,
a progress bar, Start and Cancel. The button is off for a mount without home sensors.
- Sensor positions are saved per slot (`autoHomeSensor`, GSServer's axis angles) and imported from
  `AutoHomeAxisX` and `Y`. A finished search sets the counters to them; before, it set the home position.
- Progress follows GSServer's steps, half the bar to each axis.
- The monitor has GSServer's entries of a run (`AutoHomeAsync`, `ResetHomeSensor`, `StartAutoHome`, `SlewMount`
  with `SlewMoveAxis`, `ReSyncAxes`), in place of the park-like slew entries.
- Cancel and Escape stop the search; leaving the page does not.

Differences from GSServer:
- Polar and altazimuth mounts set their counters to the home position, as before; GSServer uses its profile's
  fixed sensor positions.
- If the first axis fails the second is not searched (`Complete: …|NotRun`); GSServer searches it anyway.
- No `Error` entry of its own for a failure: the alert already logs one.
- The dialog covers STOP ALL while open, as the other dialogs do.

Code review (2026-11-29, one automated pass over the dialog's changes). All nine findings fixed: Cancel or a second
click racing Start; an old reading closing the dialog; the keyboard leaving the dialog after Start; a lone imported
sensor position; the Actions window's width; log numbers following the computer's region; a second outcome entry; and
sensor angles shown rounded. The keyboard and window width fixes have no automated test and were not seen in a
browser.

## What a new installation starts with (owner, 2026-12-04)

A first start, in a folder with no settings or sites file of any kind, saves the site Launch Complex 39 and sets up mount 1 as
the simulator My-Sim (German equatorial) there, with the voice on and the park position Park Home
(`docs/specs/new-install-defaults.md`). Existing installations are not touched.

## Gamepad, GPS and a review (owner, 2026-12-06)

- **Learn found nothing** (`aa37eaf`): Windows' joystick interface names every pad "Microsoft PC-joystick driver", and the
  server picked a pad by name, so it always read the first, an ASUS pad with no buttons; the Xbox 360 pad beside it could
  not be chosen. Pads are now labelled with maker and product (`045E:028E`), and for two alike their place; with no
  choice made, the first pad that has buttons is read.
- **Handles** (`e94811a`): each call into the joystick interface leaves handles behind (measured about 9 for
  `joyGetPosEx` on a pad and for `joyGetDevCapsW`), and the pad was looked at 30 times a second with every pad
  enumerated each time. The pads are found every two seconds now; the handle count still rose about 13 a second, down
  from about 80.
- **"Rejoining server" after Retrieve** was not a defect: the server was run under Visual Studio, whose debugger stopped
  every thread at the GPS read's `TimeoutException`. Untick "Break when thrown" for `System.TimeoutException`.
- **GPS dialog** (`c8251b7`): the wait is 20 seconds to start, 5 to 120, and is kept with the port and speed; the
  settings are side by side. The receiver needed more than 10 seconds for a position.
- **Origin check** (`ef201cb`): the web server's circuit hub accepted a web socket from any origin (a page of another site
  could open one to 127.0.0.1); a request whose `Origin` is not the server's own address is now refused with 403.
- **Xbox pads through XInput** (`346c3f3`): leaves no handles behind (20,000 polls left the count unchanged); buttons keep
  the names they had. Not yet tried on a real pad; other pads still use the joystick interface.
- **Review**: no warnings suppressed, no `async void`, no empty catches, no vulnerable packages, translations complete.
  `PointingLayer.EndMotion` waited without a limit under the command lock; it is now limited to 10 s (2026-12-07). Gaps against
  GSServer are in `GSSERVER-GAPS.md`. Documents brought up to date: the README warning, `OPEN-ITEMS.md`,
  `GSSERVER-GAPS.md`.
- **ST-4 guide rate** (owner asked 2026-12-06): a Sky-Watcher advanced setting, "Mount's own" or 1 to 0.125 of sidereal,
  sent as `:P` on axis 1 when connecting and not at all unless chosen ("Mount's own" is the default, for the user to set when a guider is connected); a `!0` reply is tolerated; carried across by the
  GSServer import. Not tried on a real mount (real-mount list 22a). Details under "Built after the review" in
  `GSSERVER-GAPS.md`.
