# Code review, January 1

The code at `8e1d1768` (`main`, three merges after release 0.1.20), read between 04:05 and 05:00. Reviewers each took
one area. They read the code that changed since `53af734` (release 0.1.9, the last code reviewed) first, then the rest
of the area as time allowed. The reviewers read only: they built, ran and changed nothing. Seven small fixes followed
the same night: see "What was done".

"Confirmed" means the reviewer followed the code to the end; "plausible" means part of the path was not followed.
"Checked" in the last column means the lead reviewer read the code as well and agrees. No finding was shown by a
test, and none was tried on a mount, a phone or with PHD2.

In all: no high finding, 15 medium (M1 to M11 below, two under "The ASCOM driver surface" and two under
"`PointingLayer.cs`, threads") and the rest low. Nothing found loses the user's settings files.

## Medium

| # | Area | Finding | How |
|---|---|---|---|
| M1 | Pointing model | **A sync is recorded on the wrong pier side on a Sky-Watcher in the north (unflipped, declination below 0°), and on any German mount in the south (unflipped, declination above 0°).** `PointingModelService.RawMount` (`:753`) wraps the raw angles to ±180°, `MountToApp` makes axis 2 `180 - axis2`, so app axis 2 comes out near 355°, and `AxisGeometry.SideOfPier` (`:143`) tests it unwrapped. `Flipped`, Δh and Δδ are right, so the fit is unharmed; but `Coverage()` (`:2501`) counts East and West from the stored side, so "both pier sides" in Measurement Trusted and the scoring can be met from one side | Confirmed; checked |
| M2 | Settings | **A key removed from a dictionary setting is never removed from the file.** `SettingsJson.Merge` (`:60`) lays new keys over a copy of the old object. A gamepad button cleared on the page (`GamepadViewModel.Clear`) is bound again after a restart. A button learned for another action leaves two actions on one button in the file; the validator then refuses `gamepadButtons` at the next start and every learned button is lost. `PhoneAlerts.Groups` is the other dictionary and was not traced. `GamepadTests` checks memory only, never a reload | Confirmed; checked |
| M3 | Link | **The wait between reopen attempts after a serial fault doubles without limit and cannot be interrupted.** `MountLink.ReopenAndStop` (`:641`): 250 ms doubling, so 0.75 s at the default 3 attempts, 128 s at 10, about 36 hours at the 20 the validator allows. No stop is sent and "connection lost" is not said until the last attempt. A Disconnect meanwhile gives up after 35 s and disposes the link while its thread sleeps; on waking the thread opens the port again with no claim | Backoff confirmed and checked; the reopen after dispose plausible |
| M4 | Sessions | **A link that is given up leaves the pointing model's frame saved as "left in order".** `MountConnection` (`:433`) clears `_serialFault` on `Disconnected` before calling `lost(this)`, so `ClosePointingModel` (`:668`) calls `Disconnect(orderly: true)`, against its own comment and spec 10.3. The same at `53af734`. What the next connect does with it was not traced | Confirmed; checked |
| M5 | Server settings page | **A refused save still changes the phone PIN.** `ServerSettingsViewModel.Save` (`:441`) calls `SetPin` and `SetCertificatePassword` before `_setup.Save`; `SetPin` takes effect at once. If the save then throws (a value the validator refuses), the page says refused, but every phone is revoked and the new PIN is in force | Confirmed; checked |
| M6 | Pointing model | **Import, then undo-delete, leaves two models with one Id.** `PointingModelLibrary.Import` (`:543`) keeps the file's Id unless a live model has it; `Undo` (`:602`) does not look. Export A, delete A, import the file, undo the delete. `Find()` returns the first, so the second can never be chosen and deleting it deletes the first | Confirmed |
| M7 | Pointing model | **A measurement with `UncertaintyArcsec` 0 stops the pointing model at every connect.** `PointingModelStorage.Sound`/`Finite` (`:438`) ask only that it is finite; the fit scales by 1/0, gets NaN and `JacobiSvd` throws. Needs a hand-edited or damaged `.gspm.json`; the import is written before the fit throws, and the bad model need not be the active one. `LoadPoints` also does not check that `RawCounts` and `RawDegrees` have two entries | Confirmed |
| M8 | Settings | **After a run that could not save, a stale "parked" mark is trusted.** When the pre-upgrade copy cannot be written, `JsonStore` uses the file read-only (`:346`); `Save` (`:159`) then skips the write without throwing, so `MountConnection.Save` returns true and the "park not saved" alert is resolved. Unpark and slew in that run, and the next start takes the mount to be parked where the file says. The run does carry the "not written to disk" warning. Rare: needs a failed copy at an upgrade | Confirmed |
| M9 | Secure pages | **Issuing the server certificate can throw a type nothing catches.** `LocalCa` (`:175`) asks for 397 days from an hour ago; if that is outside the authority's own validity, `CertificateRequest.Create` throws `ArgumentException`, and `Server.SecurePages` (`:144`) catches only three other types. Cases: the authority was made while the clock was ahead and the clock was then put right; or the authority has under 397 days left (it is remade only under 30) | Path confirmed; that `Create` checks the issuer's dates is from memory |
| M10 | Link health | **The recorded pulse wait is wiped within the same second.** `LinkWindowRecorder.Request` (`:50`): `!(second.ExpressWait >= wait)` is true when `wait` is null, and `MountLink` (`:284`) passes null for every Express request but the first of a pulse group. `MaximumExpressWait` is usually null, so the pulse-latency health check reads Unknown or too low | Confirmed; checked |
| M11 | Sessions, COM | **`Connected = false` from a program that never connected closes a mount left open for the watchdog.** `TelescopeComBase.Connected` (`:149`) does not ask whether the object is connected; `MountSession.DisconnectAsync` (`:638`) removes nothing, finds no clients and closes. A watchdog park under way is cut off with no alert | Confirmed; checked |

