# Client watchdog, Rule 3 (a client's program has exited) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** When an ASCOM client's program exits, stop the axis it was moving within about a second, forget its activity, say so, and show program names instead of "A client".

**Architecture:** The first COM call of each client instance reads the caller's process id (`ClientProcesses.TryGetCallerPid`, proven by the spike), turns it into a `ProcessIdentity` (id, file name, start time) through an `IProcessTable`, and stores it on the client's `ConnectionRegistry` entry. The existing once-a-second `ClientWatchdog` tick asks the table whether each identified client's program is still the same running process. Rule 3 reuses the watchdog's disconnect path to stop an owned axis.

**Tech Stack:** .NET 10, xUnit + Shouldly, Blazor Server, Win32 `OpenProcess`, `QueryFullProcessImageName`, `GetProcessTimes`, `GetExitCodeProcess` through P/Invoke.

**Spec:** `docs/specs/client-watchdog.md`, section "Rule 3" (approved Dec 16). Builds on Rules 1 and 2 (commit `229ae6f`), plan `docs/plans/2026-12-16-client-watchdog.md`.

## Global Constraints

- Off means off: with the watchdog off, or `WatchProcesses` off, no process id is read and no process is opened.
- The process id is read once per client instance, not per call; the call path gains one volatile read and no system call after the first call.
- An exit is not a disconnect: the mount is not closed, `_clients` membership is untouched, and Rule 2's gone-time is not shortened.
- Only stop, never start: the same rule as Rules 1 and 2. A stop for an exited owner is the existing `ClientGone` path (retries, confirmation, `failed`).
- Names are a program's file name without a path or an extension; no path, command line or user name is read, logged or shown.
- `slot{n}.watchdog.exited`: Info, Event, health impact None, in no phone group. The rest of the alerts are unchanged.
- `WatchProcesses` defaults on and has an effect only when `On` is on; an old settings file loads with it on; no settings migration.
- Strings in all five resx files, `Hint*` titles on buttons, help in five languages, GPL header and XML docs on source files. No commit or push unless the owner says "commit and push". Work on a branch `client-watchdog-rule3` cut from `main`.
- Tests never depend on real processes except the one `[Slow]` table test and one `[Slow]` session test, which start their own short-lived child and stop only that.

## Review Focus

- A reused process id (same id, different start time) counts as exited, not alive.
- A client that disconnects normally while its program keeps running raises no `exited` alert, and one that exits after its entry was removed raises none.
- A program with several COM instances: all go together, the alert names the program once per instance entry dropped but the axis is stopped once.
- A process that cannot be opened (an elevated client under a non-elevated server) or an id that cannot be read: logged once, left unwatched, never treated as exited.
- A table that throws on a tick is taken as "still running" and does not end the timer.
- An exit seen while the mount is closing or sleeping raises no false `failed`.
- A call in progress from an exited program stops blocking Rule 2 (the entry is dropped).
- After wake, programs that died during sleep are seen on the next tick, not skipped by `Restart`.

---

### Task 1: Setting and alert key

**Files:**
- Modify: `src/GS.Mounts.Abstractions/Settings/WatchdogSettings.cs`, `Monitoring/AlertCatalog.cs`
- Test: `tests/GS.Mounts.Infrastructure.Tests/WatchdogSettingsTests.cs`; `tests/GS.Mounts.LocalServer.Tests/AlertCatalogTests.cs`; the group theory in `PhoneSettingsTests.cs`

**Interfaces:**
- Produces: `WatchdogSettings.WatchProcesses` (`bool`, default true); `AlertCatalog.WatchdogExited(int slot)` = `slot{n}.watchdog.exited`, Info, Event, HealthImpact none.

- [ ] **Step 1: Write the failing tests.** `Defaults_include_watching_processes_on`; `An_old_slot_file_without_it_loads_with_it_on`; it survives a save and load when false. Catalog: `slot3.watchdog.exited` exists as Info Event with no health impact; a group row asserting it is in **no** phone group.
- [ ] **Step 2: Run them.** `sh /tmp/wiz.sh GS.Mounts.Infrastructure.Tests "FullyQualifiedName~Watchdog"`; Expected: compile errors, then FAIL.
- [ ] **Step 3: Implement** `WatchProcesses { get; init; } = true` with an XML doc, and the catalog entry and helper. Check whether any catalog test requires every key to be in a group and, if so, extend its exemption list by this one key with a comment.
- [ ] **Step 4: Run** Infrastructure `Watchdog` and LocalServer `AlertCatalog|PhoneSettings`; Expected: PASS.

