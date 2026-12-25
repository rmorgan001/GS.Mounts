# Reviews of the review fixes, December 25

The fixes to the findings of `2026-12-24-fix-reviews.md` (#95 high, #96 medium, #97 low; `git diff 75f64d5 a094a57`)
had not themselves been reviewed, nor had the three fixes that followed the sweep of the tests (#103, #104). Eight
reviewers each took one area, on the code at `53af734`, which is release 0.1.9 with its documents brought up to date.
Each worked on a copy of its own. Seven took the review fixes by area; the eighth, on the three later fixes, looked at
how their threads can run into each other.

They read the code and ran probe tests on the simulator, fakes and stand-ins; no mount, serial port, browser, phone,
PHD2 or outside service was used, and the probes were thrown away. "Run" means a probe showed it; "read" means from
the code. The high finding and the first two medium were also read against the code by the lead reviewer. All but
two low findings were fixed the same day: see "What was done" at the end.

In all: 1 high, 3 medium and 40 low. Of the low, 14 are tests that do not test what they name or that trust the clock.
The high finding needs an import across the equator onto a connected mount, which is rare. Every fix was judged to do
what its record says except where a finding below says otherwise.

## High

| # | Area | Finding | How |
|---|---|---|---|
| 1 | Park positions | **An import across the equator onto a connected mount makes it park at the mirror image of its park position.** A German mount is connected at 48° N with its own park position at (20, 35). Site and Park are imported from a mount at 33° S. The import turns the mount's own position to (160, 35) and saves it as made for the south. The connected mount keeps the northern geometry, as it should until it next connects, but takes the saved position: Park drives it to (160, 35). Unpark then turns everything back and says the site is now north of the equator while the saved site is south. A custom home is turned the same way, by reading, so Find home and ReSync to home would use the mirror home. Importing Park alone after a site was saved across the equator while connected reaches the same code. Brought in by #96, which made imports turn the mount's own positions; imported positions already had the weakness. The trigger is rare. `GsServerImport.cs:120-121`, `MountSettingsMap.cs:87`, `GsServerSettingsMap.cs:259`, `MountConnection.cs:595-612`. | Run |

## Medium

| # | Area | Finding | How |
|---|---|---|---|
| 1 | Park positions | **Importing park positions onto a parked fork loses the latitude it was parked at.** A fork is parked with no park position chosen, at 10° N, and its site has since moved to 60° N. Park is imported from a mount with no chosen position. The import notes the positions as made for 60° while the mount stays parked, and nothing is refused, as no chosen position changed. At the next connection the counters are written with the usual park position of 60° N though the mount stands at that of 10° N. Not reached when the source has a chosen position: the import is then refused until the mount is unparked. Rare. `MountSettingsMap.cs:87`, `GsServerSettingsMap.cs:259`, `MountConnection.cs:170`. | Run |
| 2 | PEC | **Renaming a curve so that only the case of its name changes deletes its file.** "kept" renamed "Kept": the new file is written over the old, as Windows file names ignore case, and the old name is then erased, which is the same file. The curve stays in memory, plays and exports, and is gone at the next start of the server with nothing said. Older than the fixes. `PecEngine.cs:355-356`. | Run |
| 3 | PEC | **A step count that changes with no counter write through the server renews nothing.** The controller's counter starts again under a connection that lives on, as after a loss of power while the link recovers by itself. The jump is confirmed and the new count taken, but the lineage and step offset stay, a playing curve is not stopped, and at later parked connections every curve still counts as in step. A gap of the same kind as the PEC high finding of 2026-12-24, not brought in by its fix. Whether a real Sky-Watcher tracks at all after such a power cycle is not known; if not, the harm is only at later parked connections. `MountSession.cs:364-390`, `MountConnection.cs:406`. | Run, on the fake mount |

## Low

**Shutdown fixes** (#103, #104)

- **Closing the pointing model can throw.** The worker can dispose the queue while `Dispose` is still inside
  `CompleteAdding`, which then throws `ObjectDisposedException`. Nothing is lost: the worker had finished and saved.
  At a disconnect it is logged as "Error disconnecting", which becomes a red notice; with the pointing model switched
  off in mid-session the rest of that settings change (poll intervals, site, limits) is skipped. It needs a call
  inside `Add` at that instant. Brought in by #103. `PointingModelService.cs:1809`. Run: 2 of 3000 closes with one
  thread calling `Observe`, 300 of 300 with sixteen.
- **A change of model and the pointing model being switched off can hold each other for 10 seconds.** The worker
  raises `ModelChanged`, whose handler saves the settings and so reaches `MountConnection.Apply` and its lock; the
  thread switching the model off holds that lock and waits for the worker. Both go on when the wait runs out. Before
  #103 this ended the server. `PointingModelService.cs:1810`, `MountConnection.cs:473`. Read.
- **Weak test.** `A_failed_write_is_not_tried_again_after_closing` cannot see the `!_disposed` guard that #104 added:
  it fails only if closing stops disposing the timer. The guard matters when the save that fails is the one made at
  closing and no timer was ever made. A test that does fail without the guard was written by the reviewer.
  `NoticeFileTests.cs:208`. Run.
- Seen on the way, not from these commits: a settings change already running when a connection is being closed takes
  the "switched off" branch and marks the pointing frame Invalid, where an orderly disconnect was meant. The next
  connection starts a new frame. Read.

**Client watchdog**

- **"Exited and still tracking" is not told for a program with two connections to the mount.** With the gone time off,
  or already acted on, a program holding two telescope objects exits. The first object released uses up the
  once-only flag and tells nothing, as it expects the mount to close; the mount stays open for the second object, and
  the check that follows tells nothing either. The mount tracks on with no warning until the second object is
  released. Brought in by #97. `ClientWatchdog.cs:597`, `:575`. Run.
- **After the watchdog's own park, with "Using the web pages counts" unticked, only the unpark starts the wait
  again.** Tracking turned on from the pages 26 minutes after the unpark, with a gone time of 30, brings the warning
  at once and a park 5 minutes later. After a stop of tracking the same command gets the whole 30 minutes. It follows
  the letter of the spec and errs on the safe side, but not the record of #95, which says each such command starts
  the whole wait. `ClientWatchdog.cs:293`. Run.
- **The stop's confirming read can still switch tracking off at a fast tracking rate.** It times its two reads with a
  stopwatch beside them, so a stall of about 120 ms at 0.17°/s (40 to 70 ms on an alt-az mount near the zenith) puts
  the expected travel out by more than the 0.02° allowed; the harder stop that follows turns tracking off. Its two
  tests can fail on a busy computer for the same reason. `WatchdogTarget.cs:107-119`. Read.
- **Weak tests.** The move to an angle begun just after the stop shows nothing if the test thread is late
  (`ClientWatchdogSessionTests.cs:744`); "told once" rests on 3 seconds of real time (`:148-159`); two page tests do
  not drive `HcMount`'s own `SetRate`, which is where the fault was (`WatchdogPageTests.cs:349`, `:399`); flip,
  unpark and Find home are not among the commands tested as arming it again (`:486`). Read.

**Park positions and the hemisphere** (settings, imports, wizard)

- **Weak test.** `A_parked_mount_that_owes_a_turn_is_unparked_before_park_positions_are_imported` passes with the
  turn taken out, because the older guard on the chosen position refuses the import anyway.
  `MountImportTests.cs:529`. Run.
- **The wizard's import of a site across the equator does not turn the positions of a mount kind left behind.**
  Change to AltAz, import a southern site, change back to German: the park position comes back unturned and marked
  as turned. Typing the same site in gives the turned position. `SetupWizardViewModel.cs:537`. Run.
- **A fork's "settings were reset" mark is lost at the first start on this build.** Noting the latitude at start
  counts as a save by someone, which clears the mark, so the health check never shows it and "no longer taken to be
  parked" is only in the log. `ServerData.cs:83-91`, `SettingsService.cs:245-252`. Run.
- **A parked position altered by loading, not removed, leaves the slot parked at other angles.** A hand-edited file
  with a bad number in the position the mount is parked at: only the number is dropped, the slot stays parked, and
  the next connection writes the altered angles into the mount. `SettingsReader.cs:118-131`. Run.
- Seen on the way, not from these fixes: for a fork within about 10° of the equator the usual park and home come out
  as the through-the-pole solution, with angles outside a fork's travel (`DefaultPositions.cs:44-51`, run); and a
  whole mount file imported with no `south` saves it as not known until the next start or connection
  (`SettingsFiles.cs:74`, read).

**Drift alignment**

- **A stage started while the last one is still putting PHD2 back is wiped by that stage's end.** Done and Failed are
  set before `Finish` has talked to PHD2, so Start is accepted then. The old stage's end sets the new one to Idle: the
  card's question vanishes and the run waits for ever, or, with Confirm each slew off, the mount slews for a stage the
  card shows as Idle and Stop is greyed. The window is milliseconds, or up to about 15 s when PHD2 is not answering.
  Older than the fixes. `DriftAlignService.cs:287`, `:942-957`. Run, with the timing forced.
- **A late reconnection turns Dec guiding off again after the stage has put it back.** `Recover` sets the Dec mode
  Off and starts guiding before it checks whether the stage still wants it. It needs the socket to drop in the
  instant before the stage ends by itself. PHD2 is left guiding with Dec off and the card shows nothing owed.
  `DriftAlignService.cs:1096-1114`. Run, with the order forced.
- **The site can still change under a running stage.** Only Setup's save is refused. A linked site edited on the
  Sites page, and an ASCOM program writing SiteLatitude or SiteLongitude, go through: the sidereal time jumps and the
  advice is of the wrong place. `SlotManager.cs:64` (run), `TelescopeComBase.cs:593` (read).
- **A star taken just over the 0.5 limit "shows too little" on every fresh star.** An east star's share of the error
  falls as it climbs, and each fresh star is placed at the same hour angle, so with the height in a band about half a
  degree wide every round ends with the note and no advice. `DriftAlignService.cs:460`, `:785`. Run.
- **The reconnection at the slew question skips the checks and the pixel scale.** PHD2 closed and started again
  while the question waits, with no camera connected or another profile: the mount is slewed all the same, and with
  another profile the drift is scaled by the old arcseconds per pixel. `DriftAlignService.cs:572`, `:588-595`. Run.
- **Weak tests.** The test of a failure as the last sample comes never reaches `Report` (`DriftAlignTests.cs:1645`,
  run); the fallback for a horizon that goes up and down has no test (`DriftAlignService.cs:499-503`, run); two tests
  older than the fixes still sleep 400 ms and then check (`DriftAlignTests.cs:816-828`, `:1170`, read).
- Not looked at: whether PHD2's raw Dec distance changes sign with the pier side.

**Phone alerts and mount health**

- **A "cleared" still goes before its alert, or for an alert never told, when it is joined to another alert of the
  same mount.** The join takes any untried message of the mount with no look at what it waits behind. After a 75
  minute outage in which alert 1 came and cleared and alert 2 followed, the phone gets "2 alerts: message 2 /
  cleared 1" and never alert 1. `PhoneOutbox.cs:276-277`, `:450`. Run.
- **A "cleared" goes for an alert whose message was dropped when phone alerts, or the channel, were switched off and
  on again.** Dropping the queue does not note its alerts as untold. `PhoneOutbox.cs:156-159`. Run.
- **"More than three go as one" does not cover messages never tried.** Eight alerts that came and went in a half-hour
  outage arrive on a webhook as ten messages at once; nine alerts held by a rate limit of five minutes go as ten
  separate messages when it ends. `PhoneOutbox.cs:333`, `:270`. Run.
- **Worse news of an alert now waits for the old message's next try**, up to ten minutes, though a Critical is not
  meant to wait. Brought in by #96. Of the alerts sent today only the emergency stop can rise in severity, and it
  goes another way, so nobody would meet this now. `PhoneOutbox.cs:118-125`. Run.
- **A serial fault on a mount that was not tracking leaves health amber until tracking is turned on or the mount is
  parked.** #97 made the link fault end as the other faults do, which is right for a mount the fault stopped. A
  mount left deliberately not tracking has no way to end it. Before, it cleared when the link answered.
  `AlertWatcher.cs:119`, `MountConnection.cs:354`. Run. The owner may judge this as intended.
- Found sound: the update check, the handling of secrets, the notices list, the supply voltage fix. Not looked at:
  whether `MountLink`'s count of late replies can miscount, and whether Pushover answers 429 for anything but a spent
  month.

**Phone hand control and network access**

- **A Stop touched just after a confirmed Park, Unpark or Tracking can be overtaken by that command.** #96 moved
  these commands onto a pool thread; before, a Stop always came after the command it answered. With the thread slow
  to reach the mount, Stop completes and then the mount starts to park. The direction pad is guarded against this;
  these commands are not. A second Stop does stop it. The window is normally far under a person's reaction time.
  `HcMount.razor:480-495`; the Actions page's `Yes()` has had the same shape since before the fixes
  (`HcActions.razor:319-325`). Run, with the park held by the test.
- **The quiet moment after the tracking offer goes by itself covers the pad only.** The Reverse N/S and E/W buttons
  sit about where "Keep tracking" is drawn and act on a tap with no question: a finger coming down as the offer
  times out flips the direction, and the next N press moves the mount south. `HcMount.razor:35`, `:174-175`. Run.
- **The origin check on the PIN post is passed by a page that has given its own name the server's address.** From
  the network any Host is accepted, and the check compares Origin with Host. Such a page open on a device on the
  network can have its guesses taken and counted against that device: 20 shut the device out for a day. Guessing
  stays held to the limits the owner accepted. `LanGuard.cs:125`, `OriginGuard.cs:43-46`. Run.
- **Weak tests.** Three page tests show that a command is not given by sleeping 200 or 300 ms and then looking
  (`HandControlPageTests.cs:380`, `:531`, `:701`). Read.
- Seen on the way, outside the fixes (read): a missing signing key fails open, as `AccessPin.Sign` signs with an
  empty key if the key is absent while a PIN is set, which needs the first-ever setting of a PIN to fail half way
  (`AccessPin.cs:214-218`); and a phone's page can make the server computer speak any text, as the hidden tour
  button's `Say` does not check that the page is allowed (`TourButton.razor:125-126`).

**Rate fault test script**

- **Weak tests.** No test fails when the lost trace is not let go of: the stop is then sent but never seen, and the
  run ends warning that an axis may still be moving when it stopped at once (`Test-RateFault.ps1:702`,
  `Test-Script.ps1:318-328`). No test fails when the script's own `$WarningPreference = 'Continue'` is removed, and
  that line is what keeps the stop on one path: with warnings made into errors and the trace lost, no stop is sent
  (`:627`, test at `:619-631`). Three new tests put an upper limit of 1 or 3 seconds of real time on a stop that
  should be seen (`Test-Script.ps1:595`, `:616`, `:624`). All run.
- Found sound: a stopped pipeline, which is what Ctrl+C does, sends the stop, reads each axis stopped twice and
  writes the summary; a lost trace; the two agreeing reads.

**Easter eggs**

- **Cloud Busters still takes Space and Enter from controls that are not in its list of tags**: the language menu, a
  help "?" and an unread alert row. It takes letters and arrows from a tabbed-to input. No mount control is
  affected: STOP ALL and every button, link and input get Space and Enter, and the game closes. `busters.js:333-336`,
  `:372`. Run in Node.
- **After Unmute the story's music is silent for up to 1.5 seconds.** `eggsound.js:379-384`. Run in Node.

**Text strings**, checked as a machine would: nothing found. The 13 keys the three pull requests added or changed are
in all five files with the same placeholders, and every key the code asks for exists.

**PEC and the Sky-Watcher driver**

- **At a connection the engine judges "out of step" before the curves are loaded.** At the first parked connection
  after the server starts, with play on connect and no page open, every curve reads as in step. Playback is still
  refused by `SetPlayback`'s own check, so one line protects it, and the log gives the wrong reason. The test of it
  passes only because it reads the engine within half a second. `PecEngine.cs:641`, `:650`,
  `PecLineageTests.cs:128-138`. Run.
- **"A curve from a file is not poor" is not what the code does.** An imported curve keeps the residual of its fit, so
  a noisy one, once resynced, is held back by play on connect. The spec says a file's curve is not held back.
  `PecEngine.cs:932-935`, `EqmodPecFile.cs:115-117`. Read.
- **The engine subscribes to the layer's counter-write event from its timer thread, and the event is not safe for
  that.** If the engine and the session add their handlers at the same instant one is lost; if the session's, no sync
  of that connection reaches the step offset. A window of nanoseconds, once a connection.
  `PointingLayer.cs:244-257`, `PecEngine.cs:938-943`. Read.
- **Weak tests.** One fails when the engine's look is late, with the behaviour right: it holds a save for 3 seconds
  at most (`PecLowFindingsTests.cs:265-268`, run). Five sleep and then check that nothing happened
  (`PecLowFindingsTests.cs:192-197`, `PecLineageTests.cs:181`, `:196`, `:204`, `PecResyncEngineTests.cs:344`, read).
  One races a pulse with a 2 second sleep (`PecResyncEngineTests.cs:463-473`, read). The disconnect test can pass
  without PEC ever asking the mount, as the supply voltage timer sends the command it waits for
  (`PecDisconnectTests.cs:58-65`, read).
- Found sound: the lineage renewed by the session on every path, the step offset, PPEC against PEC, the rename fix,
  the capture ending on the write, every stop of playback, and the driver's changes.
- Noticed and not probed, all older than the fixes: an auto home on a fork, or by a route that passes no sensor,
  sets the count to the home position while the lineage says a sensor; a curve with no lineage still goes by "parked
  at connect"; a failed save of a new lineage leaves the old one standing with only a log line.

## What was done, 2026-12-25

The high, the three medium and all 40 low findings were dealt with, by eight fixers each on a copy of its own, with
what the reviewers had seen on the way where a test could show it. Each fix has a test that was seen to fail before
it, but where this says otherwise. Simulator, fakes and stand-ins only; nothing was tried on a mount, a phone, a
browser or with PHD2.

**Decided by the owner, 2026-12-25:**

- **Client watchdog:** after the watchdog has acted, an unpark no longer ends the say of the pages. With "Using the
  web pages counts" unticked, each command from the pages that sets the mount going starts the whole wait again, after
  the watchdog's own park as after its stop of tracking, until a client calls, Keep going is pressed or the computer
  wakes. An unpark by a program is a call of that program and ends it as that. A test failed before the change.
- **PEC:** a curve read from a file can be judged poor and held back by play on connect, as the code does: the spec is
  corrected, not the code. An EQMOD or PEMPro file always says its worm's steps, so the comment in the engine, and the
  change log of 0.1.8, were wrong to name such files as the curves a rename put on a clock: those are curves with no
  worm steps of their own.

**High 1 and medium 1, imports.** An import onto a saved mount no longer makes a turn the mount owes. The mount's own
park and home positions and what is noted of them are left, and the imported positions are saved turned back to what
is noted, so that the turn at the next connection, or at the unpark, takes them all together
(`HemisphereTurn.Taking`). With nothing owed an import is as it was. The setup wizard's draft still turns at once, as
the wizard relies on it. A site and park positions imported together across the equator onto a mount not connected are
now turned at the next connection, not at the import. The weak test at `MountImportTests.cs:529` is replaced: a parked
mount that owes a turn can now take an import that leaves its chosen position alone.

- Not sure of: an imported German position beyond ±180° on axis 1 can come back a whole turn away, the same pointing.
  A fork's imported position that sits exactly at the usual home of the noted latitude goes to the new home with the
  owed move. The GS Server path was tested connected only at the level of the map.

**Medium 2 and 3, PEC.** A rename that changes only the case of the name no longer erases the file; the file takes the
new case. A confirmed jump of the position on either axis, with no write by the server, is now the fourth thing that
renews the lineage: the session notes a new lineage and step offset 0 whether the PEC tab is on or off, and the engine
stops playback, ends a capture and forgets which curves were made this connection. Either axis, not the worm's alone:
a controller that starts again restarts both counters, and the worm's may land within the half degree allowed. The
server's own writes are not jumps.

- To know: a fast slew made from the mount's own hand control, behind the server, is such a jump and marks the curves
  out of step though the count ran on. The on-screen "out of step" words still give "not parked when it connected" as
  the reason; the session log gives the real one.
- Not known: whether a real Sky-Watcher's link recovers and reads a restarted count at all after a loss of power.

**Low, by area:**

- **Shutdown.** The pointing model's queue is closed and never disposed, so closing cannot throw. The chosen model is
  saved off the worker, and by the closing thread before a close returns, so a change of model and the switch going
  off no longer wait for each other; a dispose made from one of the service's own events does not wait for the worker.
  A settings change still running as the mount disconnects no longer retires the frame. The notices test that could
  not see its guard has a neighbour that can.
- **Client watchdog.** A warning not given at the first release of a program with several connections is left owed,
  and told by the next check or release if the mount is still open and going. The stop's confirming read times the
  axis by the positions' own sample times. The weak tests are made real; the phone page tests now run the pages with
  their own timers.
  - Left: `A_park_begun_just_after_the_stop_is_not_halted` and `A_move_begun_just_after_the_stop_is_not_halted` have
    the lateness weakness the move-to-an-angle test had.
- **Park positions and settings.** The wizard's import across the equator turns the kinds of mount left behind. Noting
  the latitude at start no longer clears a slot's "changed by loading" mark. A parked position altered by loading un-
  parks the slot as a removed one does. A whole mount file with no `south` has it noted at the import. A fork's usual
  park and home between the equator and about 10° north no longer come out through the pole.
  - Left: a fork already saved in that band with the old through-the-pole position is not converted, and whether a
    later change of latitude still knows it as "the usual one" was not checked.
- **Drift alignment.** No stage starts while the last is still putting PHD2 back, and the Start buttons are greyed
  then. A stage's end cancels and waits for a reconnection under way before it puts PHD2 back. An ASCOM write of
  another site is refused while a stage runs; a linked site edited on the Sites page is kept from that mount until the
  stage ends. An east altitude star must still show half the error after the longest wait before the middle of its
  measurement, 10.5 minutes with the usual settings, which refuses about 1° more of target height near the limit. A
  new connection at the slew question, or during a measurement, is checked and its pixel scale read. The weak tests
  are made real.
  - Left: the horizon is read from the saved site live, so during a stage it can be the edited site's. The guide mode
    to put back is still the one read from the first connection. Whether PHD2's raw Dec distance changes sign with the
    pier side was not looked up; by reading, the side does not change between compared measurements with usual
    settings.
- **Phone alerts and health.** A "cleared" waiting behind its own alert is not joined to another. Dropping the queue,
  and a full queue pushing a message out, note the alerts as never told. When an outage or a hold ends, everything
  waiting is counted for "more than three go as one", each "cleared" comes after its alert, and each alert of a joined
  message has its own time. Worse news of a waiting alert is due at once. The layer remembers whether a fault stopped
  a tracking mount, and the link's notice ends without tracking or park where it did not.
  - To know: after a single failed try, four or more waiting messages now go as one summary once another message gets
    through. Not fixed: `MountLink` can count one late reply twice when a request fails on two attempts, which reads
    as 2 link errors for 1; it needs the link to know whose reply it is.
- **Phone hand control.** A command confirmed on the phone is dropped if a stop came before it ran, and stopped again
  if a stop overtook it on the way; this covers everything given through the same path, Disconnect and Tracking off
  included. The Reverse buttons and the rate list are dead in the quiet moment. A PIN post is taken only under the
  computer's address or one of its own names, and one refused is counted against nobody. A PIN found with no signing
  key lets no cookie in, and the key is saved before the PIN. Only a page on the server computer can make it speak or
  stop speaking. The three sleeping tests are made real.
  - To know: a phone that reaches the server by a name the router gives it, such as `pc.lan`, is now told to use the
    server's address.
- **Rate fault test script.** Tests only: one fails when the lost trace is kept, one when the script's own warning
  setting is removed, and four limits on real time are now 30 seconds. The stand-in suite gives 65 passed.
- **Easter eggs.** Cloud Busters gives every game key to whatever the keyboard was moved to outside the game, and
  closes. Unmute is heard at once. Checked in Node with stand-ins only.
- **PEC.** The curves are read in before the chosen one is judged at a connection. The layer's counter-write event can
  be subscribed to from several threads. The weak tests are made real, with a count of the engine's looks and a log
  line for play on connect passed over with the tab off to wait on.

**Seen by the fixers and left:** `PhoneAlertsTests.Nothing_is_sent_while_the_computer_sleeps` still sleeps 800 ms and
then checks. `PoleClockSiteTests.The_site_is_not_saved_while_a_drift_alignment_runs_whichever_page_asks` rests on the
real client's 10 second limit. Some fixed sleeps not named in the findings remain in the PEC tests. In drift
alignment, if the stage goes on to a re-slew during a reconnection, the old reconnection can still guide during the
slew.

**Afterwards, 2026-12-25 (#112):** the tests named in this record as left were made sound, with the rest of the fixed
sleeps in the tests: the two phone alert tests, the pole clock test, the two drift alignment tests, the park and the
move begun just after the watchdog's stop, and the PEC sleeps. `docs/OPEN-ITEMS.md` lists what still trusts the clock
("Tests and the clock", second pass). The drift alignment re-slew above is as it was.

**Afterwards, 2026-12-25 (#114):** the four faults this record names as left were fixed: the fork saved near the
equator with the old through-the-pole position, `MountLink` counting one late reply twice, the on-screen "out of step"
words for PEC, and the drift alignment reconnection that could guide during a re-slew. What each fix left, and one
decision for the owner about a fork parked at the old position, is in `docs/OPEN-ITEMS.md`.

**Afterwards, 2026-12-25 (#116, release 0.1.12):** what those four fixes left, the notes of the sweep (two pointing
model services on one mount's files, log lines and the notices file at shutdown, `ReplyReader`'s deadline) and the
tests named above as still trusting the clock were fixed, so that nothing fixable without a mount was open when the
owner's tests began. The changes to threading were read again by a reviewer before the merge, who found nothing that
would stop a release. The account is at the top of `docs/OPEN-ITEMS.md`.

## Not covered

No browser, phone, mount or PHD2. The sweep of the tests (#102) was not reviewed: it is test code that passes. Each
reviewer's own list of what it looked at and found sound, and of what it did not look at, is kept above only where it
bears on a finding. Not looked at by anyone: `SnapshotService` beyond the scrubbing of the support package, whether
`MountLink`'s count of late replies can miscount, and whether PHD2's raw Dec distance changes sign with the pier side.