## Low

### Core and drivers

The geometry was traced by hand for north and south, German (plain and mirrored) and fork, and came out consistent:
the GoTo side, flips, the hour-angle limits, the guard, tracking rates and pulse signs, and the Sky-Watcher step, rate
and period conversions.

- **A park is not covered by the "let go" guard** (`PointingLayer.Park` `:2090`, `MountParking.Park`). It does not go
  through `Begin`. With a driver call hung past 10 s during a park and an abort: commands are refused as "parking"
  until the stuck thread returns; its GoTo and stops still reach the mount; and a second `Park()` gets the old task
  with a new motion, which ends as a fault with no park. Confirmed; needs a hung link.
- **The east hour-angle limit is judged absolutely while tracking** (`PointingLayer.UpdateAt` `:957`, `Reached`
  `:3153`). Run east past the limit with MoveAxis (it coasts past), switch tracking on: tracking carries it back
  inside, yet the layer stops it, or parks it, until it is nudged west. Confirmed; not checked against a decision.
- `ParkedChanged` is raised unguarded after `_parked` is set (`MountParking`): a handler that throws leaves AtPark
  true with a fault and a failed park. Plausible: the handler was not read.
- `Nmea` numbers accept "NaN" and "Infinity", so a GPS sentence with a good checksum can give a fix with NaN in it.
  Plausible.
- `PecCurveFitter.Fit` takes its count, span and one-turn test before dropping non-finite samples; too few finite
  samples gives `InvalidOperationException`, not the `ArgumentException` callers expect. `PecResync.Squares` likewise.
  Confirmed; no caller traced that hands such samples in.
- `SpiralSearch.FieldOfView.Camera` (`:119`) uses 3460 for arc minutes per radian (3437.75): 0.65 % too wide. May be
  carried over from GSServer.

### Pointing model

- After a copy-forward, a fresh sync within 1° of a copied one is set aside as its "Duplicate"
  (`MeasurementSelection.Judge` `:58` assumes oldest first; `BringForward` appends the older copies after the new
  syncs). Confirmed.
- Undoing a series can put unconfirmed syncs into the fit while the frame is still Uncertain (`Resume` `:709`, from
  `UndoSeries`). Plausible: the intent for `UndoSeries` is not stated.

