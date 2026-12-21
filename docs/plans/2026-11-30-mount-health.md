# Mount Health Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Each slot shows one health colour with a reason, from the worst of its checks, with an Overview, dialog and editable thresholds.

**Architecture:** Alerts gain a catalogue that says how they colour health. The link, poll service and pointing layer expose a few new figures. A pure evaluator turns those figures into check results; one service per mount session runs it once a second and applies anti-flicker. The pages only display it.

**Tech Stack:** .NET 10, Blazor, xUnit, Shouldly, `FakeTimeProvider`.

**Spec:** `docs/specs/mount-health.md`

## Global Constraints

- No hardware I/O in evaluating health; it never delays a command, a poll or a pulse. Health never raises alerts.
- Types exactly as the spec names them: `HealthStatus { Ok, Warning, Error, Unknown }`, `OverallHealth { Green, Amber, Red, Grey }`.
- `record HealthCheckResult(string Name, HealthStatus Status, double? Value, string Unit, double? AmberThreshold, double? RedThreshold, string Explanation, DateTime SinceUtc)`
- `record MountHealth(int Slot, OverallHealth Overall, string Reason, IReadOnlyList<HealthCheckResult> Checks, DateTime EvaluatedUtc)`
- `interface IMountHealthService { MountHealth Current { get; } IReadOnlyList<(DateTime Utc, OverallHealth Overall)> History { get; } event EventHandler<MountHealth> Changed; }`
- `interface IHealthCheckProvider { IEnumerable<HealthCheckResult> Evaluate(SlotContext slot); }`
- Every new owner-visible string in `Strings.resx`, `de-DE`, `fr-FR`, `it-IT`, `zh-CN`. Theme colours only. Colour is never the only sign.
- Source files carry the GPL header of their neighbours. No Claude co-author trailer in commits.
- Tests run in Release (`-c Release`), as a running server locks the Debug output.
- No Overview or dialog code names a driver.

## Review Focus

1. A `notices.json` saved by the present version: it loads, nothing is lost, and each alert takes its impact from the catalogue (Task 1).
2. A driver's health provider that throws: one Unknown check, every other check still evaluated (Task 9).
3. A mount disconnecting while it is being evaluated: no exception, the next result is Grey or Red (Task 10).
4. Waking from sleep: no Red from stale figures while the slot is held and reconnecting (Task 10).
5. A hand-edited `health` object with only some values: the rest take their defaults (Task 3).
6. Episodes (Task 15): a flicker that returns inside the 30 s wait is one episode; a run in progress when cleared is not counted again; a restart starts empty; one Clear empties it for every viewer; no alert is raised.

## File Structure

| File | Holds |
|---|---|
| `src/GS.Mounts.Abstractions/Monitoring/AlertCatalog.cs` | Every alert key, its severity, kind and impact |
| `src/GS.Mounts.Abstractions/Monitoring/AlertHealth.cs` | Which alerts colour a slot now |
| `src/GS.Mounts.Abstractions/Health/Health.cs` | The spec's types, `SlotContext`, `IHealthText` |
| `src/GS.Mounts.Abstractions/Settings/HealthSettings.cs` | Thresholds |
| `src/GS.Mounts.Infrastructure/Settings/V2ToV3.cs` | Migration |
| `src/GS.Mounts.Infrastructure/Link/LinkWindowRecorder.cs` | Five minutes of link figures |
| `src/GS.Mounts.Infrastructure/Health/HealthInputs.cs`, `HealthChecks.cs` | Pure evaluation |
| `src/GS.Mounts.Infrastructure/Health/MountHealthService.cs` | Timing, worst-of, anti-flicker, history, baseline |
| `src/GS.Mounts.LocalServer/Health/SlotHealthSource.cs`, `HealthText.cs`, `WindowsClockSync.cs` | Gathering inputs, wording, clock |
| `src/GS.Mounts.WebUI/Pages/Overview.razor`, `HealthDialog.razor`; `ViewModels/MountHealthViewModel.cs` | Pages |
| `src/GS.Mounts.Infrastructure/Health/HealthEpisodeLog.cs` | Task 15: episodes since last cleared, in memory, per server |

---

### Task 1: Alert catalogue

**Files:** Create `Monitoring/AlertCatalog.cs`; modify `Monitoring/Alerts.cs`, `Infrastructure/Alerts/AlertService.cs`, every caller of `Raise`/`Note`. Test: `tests/GS.Mounts.LocalServer.Tests/AlertCatalogTests.cs`.

