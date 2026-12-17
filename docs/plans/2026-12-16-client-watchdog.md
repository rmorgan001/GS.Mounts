# Client watchdog (Rules 1 and 2) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Stop a `MoveAxis` whose ASCOM client has gone quiet, and park (or stop tracking) an unparked mount whose clients have all gone quiet for a long time, per slot, with settings, alerts and a status line.

**Architecture:** Every COM call stamps its client in the slot's `ConnectionRegistry`. One `ClientWatchdog` per mount connection checks once a second on its own timer, against an injectable monotonic clock, through a small `IWatchdogTarget` over the pointing layer, so the rules are tested with fakes and the Simulator.

**Tech Stack:** .NET 10, xUnit + Shouldly, Blazor Server, existing `PointingLayer`, `AlertService`, `MountSession`.

**Spec:** `docs/specs/client-watchdog.md` (design, approved), from the owner's pasted spec of Dec 16, 2026.

## Global Constraints

- "The timer thread is not the mount thread. The watchdog checks once a second on its own timer and sends its stop or park through the pointing layer's command FIFO, like any other command. It never waits on a COM call, so a hung client can't hang it."
- "The watchdog only ever stops, parks or turns tracking off; it never starts motion other than a park, and never fights a client that is still calling."
- "Limits win. A park started by the watchdog is a normal park."
- "Stops are re-sent": up to 3 tries, then two position reads 500 ms apart; if it still moves, stop both axes and raise `slot{n}.stop.unconfirmed` and `slot{n}.watchdog.failed`.
- "Long single calls": a call in progress is activity until it returns.
- "PC sleep: on resume, all timers restart from the wake time." Times use a monotonic clock, never the wall clock.
- "Off means off." With the watchdog off for a slot, no stamp, timer or owner is kept.
- "Already parked or at a limit: Rule 2 does nothing."
- The stamp is one `Volatile.Write` per call: no lock, no allocation on the call path.
- Alerts: `slot{n}.watchdog.moveaxis` Critical Event; `.warn` Warning Condition; `.gone` Critical Event; `.failed` Critical Event. All in the phone **Faults** group.
- Default: the watchdog is OFF until the owner turns it on (Dec 16 ruling). Settings ranges: `MoveAxisTimeoutSeconds` 3–120 (10); `GoneMinutes` 5–240 or null (30); `WarnMinutes` 0–30 and less than `GoneMinutes` (5); `GoneAction` Park, StopTracking, AlertOnly (Park); `UiCountsAsPresence` on; `On` OFF by default.
- Strings in all five resx files; `Hint*` titles on buttons; help in five languages; GPL header and XML docs on source files; no commit or push unless the owner asks. Work on a branch `client-watchdog`.

## Review Focus

- A web browser tab left open all night must not block Rule 2: presence from the web UI means a real action (a panel command or **Keep going**), not an open circuit (`CircuitTracker.LastActivity` is "now while any browser is open", so it cannot be used as it is).
- A client that owns a `MoveAxis` and then blocks inside one long call (a synchronous slew) longer than the timeout is not stopped.
- The slot is held for sleep or shutdown (`MountSuspendedException` from `Session.Command`) when a tick acts: the watchdog catches it, logs, and does not raise a false `failed`.
- A client released by its finalizer, or the same instance id reused, leaves no stale owner or stale "last call" behind; a disconnect of the owner stops the axis at once.
- A mount parked or unparked by the hand control or web UI, with no client having called since: Rule 2's timer starts from the unpark, and a parked mount is never acted on.
- A tick that throws (mount closing, layer disposed) must not end the timer for later ticks.

## Differences from the spec (see the design)

Rule 3, `WatchProcesses` and `watchdog.exited` are deferred; web UI presence is real actions only (the circuit tracker cannot say "active"); no "wizard running" guard; no settings migration (old files take the defaults); Park is offered whenever the driver can park, with the fallback to Stop tracking and Critical when it cannot.

---

### Task 1: Settings, validator, alert keys, phone group

**Files:**
- Modify: `src/GS.Mounts.Abstractions/Settings/SlotSettings.cs` (add `Watchdog` property), `SettingsValidator.cs`, `Monitoring/AlertCatalog.cs`, `Monitoring/AlertGroups.cs`
- Create: `src/GS.Mounts.Abstractions/Settings/WatchdogSettings.cs`
- Test: `tests/GS.Mounts.Infrastructure.Tests/WatchdogSettingsTests.cs`; extend `tests/GS.Mounts.LocalServer.Tests/AlertCatalogTests.cs` and the group theory in `PhoneSettingsTests.cs`