Found sound: the model terms and their signs, the fit and its units, the frames and their shifts, NaN guards before
display.

### Sessions

- A PEC curve file with `"a": null` or `"b": null` throws `NullReferenceException` out of `PecEngine.Load` (`:1366`):
  every file after it is not read until a restart. On import the same goes to the caller in place of the refusal.
- `DriftAlignService.Stop` (`:419`) calls `AbortSlew` before cancelling. If the slot is held (the process ending)
  that throws out of `MountSession.Dispose`: the PEC engine, site pushes, PHD and health are not disposed and the
  close is never queued. Path confirmed; the timing plausible.
- PEC playback can start after the engine is disposed (`SetPlayback` does not look at `_disposed`), and is then
  never stopped. Narrow, at disposal only.
- Link state changes are handed to the pool one by one (`MountConnection` `:420`), so SerialFault and Disconnected
  close together can be handled out of order: `_serialFault` stays true and a fault is reported on a recovered link.
  Plausible.
- A wake's reconnection that ends during shutdown clears the "server is ending" hold (`ResumeAsync` against
  `EmergencyShutdown`).
- A connect that times out for the caller after 30 s still completes and registers the client, which holds the mount
  open.

### Link, pulses, logging, alerts, PHD2

- `PulseWorker` (`:274`, `:311`): a pulse that fails with anything but `MountException` after its start is neither
  restored nor stopped, so the axis stays at the guide rate. The missing stop is confirmed; whether such an exception
  arises in practice is not.
- `PulseWorker.Pulse` (`:149`) throws "did not start in time" after 5 s without cancelling the job, which then runs.
- `MountMonitor.Route` (`:387`): an Error whose log write throws is never alerted and never shown. On every error
  when the file cannot be opened, as with a second server on the same folder.
- Log files never roll, and old logs are deleted by creation time (`MountMonitor` `:104`, `:448`): a server that ran
  more than 7 days has its whole log deleted at the next start, yesterday's lines included.
- `MountMonitor.Written` (`:343`) takes an entry with an empty method for a link entry. No such caller today.
- `PushoverSender`: a message Pushover accepted can be reported as failed (odd JSON body), or sent twice (body stalls
  after 2xx).
- `Phd2Client`: a late `SettleDone` can complete the next dither (plausible); an exception from a subscriber ends the
  reader with the socket left open; a line with no end grows memory without limit.
- `ProcessSampler.Dispose` disposes `_stop` after a 2 s join whether or not the thread ended; a late sample then
  throws unhandled at shutdown. Plausible.

### Settings, import, sites

- The preview import (`MountSettingsMap.Site`, `GsServerImport.Link` `:630`) drops the horizon and the site name that
  a mount file carries: the slot gets a new site with a flat horizon and nothing says so. The whole-file import keeps
  it.
- `SettingsFiles.ImportSlot` (`:70`) takes `PhoneAccess`, `AllowRawCommands` and `ControlMode` from the file, where
  `ImportServer` keeps who may reach the server out of a file's hands.
- A null `pec.lineage` passes the validator (`:333`) and then throws at every connection in `StartStepCount`.
- An exception from one slot that is neither `JsonException` nor `NullReferenceException` condemns the whole file
  (`SettingsReader` `:212`). Only trigger found: a slot with both `"slot"` and `"Slot"`. Plausible.
- `UiLog.Changed` can name `DriverSettings` as altered when it is not (compares `JsonNode` by reference). Log only.
- `SiteManager.Delete` holds its lock while raising `SlotChanged`. Plausible deadlock; listeners not read.

Found sound: the atomic write and its half-failure retry, null-filled, empty and torn files, newer-version files,
upgrade backups and their pruning, NaN in every double the validator checks.

### Settings kept by version (`Infrastructure/Support`)

No state was found that loses or mixes the user's files. `SetContents.Strip` removes `accessCodeHash` and the ntfy
topic from what a package carries.