**Interfaces — Produces:**
```csharp
public enum HealthImpact { None, Amber, Red }
public enum AlertKind { Condition, Event }
public sealed record AlertDefinition(string Pattern, AlertSeverity Severity, AlertKind Kind, HealthImpact Impact,
    bool UntilAcknowledged = false);
public static class AlertCatalog {
    public static IReadOnlyList<AlertDefinition> All { get; }
    public static AlertDefinition? Find(string key);
    // one builder per key, e.g.
    public static string Slew(int slot); public static string Fault(int slot, string kind); // ...
}
// Alert gains: HealthImpact HealthImpact = HealthImpact.None, DateTime? AcknowledgedUtc = null
// Alert gains the computed: AlertKind Kind => Lasting ? AlertKind.Condition : AlertKind.Event;
```
Keys and values: the spec's table. Slot keys `slot{n}.` + `fault.{Limit|Park|TimedOut|Pulse|Other|Link}`, `slew`, `pulse.rejected`, `device.errors`, `link`, `link.degraded`, `link.errors`, `connect`, `stale`, `pollrate`, `adapter`, `voltage`, `site.none`, `site.missing`, `site.hemisphere`, `site.changed` (UntilAcknowledged), `phd`, `snap{port}`, `autohome`, `woke`; `log.{slot}.*`, `page.{slot}.*`, `voice.{slot}`; server keys `server.*`, `settings.file`, `sites.file`, `settings.load.{n}`, `sites.load.{n}`, `support.snapshot`. Find the remainder with `grep -rnE "\.(Raise|Note)\(" src`.

- [ ] Write failing tests: `Every_key_builder_has_a_definition` (reflect over the builders); `No_caller_writes_a_key_of_its_own` (no file in `src` but `AlertCatalog.cs` matches `\.(Raise|Note)\(\s*\$?"`); `Impacts_follow_the_table` (theory: one row per spec table row); `A_raised_alert_takes_kind_and_impact_from_the_catalogue`; `A_saved_list_without_impact_takes_it_from_the_catalogue` (write a version 1 `notices.json` lacking the new fields); `Marking_read_records_when`.
- [ ] Run `dotnet test tests/GS.Mounts.LocalServer.Tests -c Release --filter FullyQualifiedName~AlertCatalog`; expect compile failure.
- [ ] Implement. `AlertService.Hold` sets `Lasting` and `HealthImpact` from `Find(key)`; an unknown key keeps the caller's `lasting`, impact None, and logs one warning. `Load` applies the catalogue's impact. `Seen` sets `AcknowledgedUtc`. Move callers to the builders; `fault.Other` becomes Critical.
- [ ] Run the whole LocalServer tests. Where an existing test pins the old kind of `slew` or `site.changed`, or the old severity of `fault.Other`, update it to the spec. Expect all pass.
- [ ] Commit: `Alerts: one catalogue of keys, with how each colours health`

### Task 2: Which alerts colour a slot; rejected pulses

**Files:** Create `Monitoring/AlertHealth.cs`; modify `LocalServer/Sessions/MountConnection.cs`. Test: `tests/GS.Mounts.LocalServer.Tests/AlertHealthTests.cs`.

**Interfaces — Produces:**
```csharp
public static class AlertHealth {
    public static readonly TimeSpan EventLasts = TimeSpan.FromMinutes(1);
    public static bool Colours(Alert alert, int slot, DateTime utcNow);
    public static (HealthImpact Impact, Alert? Worst) Of(IEnumerable<Alert> alerts, int slot, DateTime utcNow);
}
```
Rule: false if `Slot != slot` or impact None. `read = Acknowledged && (AcknowledgedUtc is null || LastUtc <= AcknowledgedUtc)`. Critical: `!read || (Lasting && !Resolved)`. Condition: `!Resolved`. Event: `!read && (UntilAcknowledged || utcNow - LastUtc < EventLasts)`.

- [ ] Failing tests with `FakeTimeProvider`: server-wide never colours; None ignored; condition until resolved; condition stays when read; event colours at 0:59 and not at 1:00 (a logged error is an event like the rest); reading clears an event; a repeat after reading colours again and stays read; critical Red after resolving until read; critical unresolved stays Red when read; site change colours after an hour until read; emergency stop colours nothing; `A_rejected_pulse_is_noted` (key `slot1.pulse.rejected`, Warning, quiet, Amber).
- [ ] Run; expect fail. Implement; raise the rejected pulse in the `worker.Completed` handler with `Note(..., quiet: true)`. Run; expect pass.
- [ ] Commit: `Alerts: which colour a mount, and a notice for a rejected pulse`