### Task 2: The process table

**Files:**
- Create: `src/GS.Mounts.LocalServer/Sessions/IProcessTable.cs`, `src/GS.Mounts.LocalServer/Com/WindowsProcessTable.cs`
- Modify: `src/GS.Mounts.LocalServer/Com/ClientProcesses.cs` (already holds `TryGetCallerPid`)
- Test: `tests/GS.Mounts.LocalServer.Tests/WindowsProcessTableTests.cs`

**Interfaces:**
- Produces: `public sealed record ProcessIdentity(int Pid, string Name, long StartTicks)`; `public interface IProcessTable { ProcessIdentity? Identify(int pid); bool IsRunning(ProcessIdentity identity); }`; `public sealed class WindowsProcessTable : IProcessTable`.
- `Identify` returns null when the process cannot be opened or queried. `IsRunning` is true only when the process with that id exists, is not exited, and has the same start time; it never throws (any failure to look is "running" so nothing is stopped on a doubt) except that a positively exited or replaced process is false.

- [ ] **Step 1: Write the failing tests** (`[Slow]` for those starting a process): `Identify_names_this_process_without_path_or_extension` (name equals the current process's file name without `.exe`; `Pid` equals `Environment.ProcessId`); `Identify_returns_null_for_an_id_that_does_not_exist` (use an id no process has, such as a just-ended child's); `A_running_child_is_running_and_an_ended_one_is_not` (start `cmd /c ping -n 30 127.0.0.1 >nul` or the dotnet host sleeping, identify it, assert true, kill it, wait for exit, assert false); `The_same_id_with_another_start_time_is_not_the_same_process` (identity of this process with `StartTicks + 1` is false).
- [ ] **Step 2: Run them.** `sh /tmp/wiz.sh GS.Mounts.LocalServer.Tests "FullyQualifiedName~WindowsProcessTable"`; Expected: compile errors, then FAIL.
- [ ] **Step 3: Implement** `WindowsProcessTable` with `OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION)`, `QueryFullProcessImageName`, `GetProcessTimes` (creation time as the start), `GetExitCodeProcess` (not 259 means exited), handles closed in `finally` (use `SafeHandle` or `try/finally CloseHandle`). The `IProcessTable` and the record get XML docs and the GPL header.
- [ ] **Step 4: Run** the same filter; Expected: PASS. Kill only the child the test started.

### Task 3: Identity on the registry entry and the first call

**Files:**
- Modify: `src/GS.Mounts.LocalServer/Sessions/ConnectionRegistry.cs`, `src/GS.Mounts.LocalServer/Com/ComObjectBase.cs`, the COM context class that supplies `Clock` (find it from `_context.Clock`) so it also supplies `IProcessTable Processes`
- Test: `tests/GS.Mounts.LocalServer.Tests/ClientActivityTests.cs`, `ClientProcessIdentityTests.cs`

**Interfaces:**
- Consumes: `IProcessTable`, `ProcessIdentity` (Task 2).
- Produces on `ConnectionRegistry`: `bool WatchProcesses { get; set; }` (false by default; `Reset` leaves it); `bool NeedsIdentity(long client)` (true when processes are watched, the client is a COM client with an entry, and no attempt was made); `void SetIdentity(long client, ProcessIdentity? identity)` (null records "tried, unreadable"); `ClientActivity` gains `ProcessIdentity? Identity` and `bool Unreadable`; `bool Forget(long client)` drops only the activity entry (not `_clients` membership) and returns whether one existed.
- `ComObjectBase.Call`: after `Enter`, `if (clients.NeedsIdentity(InstanceId))` reads `ClientProcesses.TryGetCallerPid`, asks `_context.Processes.Identify`, and calls `SetIdentity`; a failure of either records null and never fails the call.

- [ ] **Step 1: Write the failing tests.** Registry: `NeedsIdentity` is false when `WatchProcesses` is off, false for the web id (-1), true once after a touch, false after `SetIdentity` (with an identity and with null); `Forget` drops the entry and keeps `Contains`; `Reset` forgets identities. Call path with a fake `IProcessTable` and a stubbed pid source: the first COM call identifies once and a second does not call `Identify` again; with `WatchProcesses` off `Identify` is never called; a throwing table leaves the call succeeding. (Make the caller-pid read injectable on the context so tests need no real RPC; the default is `ClientProcesses.TryGetCallerPid`.)
- [ ] **Step 2: Run them**; Expected: compile errors, then FAIL.
- [ ] **Step 3: Implement** as in Interfaces. The identity fields live on the registry `Entry`, written with `Volatile`/`Interlocked` so the call path takes no lock and allocates nothing once known.
- [ ] **Step 4: Run** `ClientActivity|ClientProcessIdentity` and the existing COM tests (`FullyQualifiedName~Com`); Expected: PASS.