- A `.set-apart` mark that cannot be deleted is neutralised only when a set was filed (`VersionFolders.Unmark`
  `:606`); otherwise the next run files the ordinary newest set as not-put-back and says settings were not restored.
- The in-place update never removes a set's Pec or PointingModels when the live folder is gone altogether (`:865`).
- "File missing, .bak present" is treated as momentary but can last a run (`LiveOnce` `:1511`): no set is written
  and the failed-copy alert stays. Conservative. Plausible.
- An entry named `1000000000` in Earlier (by hand only) leaves no next number and every write fails.

### Server: web, COM, phone, gamepad, desktop

Found sound: the LAN guard's path rules, the PIN post's origin check, cookie signing, the circuit page gate, the
update check (nothing downloaded or run), `/export/pec/{name}`, the desktop pipe and navigation guard.

- `SetupCoordinator.RequestSetup` (`:47`): when the first caller's window cannot be opened, a second caller that
  joined waits out the 15-minute limit.
- `AccessPin.Key` (`:231`): a damaged saved key throws `FormatException` on every LAN request (500s), not "lets
  nobody in". Fails closed.
- A phone's hand-control circuit counts as "a page is open" (`Server.cs` `:511`), so a client connecting shows
  nothing on the computer.
- `GamepadController` (`:107`): a button's release is forgotten before the stop is sent, and a failed stop is
  swallowed, so the pad never sends it again. Plausible.
- `GamepadController` (`:104`): two actions on one button throws at every poll, swallowed: the pad is dead without a
  message. Reachable through M2.
- `DataLocation` (`:48`): an empty `datadir.override` starts the server on defaults, reading and writing nothing.
- `PhoneOutbox`: four collections are never pruned; a failing message with no alert id is retried for ever.
- `ComObjectBase` (`:71`): the client is entered before the `try`.

### Web pages

Found sound: phone page gating, the pad's sign chain, the dead-man heartbeat, event unsubscription, timers and
`InvokeAsync`, culture in parsing, the three-way merge saves, log file names, upload limits, CSV quoting.

- The phone handlers `Heartbeat`, `KeepCurrent` and `RateChosen` on `HcMount`, and `CloseSpiral` and
  `CancelAutoHome` on `HcActions`, do not ask `Allowed()` again. A revoked phone with an altered page can keep an
  axis it already holds moving; it cannot start a move.
- `AccessCodeHash` is stored as an unsalted SHA-256 of a three-digit PIN, though only "set or not" is used. Export
  and the support package strip it; a copy of `settings.json` itself gives the PIN away.
- `HcMount.OnParametersSet` (`:328`) adds `Browser.Lost += LetGo` at each change of slot and removes it once. Not
  reached in the normal flows.
- `CdcViewModel.Ask` clears `Busy` and `_asking` unconditionally in `finally`. Plausible.
- Two Charts cards (the tab and its own window, or two browser tabs) both write the slot's one chart log, every
  point twice (`ChartsCard` `:235`). Confirmed.
- PEC card: a refused Gain or Phase shift leaves the refused figure in the box (`PecCard` `:469`).
- `SlotSetupViewModel.FollowPositions` (`:509`) overwrites an unsaved meridian or horizon limit action when the
  mount type or driver is changed.
- `tour.js` (`:298`): the 6-second rescue timer is not cleared by `close()`. Plausible.

### Tests changed since the review of December 28

- Clock: `HandControlLimitTests.The_page_greys_the_arrow_that_would_go_further` (`:112`) fetches the page once; the
  panel gives no `PastLimit` on a stale reading (2 s), so a starved poll thread fails it. `HandControlSkyTests`
  fetches again until something is greyed. Plausible.
- Clock: `ExitedClientTests.The_last_program_to_exit_leaves_its_park_to_finish` (`:103`) relies on the watchdog's
  real 1 s tick landing inside a real-time park; on a stalled machine it can pass with the behaviour broken. The
  fake-clock test of the same rule is sound. Plausible, low.
- Reaches outside: `MountApiScriptTests` (`:55`, `:97`) start the computer's `powershell.exe` and `cscript.exe`;
  VBScript is an optional Windows feature.