### Task 3: Health types and thresholds

**Files:** Create `Health/Health.cs`, `Settings/HealthSettings.cs`, `Settings/V2ToV3.cs`; modify `SlotSettings.cs`, `SettingsValidator.cs`, `SettingsService.cs` (`CurrentVersion = 3`). Test: `tests/GS.Mounts.Infrastructure.Tests/HealthSettingsTests.cs`.

**Interfaces — Produces:** the spec types in namespace `GS.Mounts.Abstractions.Health`;
```csharp
public sealed record SlotContext(int Slot, SlotSettings Settings, MountSnapshot? Snapshot, LinkStatistics? Link);
public interface IHealthText { string Format(string key, params object[] arguments); }
public sealed record HealthSettings {
    double FreshnessAmberIntervals = 2; double? FreshnessRedSeconds = null; // null: the stale limit
    double PollRateAmberPercent = 80, PollRateRedPercent = 50;
    double RoundTripAmberFactor = 2, RoundTripRedFactor = 5;
    double LinkErrorsAmber = 1, LinkErrorsRed = 5;
    double PulseLatencyAmberExchanges = 1, PulseLatencyRedExchanges = 3;
    double PulseAccuracyAmberMs = 2, PulseAccuracyRedMs = 10;
    double LimitAmberDegrees = 5;
}   // as init properties; SlotSettings.Health { get; init; } = new();
```
- [ ] Failing tests: defaults are those above; version 2 file migrates to 3 with other values untouched; `"health": {"linkErrorsRed": 9}` gives 9 and defaults elsewhere; validator refuses red not worse than amber for every pair (poll rate: red must be lower; all others higher; freshness red seconds, if set, > 0), and any value that is not a finite positive number.
- [ ] Run; fail. Implement (`V2ToV3` adds an empty `health` object to each slot). Run Infrastructure and LocalServer tests; update any that pin schema 2. Pass.
- [ ] Commit: `Health: types, thresholds and settings schema 3`

### Task 4: Five minutes of link figures

**Files:** Create `Link/LinkWindowRecorder.cs`; modify `Abstractions/Link/LinkStatistics.cs`, `IMountLink.cs`, `Infrastructure/Link/MountLink.cs`, `LaneRecorder.cs`, test fakes of `IMountLink`. Test: `tests/GS.Mounts.Infrastructure.Tests/LinkWindowTests.cs`.

**Interfaces — Produces:**
```csharp
public sealed record LinkWindow(TimeSpan? Percentile95RoundTrip, TimeSpan? AverageRoundTrip,
    TimeSpan? MaximumExpressWait, long Requests, long Timeouts, long Resyncs, long LateReplies,
    TimeSpan ExpectedRoundTrip);
LinkWindow IMountLink.Window { get; }
```
One-second buckets, 300 of them, on `IMountClock`. Both lanes together, except the Express wait. `Requests` counts requests executed, not retries. `ExpectedRoundTrip` is `MountLinkOptions.InitialRoundTrip`.

- [ ] Failing tests: p95 of 100 trips of 1..100 ms is 95 ms; figures older than 300 s leave; empty window gives nulls and zero; counts of timeouts, resyncs and late replies; maximum Express wait ignores the Normal lane; existing `Statistics` unchanged.
- [ ] Run; fail. Implement. Run Infrastructure and Drivers tests; pass.
- [ ] Commit: `Link: keep five minutes of figures for health`

### Task 5: Poll timing

**Files:** Modify `Infrastructure/State/MountStateService.cs`. Test: `MountStateServiceTests.cs`.

**Interfaces — Produces:** `public sealed record PollTiming(double AchievedMs, double TargetMs)`; `PollTiming? MountStateService.Timing`; `TimeSpan MountStateService.StaleLimit` (the existing `max(5 × NextInterval, 2 s)`); `TimeSpan? MountStateService.SampleAge`.

Keep with each successful poll the `NextInterval` in force. Over the latest 20: Target = mean of the interval kept with each poll that starts a gap; Achieved = mean gap. Null below 20 polls, or after 2 s without one. A gap shorter than asked counts as asked.