**Interfaces:**
- Produces: `WatchdogSettings { On, MoveAxisTimeoutSeconds, GoneMinutes (int?), GoneAction, WarnMinutes, UiCountsAsPresence }` as in the spec's record (without `WatchProcesses`); `enum GoneAction { Park, StopTracking, AlertOnly }`; `SlotSettings.Watchdog` (default `new()`); `AlertCatalog.WatchdogMoveAxis(slot)`, `WatchdogWarn(slot)`, `WatchdogGone(slot)`, `WatchdogFailed(slot)` = `slot{n}.watchdog.moveaxis|warn|gone|failed`; the four keys fall in `AlertGroup.Faults`.

- [ ] **Step 1: Write the failing tests.** `Defaults_are_the_specs` (10, 30, Park, 5, on, on); `An_old_slot_file_loads_with_the_defaults`; `Settings_survive_saving_and_loading`; `Bad_values_are_refused` for paths `watchdog.moveAxisTimeoutSeconds` (2 and 121), `watchdog.goneMinutes` (4 and 241; null is accepted), `watchdog.warnMinutes` (31, negative, and equal to or above `GoneMinutes`; accepted when `GoneMinutes` is null). Catalog test: the four keys exist with the severities and kinds above and `HealthImpact` none (the catalog's own rules decide the rest); `Each_catalog_key_of_the_spec_falls_in_its_group` gains four rows, `slot2.watchdog.warn` in `Faults`.
- [ ] **Step 2: Run them.** `sh /tmp/wiz.sh GS.Mounts.Infrastructure.Tests "FullyQualifiedName~Watchdog"`; Expected: compile errors, then FAIL.
- [ ] **Step 3: Implement** the record and enum (XML docs on every member), `SlotSettings.Watchdog`, validator rules (null `Watchdog` is a problem, not an exception), the four catalog entries and helpers, and four patterns in `AlertGroups` (the "no key of its own" test already exempts `AlertGroups.cs`).
- [ ] **Step 4: Run** the Infrastructure tests and `--filter AlertCatalog` on LocalServer.Tests; Expected: PASS.

### Task 2: Client activity in the registry and the call wrapper

**Files:**
- Modify: `src/GS.Mounts.LocalServer/Sessions/ConnectionRegistry.cs`, `Sessions/MountSession.cs` (expose the registry's activity; `Enabled` updated in `ApplySettings` and on open), `Com/ComObjectBase.cs` (`Call<T>`)
- Test: `tests/GS.Mounts.LocalServer.Tests/ClientActivityTests.cs`

**Interfaces:**
- Produces on `ConnectionRegistry`: `void Touch(long client, long ticks)` (one `Volatile.Write`, no lock when the entry exists), `void Enter(long client)` / `void Leave(long client, long ticks)` (in-call count; `Leave` also touches), `bool InCall(long client)`, `long? LastCall(long client)`, `bool AnyCall` (a COM client has called at least once since the session opened), `long? NewestCall`, `IReadOnlyList<ClientActivity> Snapshot()` with `ClientActivity(long Client, long LastCallTicks, bool InCall)`, `bool Enabled { get; set; }` (when false `Touch`/`Enter` do nothing and entries are dropped), `void Forget(long client)` called from `Remove`/`Clear`. Only COM clients (id > 0) are kept.
- Produces: `MountSession.Clients` (the registry's activity surface, read-only) and `MountSession.WatchdogEnabled`.
- Consumes: `IMountClock.GetTimestamp()` for ticks (`_context.Clock` in `ComObjectBase`).

- [ ] **Step 1: Write the failing tests** (`ClientActivityTests`, registry alone plus one call through a COM object on the Simulator harness): `A_call_stamps_its_client`, `A_call_in_progress_is_in_call_until_it_returns` (a blocked `Func` in `Call`), `A_failed_call_still_leaves`, `Removing_a_client_forgets_it`, `Nothing_is_kept_while_disabled`, `Web_ui_client_minus_one_is_not_kept`, `Touch_allocates_nothing` (`GC.GetAllocatedBytesForCurrentThread` unchanged over 100,000 touches of an existing entry).
- [ ] **Step 2: Run:** `--filter ClientActivity`; Expected: FAIL (members missing).
- [ ] **Step 3: Implement.** Entries in a `ConcurrentDictionary<long, Entry>` with `Entry { long Last; int InCall; }` written by `Volatile.Write`/`Interlocked`. In `ComObjectBase.Call`, `Enter` before the body and `Leave` in a `finally` (so a throwing call leaves); read `Enabled` once.
- [ ] **Step 4: Run** `--filter ClientActivity` and `--filter Com`; Expected: PASS.

### Task 3: Rule 1, stopping a silent client's MoveAxis

**Files:**
- Create: `src/GS.Mounts.LocalServer/Sessions/ClientWatchdog.cs`, `Sessions/IWatchdogTarget.cs`
- Test: `tests/GS.Mounts.LocalServer.Tests/ClientWatchdogMoveAxisTests.cs`

**Interfaces:**
- Produces:
  ```csharp
  public interface IWatchdogTarget {
      double MoveRate(Axis axis);                  // 0 when the axis is not moving by command
      Task<bool> StopAxisAsync(Axis axis);          // stop, re-sent up to 3 times, confirmed by two reads 500 ms apart; false if it still moves
      void StopAll();                               // EmergencyStop
      bool Parked { get; }  bool Tracking { get; }  bool Moving { get; }
      bool Busy { get; }                            // auto home, PEC capture or spiral search is running
      Task<bool> ParkAsync();                       // true when the park completed
      void StopTracking();
  }
  public sealed class ClientWatchdog : IDisposable {
      public ClientWatchdog(int slot, IWatchdogTarget target, ConnectionRegistry clients, Func<WatchdogSettings> settings,
          Func<long> ticks, long ticksPerSecond, IAlertService? alerts, Action<string> log, Func<string> slotName);
      public void MoveStarted(long client, Axis axis, double degreesPerSecond);  // rate 0 = MoveEnded
      public void MoveEnded(Axis axis);
      public void ClientGone(long client);          // stops the axes it owns at once
      public void Tick();                           // one check; never throws
      public void Restart();                        // after wake: timers from now
      public void Start();                          // once a second on its own timer
  }
  ```
- Alert text: `"{slotName} · MoveAxis stopped: client {n} made no call for {s} s (axis {a} at {rate}°/s)"` via `alerts.Raise(AlertCatalog.WatchdogMoveAxis(slot), Critical, slot, "Watchdog", message, lasting: false)`; each owner change and action is logged.

- [ ] **Step 1: Write the failing tests** with a `FakeTarget`, a manual clock and a real `ConnectionRegistry`: `A_silent_clients_axis_stops_at_the_timeout` (±1 s; alert raised once; owner cleared), `A_client_that_keeps_calling_is_never_stopped`, `Another_clients_calls_do_not_keep_it_alive`, `MoveAxis_zero_or_abort_before_the_timeout_means_no_stop_and_no_alert`, `The_owner_disconnecting_stops_the_axis_at_once`, `A_second_client_on_the_same_axis_becomes_the_owner`, `An_axis_no_longer_moving_loses_its_owner` (`MoveRate` 0 after a limit stop or park), `A_stop_that_does_not_take_stops_both_axes_and_raises_failed_and_unconfirmed`, `A_call_in_progress_counts_as_activity`, `Restart_after_wake_gives_every_owner_a_fresh_timeout`, `A_held_slot_is_not_a_failure` (target throws `MountSuspendedException`: no alert, tried again next tick), `A_tick_that_throws_does_not_stop_later_ticks`, `Off_means_nothing_is_watched` (settings `On = false`).
- [ ] **Step 2: Run:** `--filter ClientWatchdogMoveAxis`; Expected: FAIL (types missing).
- [ ] **Step 3: Implement** `Tick`: for each owned axis, drop it if `target.MoveRate(axis) == 0`; stop it when the owner is not in a call and `now - LastCall(owner) > timeout`; stop through `StopAxisAsync` (never awaited on the tick thread beyond a fire-and-observe continuation that raises the alerts); on `false`, `StopAll()` and raise `failed` and `slot{n}.stop.unconfirmed`. Wrap the tick in try/catch with `Trace`.
- [ ] **Step 4: Run** `--filter ClientWatchdogMoveAxis`; Expected: PASS.

### Task 4: Rule 2, acting when every client is gone

**Files:**
- Modify: `src/GS.Mounts.LocalServer/Sessions/ClientWatchdog.cs`
- Test: `tests/GS.Mounts.LocalServer.Tests/ClientWatchdogGoneTests.cs`

**Interfaces:**
- Consumes: `IWatchdogTarget`, `ConnectionRegistry.AnyCall/NewestCall`.
- Produces on `ClientWatchdog`: `void UiTouched()` (a real web UI action or **Keep going**), `void Unparked()` (the last unpark), `WatchdogStatus Status()` where `WatchdogStatus(IReadOnlyList<long> ClientSecondsAgo, TimeSpan? ActingIn)` for the state line; alerts `WatchdogWarn` (Warning, Condition, resolved by any activity or when it acts), `WatchdogGone` (Critical) with the spec's wording ("GS Mount 1 will park in 5 min: no client activity since 02:14").
- Actions: Park → `StopAll`-free sequence: stop any owned MoveAxis, then `ParkAsync()`; on false or exception: `StopTracking()`, `StopAll()`, raise `failed`. StopTracking → owned axes stopped, then `StopTracking()`. AlertOnly → raise `gone` and nothing else. After acting, nothing more until `NewestCall`, `UiTouched` or `Unparked` is newer.

- [ ] **Step 1: Write the failing tests:** `Warns_then_parks_at_the_gone_time` (warning at `GoneMinutes − WarnMinutes`, park at `GoneMinutes`), `A_client_call_cancels_warning_and_action`, `Keep_going_cancels_them`, `A_slot_only_the_web_ui_used_is_never_acted_on` (`AnyCall` false), `A_parked_mount_is_never_acted_on`, `Auto_home_pec_or_spiral_search_holds_it_off` (`Busy`), `Unpark_restarts_the_timer`, `UI_presence_off_ignores_UiTouched`, `Stop_tracking_action`, `Alert_only_keeps_tracking`, `A_failed_park_stops_tracking_and_both_axes_and_raises_failed`, `It_acts_once_until_something_new_happens`, `Gone_minutes_null_means_off`, `Warn_minutes_zero_gives_no_warning`, `An_open_browser_with_no_action_is_not_presence` (nothing in the watchdog reads circuits), `A_sleep_restart_gives_a_fresh_timer`.
- [ ] **Step 2: Run:** `--filter ClientWatchdogGone`; Expected: FAIL.
- [ ] **Step 3: Implement** in `Tick`: arm only when `AnyCall`, not `Parked`, `Tracking || Moving`, not `Busy`, `GoneMinutes` set; reference time = newest of `NewestCall`, `UiTouched` (if `UiCountsAsPresence`), `Unparked`, restart time; warn and act as above.
- [ ] **Step 4: Run** `--filter ClientWatchdog`; Expected: PASS.

### Task 5: Wiring into the session and the COM calls

**Files:**
- Modify: `src/GS.Mounts.LocalServer/Sessions/MountSession.cs` / `MountConnection.cs` (create the watchdog and its `IWatchdogTarget` adapter when the connection opens; dispose it on close; `ClientGone` from `DisconnectAsync` and `Release`; `Restart` in `ResumeAsync`; `Unparked` from the `ParkedChanged(false)` handler), `Com/TelescopeComBase.cs` (`MoveAxis`, `AbortSlew`), `Com/MountApis.cs` (`AxisSlew`, `AxisStop*`), `Web/MountPanel.cs` (`UiTouched` on a panel command, not on a read)
- Test: `tests/GS.Mounts.LocalServer.Tests/ClientWatchdogSessionTests.cs`

**Interfaces:**
- Produces: `MountSession.Watchdog` (null while closed or disabled); the adapter implements `IWatchdogTarget` over `PointingLayer` and `session.Command`: `MoveRate` needs `PointingLayer.MoveRate(Axis)` (a public read of `_moveRates`, added with a Core test), `StopAxisAsync` = `StopAxis(axis, false)` up to 3 times then two position reads 500 ms apart, `ParkAsync` = `Park()` awaited with a timeout of the park's own, `Busy` = `Motions.AutoHome` or `Pec` capture stage `Capturing` or a spiral search running.

- [ ] **Step 1: Write the failing tests** on the Simulator harness with short real timeouts (3 s) and `[Trait("Category","Slow")]`: `An_ASCOM_MoveAxis_then_silence_stops_the_axis`, `A_polling_client_keeps_its_move`, `Disconnecting_the_owner_stops_it`, `A_released_client_leaves_no_owner`, `Hand_control_and_gamepad_moves_are_not_watched`, `A_panel_command_is_web_ui_presence_and_a_read_is_not`, `The_watchdog_is_gone_when_the_mount_closes`, `A_slot_with_the_watchdog_off_keeps_no_stamps`, `PointingLayer.MoveRate` in `tests/GS.Mounts.Core.Tests`.
- [ ] **Step 2: Run:** `--filter ClientWatchdogSession`; Expected: FAIL.
- [ ] **Step 3: Implement** the wiring. The adapter catches `MountSuspendedException` (held slot) and reports "not now". `MoveStarted` is called only after the layer accepted the move; `MoveEnded` for rate 0 and abort.
- [ ] **Step 4: Run** `--filter ClientWatchdog`, `--filter Com`, `--filter Safety`, and the Core tests; Expected: PASS.

### Task 6: The Setup card, the state line and Keep going

**Files:**
- Modify: `src/GS.Mounts.WebUI/ViewModels/SlotSetupViewModel.cs`, `Pages/SlotSetup.razor` (card `watchdog`, "Client watchdog"), `Layout/MountStateBar.razor` (status line), `wwwroot/app.css`, the five resx; the slot panel view model that feeds the state bar (read `Status()`)
- Test: `tests/GS.Mounts.LocalServer.Tests/WatchdogPageTests.cs`

**Interfaces:**
- Consumes: `WatchdogSettings`, `MountSession.Watchdog.Status()` and `UiTouched()` through the existing panel interface (add `IMountPanel.WatchdogStatus` and `KeepGoing()`).
- Produces strings `Watchdog*` and tips `HintWatchdog*` (card title, each field, the three actions, "Clients: {0}", "Parking in {0}", **Keep going** with `HintWatchdogKeepGoing`).

- [ ] **Step 1: Write the failing tests:** `The_setup_page_has_the_watchdog_card_with_the_defaults`, `Saving_the_card_keeps_the_values` (and refuses a bad number with its reason), `The_gone_time_can_be_turned_off`, `The_state_line_shows_clients_and_the_countdown`, `Keep_going_counts_as_web_ui_activity`, `Every_watchdog_string_is_in_all_five_languages` (keys starting `Watchdog` or `HintWatchdog`); `--filter "WatchdogPage|ButtonTip|LanguageTests"`.
- [ ] **Step 2: Run;** Expected: FAIL.
- [ ] **Step 3: Implement** the view model fields (numbers as typed), the card in the FieldHelp style of its neighbours, the state line, the **Keep going** button with `title`/`Hint`, the strings in five languages.
- [ ] **Step 4: Run** the filter; Expected: PASS.

### Task 7: Help, full runs, a walk, and the record

**Files:** `src/GS.Mounts.WebUI/Help/Help{En,De,Fr,It,Zh}.razor` (a `watchdog` section after `limits` with its contents link), `docs/plans/2026-12-16-client-watchdog.md` (differences recorded at the end)

- [ ] **Step 1: Add the help section** in five languages (what each rule does, the settings, that the web UI counts only when used, that a crashed client is caught by the timeout, and the alerts).
- [ ] **Step 2: Run all four test projects:** `for p in Core Drivers Infrastructure LocalServer; do sh /tmp/wiz.sh GS.Mounts.$p.Tests "" 14; done`; Expected: all pass.
- [ ] **Step 3: Walk it** against a server with its own `-datadir` and `-simulate-all`: connect a slot, make `MoveAxis` through a small COM or API client script, stop calling, and see the axis stop and the Critical alert and card; set `GoneMinutes` low in a scratch settings file and see the warning, **Keep going**, and the park. Check the phone webhook receives `slot1.watchdog.moveaxis`.
- [ ] **Step 4: Record** each departure from this plan at the end of this file, and tell the owner the three manual checks: NINA `MoveAxis` then suspend its process (stops at the timeout); close NINA leaving the mount tracking (warning at 25 min, park at 30, phone alert); same with a web UI action at 27 min (no park). Rule 3 stays a separate step.

---

## Differences from this plan (recorded as built, Dec 16, 2026)

- **Task 2:** `Enter` and `Leave` take the clock ticks (the plan had `Enter(client)`); `Reset()` was added and `Enabled = false` calls it. `Close` resets the registry only when the slot really closes, not across a sleep, so the clients and the "a client has called" fact survive a wake. The slot's `Enabled` flag is set when a client connects and when settings are applied; a first call before that is stamped and then forgotten if the slot has it off.
- **Task 3:** the watchdog's `Dispose`, a `_ended` flag so that a stop cut short by the mount closing raises no false failure, and ticks after disposal do nothing. The `moveaxis` alert is raised after the stop is confirmed (a second later), the `failed` and `stop.unconfirmed` pair when it is not.
- **Task 4:** `WatchdogStatus` also carries the `Action`. The warning is raised once and resolved when activity returns; its text says how many minutes remain and how long no client has called, not a clock time. When the stop-tracking action cannot end a move first, it takes the same failure path as a failed park. `LastUiTouch` was added for the tests.
- **Task 5:** `WatchdogTarget` is public (the tests build it). `StopAxisAsync` ends the move as the client would (`MoveAxis(axis, 0)`, which returns to tracking), then on retries `StopAxis` and an instant `StopAxis`, confirming with two reads 500 ms apart that moved under 0.02°. `PointingLayer.MoveRate` was added with a test in Drivers.Tests, and `PecEngine.IsCapturing`. A spiral search has no server state (each step is a command from the pages), so no flag was added: it counts as web presence. The last client's disconnect closes the mount and so can overtake the watchdog's stop; the mount closing is not reported as a failure. `SessionHarness` gained a constructor with alerts. Hand-control and gamepad moves are not owned; the gamepad is not counted as presence (see deferred minors).
- **Task 6:** the web presence signal is `MountPanel.Ui()`, so any panel command counts and a read does not; `IMountPanel.KeepGoing()` is a default method; the state line lists each client's age ("Clients: 2 s ago, 1 s ago") because client names need Rule 3's process lookup. **Park** is always offered (the pointing layer always has the usual park position); there is no "greyed out without a park position".
- **Task 7:** the help section sits before Phone alerts in the contents, not after Limits.
- **Not done (as agreed):** Rule 3, `WatchProcesses`, `watchdog.exited`.

### Added after the plan, on the owner's word (Dec 16)

- **Default off:** `WatchdogSettings.On` is false until the owner ticks the card per slot. The tests that need it say `On = true`.
- **Park position:** `WatchdogSettings.ParkName` (null is the slot's selected position), validated against the saved positions; the card offers a **Park at** list when the action is Park; `PointingLayer.ParkAt` (as a limit park does) and `IWatchdogTarget.ParkAsync(string? position)`. A name no longer saved is a failure (stops, alerts), not a park elsewhere.

### Final review (fresh `fable` reviewer) and its fix pass

Fixed, each with a test written first: **C1** the fail-safe sends the emergency stop first and on its own, and words the alert from what worked; **I1** the timer thread cannot end the process, and the token source is not disposed under it; **I2** a stale owner whose axis a park or limit has taken is not "stopped", and the target does nothing for an axis not moving by command; **I3 (partly)** a stop is confirmed only if the layer also says the axis is not moving; **I4** a park cut short by the mount closing raises no failure, and a watchdog's target refuses to command a mount that has since closed; **I5** a stop that does not answer in 20 s is a failure, so the fail-safe is reached; **I6** a client inside a call counts as there under Rule 2. Also: `Clear()` now forgets that a call was made, and `_actedFor` is read and written with `Volatile`.

Deferred minors (not fixed): ramp-down of a fast MoveAxis may read as still moving, and a MoveAxis slower than 0.04°/s reads as stopped (hardware to judge); calls before `Connected = true` or after disconnect stamp a client; a hand-control or web move does not clear a client's owner; a takeover during an in-flight stop is stopped; turning the watchdog off and on forgets a client already silent; `Leave` looks the entry up again; the gamepad is not counted as presence; the last client's disconnect closes the mount, so the "close NINA, park at 30 minutes" check needs the web pages connected or NINA still attached; a few tests are weaker than their names (the PEC-capture test asserts only false; the panel test builds no monitor).