- Misnamed: `DeveloperCardTests.The_card_comes_last_and_holds_only_the_tick_until_it_is_ticked` (`:209`) checks
  only "after the ascom card", and its check on the alerts card is empty if that card is not found.

### Installer, workflow and scripts

Found sound: a release cannot publish unless the build and tests passed; the tag is checked against
`Directory.Build.props`, the `.iss` and `CHANGELOG.md`; signing secrets are out of reach of fork pull requests; the
signing action is pinned; `gs-mounts-support.zip` is built and shipped; the settings folder is never uninstalled.

- **`Tools/verify.ps1` cannot install** (`:239`): it looks for `GreenSwampMounts*Setup.exe`, and the installer is
  `GSMounts-{version}Setup.exe`. `-Install` and `-Full` fail at that step every time, and CI has no install step, so
  no installer is install-tested by a script. Confirmed; checked.
- `Tools/verify.ps1` (`:231`) publishes only the server, not `GS.Mounts.Desktop`, and nothing empties `out\server`:
  `-Installer` on a clean folder builds an installer without the window program, on a used one with a stale one.
- **An upgrade removes the "start with Windows" entry** (`.iss` `:103` with `:143`): the old uninstaller deletes the
  HKCU Run value, and only the server puts it back at its next start. Upgrade, do not start the program, sign out:
  it does not start at sign-in. Confirmed by reading; that the silent uninstall deletes the value is from memory.
- A tag run never runs the Slow tests or fault injection (`build.yml` `:81`, `:86`). The file says "for now every
  run is a quick one".
- The old uninstaller's result is ignored (`.iss` `:150`), as are the exit codes of `/register` and `/unregister`
  (`:106`, `:109`): a failed registration finishes as a success with no Chooser entries.