- [ ] Failing tests with the fake clock: on time gives Achieved = Target; every poll 31 ms late at 50 ms gives 81 / 50; 10 idle then 10 active polls on time gives Achieved = Target; fewer than 20 gives null; `SampleAge` null before the first poll.
- [ ] Run; fail. Implement, leaving `PollsPerSecond` as is. Pass.
- [ ] Commit: `State: how polling compares with what was asked`

### Task 6: Distance to limits

**Files:** Modify `Core/Pointing/LimitExcess.cs`, `PointingLayer.cs`. Test: `tests/GS.Mounts.Drivers.Tests/LimitMarginTests.cs`.

**Interfaces — Produces:** `public double? PointingLayer.LimitMarginDegrees` — the least degrees left to any limit in force, 0 or less once reached; null when limits are off, none applies, or parked.

Add `LimitExcess.Margin(...)` with the arguments of `Measure`, returning the signed remainder (German: hour angle and horizon; others: axis and horizon), ignoring what `Measure` ignores.

- [ ] Failing tests with `LayerHarness`: German mount 3° short of the west hour-angle limit gives 3 ± 0.1; past it gives ≤ 0; horizon limit 2° below the pointing gives 2 ± 0.1; fork mount 4° from axis travel gives 4 ± 0.1; limits off gives null; parked gives null.
- [ ] Run; fail. Implement; run Drivers tests; pass.
- [ ] Commit: `Pointing: how far the mount is from a limit`

### Task 7: Facts about the session and the computer

**Files:** Modify `MountSession.cs`, `ISettingsService.cs`, `SettingsService.cs`, `PulseHistory.cs`, `AlertWatcher.cs`, `SessionServices.cs`, `Server.cs`, `Directory.Packages.props`; create `LocalServer/Health/WindowsClockSync.cs`. Test: `tests/GS.Mounts.LocalServer.Tests/HealthFactsTests.cs`.

**Interfaces — Produces:**
```csharp
bool MountSession.LostToFault;                       // set: link lost, connect failed, reconnect after sleep failed
DateTime? MountSession.ConnectedSinceUtc;
IReadOnlyCollection<int> ISettingsService.ResetSlots => [];   // reset on load; leaves on that slot's next save
IReadOnlyList<PulseEntry> PulseHistory.Since(int slot, DateTime utc);  // keeps 2000; Of() still returns the last 100
public interface IClockSync { bool? SourceKnown { get; } }    // in Abstractions.Health; null until first read
IClockSync? SessionServices.ClockSync;
Func<IReadOnlyList<string>>? SessionServices.SerialPorts;
```
`LostToFault` clears on a successful open and on the owner's disconnect. `WindowsClockSync` reads every 60 s on a pool thread: unknown if the `w32time` service is not running or its `Parameters\Type` is `NoSync` (package `System.ServiceProcess.ServiceController`). `AlertWatcher` raises `server.clock` while `SourceKnown == false`. Serial ports from `System.IO.Ports.SerialPort.GetPortNames`.

- [ ] Failing tests: failed connect sets `LostToFault`, a later success clears it; lost link sets it; owner disconnect clears it; a slot whose value was reset on load is in `ResetSlots` and leaves it on save, other slots unaffected; `Since` returns pulses after the time, `Of` still 100; clock alert raised and resolved with a fake `IClockSync`.
- [ ] Run; fail. Implement. Pass.
- [ ] Commit: `Health: faults, reset settings, pulses and the clock`

### Task 8: The checks

**Files:** Create `Infrastructure/Health/HealthInputs.cs`, `HealthChecks.cs`. Test: `tests/GS.Mounts.Infrastructure.Tests/HealthChecksTests.cs`.