### Task 4: Rule 3 in the watchdog

**Files:**
- Modify: `src/GS.Mounts.LocalServer/Sessions/ClientWatchdog.cs`, `Sessions/WatchdogTarget.cs` only if needed
- Test: `tests/GS.Mounts.LocalServer.Tests/ClientWatchdogExitTests.cs`; extend `WatchdogFakes.cs` (`FakeProcessTable` with `Add(identity)`, `Exit(pid)`, `ReplaceStart(pid)`, `Throw`, and a `WatchdogRig` that passes it and sets `Clients.WatchProcesses`)

**Interfaces:**
- Consumes: Tasks 1 to 3.
- Produces: `ClientWatchdog` takes an `IProcessTable` constructor parameter (null means Rule 3 off); `Tick` checks identified clients each pass when `On && WatchProcesses`; `ClientWatchdog.ClientName(long client)` returns the program name or `Client {id}` (use whatever fallback wording the existing messages use for a nameless client).

- [ ] **Step 1: Write the failing tests** (rig, fake clock and fake table): `An_exited_owner_has_its_axis_stopped_within_a_tick_and_moveaxis_names_it`; `An_exit_with_no_owned_axis_only_raises_exited`; `The_exited_client_is_forgotten_and_a_call_in_progress_no_longer_holds_off_rule_2` (Rule 2 then acts at the gone-time from the last real activity); `A_reused_process_id_counts_as_exited`; `A_client_that_disconnected_first_raises_nothing_when_its_program_later_exits`; `Two_instances_of_one_program_stop_the_axis_once_and_each_is_forgotten`; `An_unreadable_client_is_logged_once_and_never_treated_as_exited`; `A_table_that_throws_is_taken_as_still_running`; `Watching_off_asks_the_table_nothing`; `An_exit_does_not_disconnect_or_close_the_mount` (the registry still `Contains` it; no target `StopTracking`); `An_exit_seen_after_dispose_raises_nothing`; `A_program_that_died_during_sleep_is_seen_on_the_next_tick_after_Restart`.
- [ ] **Step 2: Run them**; Expected: compile errors, then FAIL.
- [ ] **Step 3: Implement** `CheckProcesses()` in `Tick` after the `On` check and before Rule 1 and 2: for each `Snapshot()` entry with an identity, `!_processes.IsRunning(identity)` → `Exited(client, identity)`; `Exited` calls the existing owner-stop path with the reason `"exited"` (so the Critical `moveaxis` message reads "NINA exited"), then `_clients.Forget(client)`, raises `WatchdogExited` once with the program name and whether an axis was stopped, and logs it. An entry with `Unreadable` and not yet logged is logged once. Wrap in the tick's existing catch.
- [ ] **Step 4: Run** `FullyQualifiedName~ClientWatchdog`; Expected: PASS.

### Task 5: Wiring, names and a real-process session test

**Files:**
- Modify: `src/GS.Mounts.LocalServer/Sessions/MountSession.cs` (`StartWatchdog`, `ConnectAsync`, `ApplySettings`), the COM context construction in `Server.cs`/the host, `Web/MountPanel.cs`, `src/GS.Mounts.Abstractions/Ui/IMountPanel.cs`
- Test: `tests/GS.Mounts.LocalServer.Tests/ClientWatchdogSessionTests.cs` (extend)

**Interfaces:**
- Produces: `MountSession` sets `_clients.WatchProcesses = settings.Watchdog.On && settings.Watchdog.WatchProcesses` wherever it sets `Enabled`, and gives the watchdog the real `WindowsProcessTable`; `WatchdogStatus.ClientSecondsAgo` becomes `IReadOnlyList<WatchdogClient>` where `public sealed record WatchdogClient(string? Name, int SecondsAgo)`, and `WatchdogLine` follows (update the existing Rules 1 and 2 tests that read the old list).