- Setup passes `/{language}` with `/register`, which never reads it: the language picked in setup has no effect.
- The Desktop mutex has no `Global\` prefix, so setup does not see a window open in another session. Plausible.
- The setup log copied into `{app}` (`:155`) is left behind by the uninstaller, one more at each upgrade.
- Nothing compares versions: an older setup run over a newer install replaces it without a word.
- `ComRegistration` (`:182`) opens the merged `HKEY_CLASSES_ROOT`, so with a per-user registration present, machine
  writes and deletes can land on the user's copy. Plausible. A throw in the 64-bit view skips the 32-bit view and
  the Profile, against the comment at `:77`. Confirmed.
- No check that a tagged commit is on `main`; no top-level `permissions:` in the workflow.
- `tests/Test-Com.ps1` (`:52`): with the settings folder present and nothing registered (the state after an
  uninstall) it starts the server on the real settings and then kills it. Plausible.
- `tests/Test-Conform.ps1 -Installed` (`:91`) removes `settings.json*`, a `.bak` it did not make included.
- `Tools/verify.ps1` (`:240`) passes `/LOG=` unquoted; its "registration is gone" check (`:259`) looks where a
  ProgID is never written and checks no CLSID, APPID or Profile.

### The ASCOM driver surface

What ASCOM requires is stated from memory throughout. Found sound: the exception mapping, the enum values, the units
and signs of `RightAscensionRate`, `DeclinationRate` and pulses, the ranges, `Tracking` while parked, the async
members, `DeviceState`, the rate collections.

- **Medium: the target is one pair per mount** (`PointingLayer` `:1351`, `:1518`, `:2527`). Client A sets
  `TargetRightAscension` and `TargetDeclination`; before its `SlewToTarget` or `SyncToTarget`, another client's slew
  or sync, a GoTo from the page, or a spiral or PEC step overwrites it, and A goes, or syncs, to the other's
  coordinates. A refused slew also changes it (`:1518` writes before `RequireReachable`). Confirmed.
- **Medium: after any failed motion, `Slewing` throws on every read, for every client, until a later command
  happens to clear the fault** (`TelescopeComBase` `:290`, `PointingLayer.ClearFault` `:2963`). That includes "did
  not reach the target", which leaves a working mount. `AbortSlew`, `Tracking = false`, `Tracking = true` when
  already on, and `MoveAxis(axis, 0)` when still do not clear it. `Connecting` reports its failure once, by
  contrast. The mechanism is confirmed and checked; how each client reacts is not traced.
- `AbortSlew` with nothing slewing still stops both axes, waits, and re-sends the tracking rates; it cancels a guide
  pulse and any other client's MoveAxis (`:525`, `PointingLayer` `:1881`). A defensive abort while guiding
  interrupts tracking.
- `MoveAxis` on axis 2 is reversed by the page when the declination is mirrored (`MountPanel` `:971`) but not by the
  driver (`:533`), so a client's N/S comes out opposite to the page's on a Sky-Watcher in the north. Plausible:
  which is right for ASCOM is arguable.
- `RightAscensionRate` and `DeclinationRate` store any finite value before the axes are sent it; a refused rate
  stays stored and is sent again at the next `Tracking = true`. Plausible.
- With client site changes off, writing the site's existing value is refused, though the comment says it changes
  nothing (`:586`). May be intended.
- `Tracking` reads true for the whole of an equatorial slew whatever was set (GSServer's behaviour, by the comment).
- Both drivers report every Can flag true whatever the mount's mode; on an altazimuth mount `SideOfPier` reads a
  side and `DestinationSideOfPier` reads unknown.

### `PointingLayer.cs`, threads

The whole file was read for this. The stop paths all re-stop under `_commands` after `EndMotion`, and no motion was
found to survive a stop already in flight; sync and ReSync are sound against a stale poll.

- **Medium: `Slew()` waits with no limit while holding `_commands`** (`:1607`, `Task.WaitAny(started.Task, task)`).
  If the motion's thread is stuck in a driver call before it reports "moving", `AbortSlew` blocks for ever,
  `EmergencyStop` sends its first stop and then hangs, `Dispose` hangs, and every later command hangs. Needs a driver
  call that does not return, which is the case "let go" exists for. Confirmed.
- **Medium, or low if the session covers every caller: a command already waiting on `_commands` when a stop is asked
  for can run after the stop** (`:1088`, `:1824`, `:1903`). The lock is not first-in-first-out, and only the limit
  park looks at `_halts`. `MountSession` has a `Stops` counter for this; which callers consult it was not traced.
- `StartEquatorial` checks `_tracking` under `_commands` while the poll's limit stop clears it under `_apply`
  (`:1517` against `:951`): a GoTo can run with tracking off, arrive without tracking, and drop the limit park.
- A let-go FindHome thread switches tracking off on the live mount when its hung read returns (`MountParking`
  `:133`).
- `Settle` sets `_arrived` without looking at the token or "let go" (`:1627`): a let-go slew can mark a later one
  arrived, so tracking rates go to axes still being driven. Needs a hung read and a settle time above 0.
- `MoveAxis` that replaces a slew lets `Slewing` read false while the axes brake (`:1951`).
- A ReSync between a limit stop and its queued park does not count as "asked since", so the park is still made
  (`:813`).
- `_pastLimit` is written without `_apply` by `MarkSettled` (`:711`); an abort that lands as a park completes
  reports Abort though the mount ends parked; `RequireOffset` is checked outside `_commands`.
- Unlocked state with no motion consequence traced: `_parkPosition` and the target pair can be read torn;
  `FaultKind` can change before the first alert reads it; `Faulted` is raised with `_commands` held in three places
  against the comment at `:2957`; two discarded tasks.

## What was done

Seven changes were made between 04:25 and 04:35, on the local branch `review-fixes-2027-01-01`. Nothing was committed
or pushed. Each of the first four has a test that failed on the old code and passes on the new.

| Finding | Fix | Test |
|---|---|---|
| M1, pier side | `AxisGeometry.SideOfPier` takes an axis 2 of 270° or more, or -270° or less, as a whole turn on | `AxisGeometryTests.Pier_side_of_other_mounts` (355°) |
| M2, gamepad buttons | `SettingsJson.Merge` holds `gamepadButtons` whole, as it does `driverSettings`. `PhoneAlerts.Groups` was not looked at | `SettingsMergeTests` |
| M7, uncertainty of 0 | `PointingModelStorage.Sound` refuses a measurement from outside whose uncertainty is not above 0. The points log's own check is left: its change records carry 0 | `SettingsMergeTests` |
| M10, pulse wait | `LinkWindowRecorder.Request` leaves the recorded wait when a request did not wait for the lane | `LinkWindowTests` |
| M5, PIN | `ServerSettingsViewModel.Save` sets the PIN and the certificate password after the save, not before | none new; the existing server settings tests pass |
| M4, lost link | `MountConnection` keeps `_serialFault` set when the link is given up, so the frame is not saved as left in order | none new |
| `verify.ps1` | the install step looks for `GSMounts-*Setup.exe` | not run |

A second batch followed between 04:36 and 04:55, with no new tests of their own:

| Finding | Fix |
|---|---|
| M6, two models with one Id | `PointingModelLibrary.Import` gives the import an Id of its own when a deleted model has the file's |
| M9, certificate dates | `Server.SecurePages` catches `ArgumentException` too, so start-up says the secure pages could not be set up and goes on. The 5-minute recheck is not covered |
| A damaged access key | `AccessPin.Key` takes a key that is not Base64 as no key: nobody is let in and no request fails |
| A PEC file with no coefficients | `PecEngine.Load` passes it over and reads the rest; `Import` refuses it as not a PEC model |
| A refused Gain or Phase shift | `PecCard.Act` redraws the boxes after a refusal |
| `verify.ps1` publish | publishes `GS.Mounts.Desktop` as well, as `build.yml` does |
| `HandControlLimitTests` page test | asks for the page again until something is greyed, up to 30 s, as `HandControlSkyTests` does |
| A revoked phone's heartbeat | `HcMount.Heartbeat` lets go of everything when the phone is no longer allowed; `HcActions.CloseSpiral` saves nothing then. `KeepCurrent`, `RateChosen` and `CancelAutoHome` are left |
| `Browser.Lost` added at each change of slot | `HcMount` removes it before adding it |
| Two actions on one button | `GamepadController` gives the button to the first and the pad goes on working |
| NaN in a GPS sentence | `Nmea.Number` refuses a number that is not finite |
| Cartes du Ciel asked twice | `CdcViewModel.Ask` clears Busy only for its own asking |
| `ProcessSampler.Dispose` | leaves `_stop` undisposed when the thread has not ended in 2 s |
| A setup window that cannot be opened | `SetupCoordinator.RequestSetup` ends the session for a caller that joined meanwhile, as `BrowserClosed` |

Tests run in Release after each batch, the last time over every change: the whole suite without the Slow tests, 9,538
passed, none failed, 1 skipped (PointingModel 143, Core 1,218, Drivers 1,044, Infrastructure 2,655, LocalServer
4,478). The Slow tests were not run.

Not fixed, for want of time or because the choice is the owner's: everything else above. M3 wants a figure for the
longest wait; M11 turns on whether a page's Disconnect may close a mount held for the watchdog.

## What was read

Read in full: Core Pointing, Domain, Astronomy and Pec (`PointingLayer.cs` whole, in the threads pass);
both drivers; Infrastructure PointingModel, Pointing, Support, Settings, Import, State, Sites, Link, Transports,
Logging, Alerts, Phd, Pulse, Updates, Tls, Timing, Health, Diagnostics, Gps, Cdc; the PointingModel project;
LocalServer Sessions, Web, Hosting, Com, Phone, Voice, Gamepad; most of Desktop; the WebUI view models, page code and
hand-written scripts; the installer, the workflow, `Tools/verify.ps1` and the test scripts; the tests changed since
December 28 (about half by reading, the rest by search).

Not read: the Help pages and the language files; CSS and page markup; most of `model3d.js`; the Abstractions
interfaces under Drivers, Link and Ui; small record types in Core; Desktop's title bar and system menu; tests older
than December 28.