**Interfaces — Consumes:** Tasks 2–7. **Produces:**
```csharp
public enum ConfigurationFault { None, ResetToDefault, MissingSite, MissingAdapter, Invalid }
public sealed record HealthInputs(
    int Slot, SlotSettings Settings, bool Configured, bool Connected, bool LostToFault, bool Held, int Clients,
    DateTime? ConnectedSinceUtc, LinkState Link, TimeSpan? SampleAge, TimeSpan PollInterval, TimeSpan StaleLimit,
    PollTiming? Polls, LinkWindow? Window, IReadOnlyList<PulseEntry> Pulses, IReadOnlyList<Alert> Alerts,
    double? LimitMargin, ConfigurationFault Configuration, bool? ClockKnown, SlotContext Context,
    IReadOnlyList<IHealthCheckProvider> Providers);
public static class HealthCheckNames { // "link", "freshness", "pollRate", "roundTrip", "linkErrors",
    // "pulseLatency", "pulseAccuracy", "alerts", "limits", "configuration", "clock" }
public static IReadOnlyList<HealthCheckResult> HealthChecks.Evaluate(
    HealthInputs inputs, TimeSpan baselineRoundTrip, DateTime utcNow, IHealthText text);
```
`SinceUtc` is returned as `utcNow`; the service corrects it. Units: `ms`, `%`, `per 100`, `exchanges`, `deg`. Boundaries: freshness Warning when age `>` intervals × interval, Error `>` stale limit; poll rate `<` 80 / `<` 50; round trip `>` 2× / 5× baseline; link errors `>=` 1 / 5 (Unknown with no requests); latency `>` 1 / 3 exchanges (Unknown without an Express wait); accuracy `>` 2 / 10 ms p95 of |actual − requested|, accepted pulses of 5 minutes, Unknown unless one in the last 60 s; limits Warning `<=` 5, Error `<=` 0; configuration Warning for reset, Error otherwise; clock Warning only when known is false. Link: Degraded Warning, SerialFault Error.

- [ ] Failing tests: for every numeric check a theory at, just inside and just beyond each default boundary; a changed threshold is used; each Unknown case; link and configuration and clock cases; alerts check Amber/Red from `AlertHealth.Of`; provider results included.
- [ ] Run; fail. Implement. Pass.
- [ ] Commit: `Health: the checks and their thresholds`

### Task 9: The health service

**Files:** Create `Infrastructure/Health/MountHealthService.cs`. Test: `tests/GS.Mounts.Infrastructure.Tests/MountHealthServiceTests.cs`.

**Interfaces — Produces:**
```csharp
public sealed class MountHealthService(int slot, Func<HealthInputs> read, TimeProvider time, IHealthText text)
    : IMountHealthService, IDisposable { public MountHealth Evaluate(); public void Start(); } // 1 s ITimer
```
Behaviour: not configured, or not connected and not `LostToFault` → Grey, no checks but link. `LostToFault` → Red. `Held` → keep the last result. Overall = worst of Ok/Warning/Error. Worse applies at once; better after it has held 30 s (any worse evaluation restarts the wait); to or from Grey at once. Reason: green `OK · {n} clients`, otherwise `{Colour}: {worst check's explanation}`, with "recovering" while held back; Grey `Not connected` / `Not configured`. Checks sorted Error, Warning, Ok, Unknown, then by the order of `HealthCheckNames`, link always present. `SinceUtc` = when that check last changed status. History: one entry per overall change, dropped after 1 hour except the one in force at its start. Baseline: sample the window p95 each second; after 10 minutes connected, the median of those samples; before, `ExpectedRoundTrip`; restart when `ConnectedSinceUtc` changes. `Changed` when overall or reason changes.

- [ ] Failing tests with `FakeTimeProvider`: worst-of; Unknown ignored; both Greys; Red for lost to fault; worse at once; better at 30 s and not at 29 s; a worse blip restarts; history entries and expiry; baseline before and after 10 minutes and reset on reconnect; driver checks included and sorted worst first; a throwing provider gives one Unknown and the rest remain; held keeps the result; no call to `IAlertService` (inputs carry alerts only — assert a throwing alert service is never touched).
- [ ] Run; fail. Implement. Pass.
- [ ] Commit: `Health: one service per mount, with anti-flicker and history`

### Task 10: Wire into the server

**Files:** Create `LocalServer/Health/SlotHealthSource.cs`, `HealthText.cs`; modify `MountSession.cs`, `SessionServices.cs`, `Server.cs`, `ISlotDirectory.cs`, `SlotDirectory.cs`, `Localization/Strings*.resx`. Test: `tests/GS.Mounts.LocalServer.Tests/SlotHealthTests.cs`.

**Interfaces — Produces:**
```csharp
IMountHealthService MountSession.Health;
// IMountDriver implementations that also implement IHealthCheckProvider are its providers.
// SlotOverview gains: MountHealth? Health, int OpenAlerts, double? PollAchievedMs, double? PollTargetMs,
//                     HealthStatus PollStatus, int ComClients
MountHealthDetail ISlotDirectory.Health(int slot);
public sealed record MountHealthDetail(MountHealth Current, IReadOnlyList<(DateTime Utc, OverallHealth Overall)> History);
```
`OpenAlerts` = slot alerts that are `Open` and `>= Warning`.