- [ ] **Step 1: Write the failing tests.** `[Slow]` Simulator: a real child process is registered on a client entry (`SetIdentity` from the real table), the client owns a `MoveAxis` through the telescope, the child is killed, and within three seconds the axis is stopped and `watchdog.exited` is raised naming the child's program; `Changing_WatchProcesses_off_in_settings_stops_watching`; `Status_names_the_clients` (a named client and a nameless one).
- [ ] **Step 2: Run them**; Expected: compile errors, then FAIL.
- [ ] **Step 3: Implement** the wiring and the record change. Names in the three message sites that said "A client" use `ClientName`.
- [ ] **Step 4: Run** `FullyQualifiedName~ClientWatchdog|FullyQualifiedName~WatchdogPage`; Expected: PASS.

### Task 6: Card, state line, strings and help

**Files:**
- Modify: `src/GS.Mounts.WebUI/ViewModels/SlotSetupViewModel.cs`, `Pages/SlotSetup.razor`, `Pages/MountStateBar.razor`, five `Strings*.resx`, `Help/Help{En,De,Fr,It,Zh}.razor`
- Test: `tests/GS.Mounts.LocalServer.Tests/WatchdogPageTests.cs`

**Interfaces:**
- Produces: view-model `WatchdogProcesses` (bool, loaded and saved); resx keys `WatchdogProcesses`, `TipWatchdogProcesses`, `WatchdogAgoNamed` (`{0} {1} s ago`, placeholders match across languages); the state bar shows "Clients: NINA 2 s ago, 1 s ago".

- [ ] **Step 1: Write the failing tests.** The card has the checkbox and saves and reloads it; the state bar shows a client's name when it has one and the plain age when not. LanguageTests and ButtonTipTests must still pass.
- [ ] **Step 2: Run them**; Expected: FAIL.
- [ ] **Step 3: Implement** them, with real translations (fewer than 25 identical-to-English strings per language), a help paragraph in each language under the `watchdog` section, and nothing about paths or users.
- [ ] **Step 4: Run** `WatchdogPage|LanguageTests|ButtonTip|Help`; Expected: PASS.

### Task 7: Full runs and the record

- [ ] **Step 1:** Run all four suites one at a time (`Core`, `Drivers`, `Infrastructure`, `LocalServer`, about 7 minutes for the last), with nothing else building; Expected: all PASS.
- [ ] **Step 2:** Add a "Differences from this plan (recorded as built)" section to this file and update the Rules 1 and 2 plan's note that Rule 3 is deferred.
- [ ] **Step 3:** Final whole-branch review by a fresh reviewer on the most capable model, with the Review Focus above; fix Critical and Important findings in one pass, test first.
- [ ] **Step 4:** Report to the owner: rulings, deferred minors, the by-hand checks (kill NINA from Task Manager during a `MoveAxis`; close NINA and see "NINA exited"; run a program elevated and see the one log line), and that nothing is committed.

## Differences from this plan (recorded as built)

- Task 1: the tests and the code were written together, so their RED run was not watched; the other tasks watched a compile-error RED first.
- `ComContext` takes two optional constructor arguments, `IProcessTable? Processes` and `Func<int?>? CallerPid`; `Server.cs` passes a `WindowsProcessTable`. Null `Processes` means no program is ever named.
- The name lookup in `ClientWatchdog` is private (`NameOf`), not a public `ClientName`; names are cached per client so a message sent after the entry was forgotten still has it.
- One `exited` alert is raised per program (grouped by process id), not per client instance, and it says whether an axis is being stopped.
- Tasks 5 and 6 were built together because the state-bar record change (`WatchdogClient`, in `Abstractions/Ui/IMountPanel.cs`) touches both; the Rules 1 and 2 tests that read `ClientSecondsAgo` now read `Clients`.
- The "Off" help entry in five languages was reworded: a crashed program is only caught by the two timed rules when the program check is off.
- The real-process session test makes a child `ping` the caller through the context's `CallerPid`, because the test's own process is the caller of every real call.

## Deferred minors, taken up on Dec 17

Fixed, each with a test: an exit code of 259 (the process is waited on, with the exit code as the fallback for a handle that cannot wait); a program path over 1024 characters (the buffer grows); a table that keeps throwing (logged once per message); programs exiting in one check (one alert naming all); `WatchProcesses` cleared when the mount closes and set again on a wake; "could not tell which program" said once per client, not once per watchdog; the process table is a `SessionServices` member, so tests can swap it.

Left as they are, on purpose: a reused process id that refuses to be opened reads as running (Windows gives no way to tell, and Rules 1 and 2 still cover the client; the safe direction); the first call of a client costs one extra dictionary read (no system call, not measurable); two first calls at once both look the program up (harmless, the first write wins).