- [ ] Failing tests on the simulator: unconfigured Grey; connected Green within 60 s with every spec check present; disconnect → Grey; failed connect → Red; evaluating while disconnecting throws nothing; suspended and resumed slot is never Red from freshness; `OpenAlerts` counts; every `HealthCheckNames` entry and reason key has text in all five languages.
- [ ] Run; fail. Implement. Reading inputs causes no `MountRequest` (assert the link's request count is unchanged across an evaluation of an idle, non-polling harness). Pass.
- [ ] Commit: `Health: evaluate every mount from what the server already holds`

### Task 11: Overview

**Files:** Modify `Pages/Overview.razor`, `OverviewViewModel.cs`, `app.css`, resx. Test: `tests/GS.Mounts.LocalServer.Tests/OverviewHealthTests.cs`.

Columns in order: Health (dot, reason, `⚠ N` linking `/notices?slot={n}`), Mount (Chooser name, ProgID, copy; link `/mount/{slot}`), Mount · driver · port ("—" if unconfigured; parts joined " · "), Clients (`ComClients`), Poll (actual / target) (`"81 / 50 ms"`, classed by `PollStatus`, "—" if not connected). Remove Link, Control, Fault, Polls/s. Clicking the Health cell sets the slot whose dialog Task 12 shows.

- [ ] Failing page tests (as `WebUiTests` fetch pages): the five headings and none of the removed; reason text for each of Green, Amber, Red, both Greys; `⚠ 2` with two open warnings and absent with none; poll cell class matches the check.
- [ ] Run; fail. Implement. Pass.
- [ ] Commit: `Overview: health in place of link and fault`

### Task 12: Health dialog and Notices by mount

**Files:** Create `Pages/HealthDialog.razor`, `ViewModels/MountHealthViewModel.cs`; modify `Overview.razor`, `Alerts.razor`, `AlertsViewModel.cs`, `app.css`, resx. Test: `MountHealthViewModelTests.cs`.

**Interfaces — Produces:** `MountHealthViewModel(ISlotDirectory directory, int slot, TimeProvider time)` with `Headline`, `Checks`, `Timeline` (segments with start fraction, width fraction, colour), `Refresh()` that reads at most once a second. `/notices?slot=n` opens with the mount filter set.

Dialog parts as the spec's "Health dialog", links: `/notices?slot={n}`, `/logs`, `/mount/{n}/charts`, `/mount/{n}/setup#health`. Escape and Close dismiss.

- [ ] Failing tests: headline "Amber because …"; checks worst first with link present; timeline widths sum to the hour covered; two refreshes within a second read once; `/notices?slot=2` shows only mount 2.
- [ ] Run; fail. Implement. Pass.
- [ ] Commit: `Health: the dialog, and notices for one mount`

### Task 13: Setup thresholds

**Files:** Modify `Pages/SlotSetup.razor`, `SlotSetupViewModel.cs`, resx. Test: `HealthSetupTests.cs`.

Section `id="health"`, heading "Health thresholds": amber and red boxes per editable check (limits amber only; freshness red empty means the stale limit), "Reset to defaults".

- [ ] Failing tests: shows defaults; saves a change; refuses red not worse than amber with the validator's message; Reset restores `new HealthSettings()`; the section is on the page.
- [ ] Run; fail. Implement. Pass.
- [ ] Commit: `Setup: health thresholds`

### Task 14: Help, documents and the whole suite

**Files:** `Help/Help{En,De,Fr,It,Zh}.razor`, `docs/PROGRESS.md`, `docs/specs/notices.md`, `docs/specs/mount-health.md` (status: built).

- [ ] Help: the Overview columns, colours, dialog, thresholds. `notices.md`: impact and kind, pointing to this spec.
- [ ] Run `dotnet test GS.Mounts.sln -c Release -m:1`; expect every test to pass. Record the count in `PROGRESS.md`.
- [ ] Run the server on the simulator and look at the Overview, dialog and Setup in the dark and night themes.
- [ ] Commit: `Health: help and progress`

### Task 15: Last Captured (added 2026-12-20, after the rest is built)

Spec section "Last Captured". Owner's decisions: nothing is kept across a restart; clearing is per server.

**Files:** Create `Infrastructure/Health/HealthEpisodeLog.cs`; modify `Infrastructure/Health/MountHealthService.cs`, `LocalServer/Sessions/SessionServices.cs`, `Server.cs`, `ISlotDirectory.cs`, `SlotDirectory.cs`, `Pages/Overview.razor`, `OverviewViewModel.cs`, `app.css`, `Localization/Strings*.resx`, `Help/Help{En,De,Fr,It,Zh}.razor`, `docs/PROGRESS.md`, `docs/specs/mount-health.md` (status). Tests: `tests/GS.Mounts.Infrastructure.Tests/HealthEpisodeLogTests.cs`, `tests/GS.Mounts.LocalServer.Tests/OverviewEpisodeTests.cs`.

**Interfaces — Produces:**
```csharp
public sealed record HealthEpisodes(int Count, OverallHealth Worst, DateTime LastStartUtc,
    TimeSpan AmberTime, TimeSpan RedTime);                       // in Abstractions.Health
public sealed class HealthEpisodeLog(TimeProvider time) {
    public void Changed(int slot, OverallHealth shown);          // from the service, on each change of the shown colour
    public void Tick(int slot, OverallHealth shown);             // once a second, adds time
    public HealthEpisodes? Of(int slot);                         // null when there were none
    public void Clear(int slot);
}
HealthEpisodes? SlotOverview.Episodes;  void ISlotDirectory.ClearEpisodes(int slot);
```
One log per `Server`, shared by every session, so a second viewer sees the same record. Nothing is written to disk. The service reports the colour it **shows** (after anti-flicker), so a flicker that returns inside the 30 s wait is one episode, and a short blip counts for the whole wait. Rules: an episode starts when the shown colour leaves Green for Amber or Red; Amber to Red in the same run keeps one episode and raises `Worst`; Green or Grey ends the run. `Tick` adds a second to Amber or Red time only while shown, and a gap longer than 5 s between ticks adds nothing. `Clear` empties the slot's record; a run in progress stays open but is not counted again, and its later seconds are not added until a new episode starts.

Overview cell, after Health, heading "Last Captured": a button "Red ×2" (worst colour word and count, with a dot; never colour alone) that opens `EpisodesDialog`; empty when `Episodes` is null. The dialog lists each run, newest first, with start (time of day, and the date when not today), worst colour, Amber and Red time and "Still going"; it holds the **Clear** button (`ClearEpisodes`, which also closes it) and Close. `HealthEpisodes.Items` carries one `HealthEpisode(StartUtc, Worst, AmberTime, RedTime, Ongoing)` per run, newest first, the latest `HealthEpisodeLog.MostListed` (100) only; wording in `EpisodeFormat`.

- [ ] Failing tests with `FakeTimeProvider`: Green throughout gives null; Amber then Green is one Amber episode; Amber then Red then Green is one Red episode, with Amber and Red time apart; two runs are two episodes and `LastStartUtc` is the second; Grey ends a run; through the real service: a flicker inside the 30 s wait is one episode, and a short blip is Amber for the whole wait; a 10 s gap between ticks adds nothing; `Clear` empties slot 2 and leaves slot 3; clearing during a run does not start a second episode, and a later run does; two directories over one log see the same record; a new `Server` starts empty; evaluating raises no alert (a throwing alert service is never touched). Log: each run listed with its own start, colour and time; ongoing marked; listed times add up to the totals; only the latest 100 listed though all counted. Page tests: the heading "Last Captured"; the cell text "Amber ×1" and "Red ×2" only; empty when none; no Clear in the cell; opening and closing the list; Clear goes to the directory and closes the list; `EpisodeFormat` words for seconds, minutes, hours and today or another day.
- [ ] Run `dotnet test GS.Mounts.sln -c Release --filter "FullyQualifiedName~Episode"`; expect compile failure.
- [ ] Implement. Add the strings in all five languages and the help text. Run the Infrastructure and LocalServer tests; expect all pass.
- [ ] Run the server on the simulator: force a fault, let it recover, and look at the cell in the dark and night themes; press Clear in a second browser and see it clear in the first.
- [ ] Update `PROGRESS.md` with the new test count and set the spec's status line to built.
- [ ] Commit: `Overview: the Last Captured button and its list`
