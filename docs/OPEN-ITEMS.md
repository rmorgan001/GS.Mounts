# Open items

What is known and not done, to look at later. Written 2026-11-30 at `967ea82`; the items named under "Changed on
2026-12-06" below were brought up to date at `346c3f3`, and those under "Desktop window and page changes (2026-12-09)" at `49dded7`. Detail is in `PROGRESS.md`.

**Checked** says an item was looked at again on 2026-11-30 and still holds. Items without it are carried over from
2026-11-28 and have not been looked at since. Items not named under 2026-12-06 have not been looked at since.

Brought up to date on 2026-12-24 at `75f64d5`, from the commit log, `reviews/spec-review-priority.md` and
`mount-tests-to-run.md`: see the next section. Entries further down that it changed say so with that date. The rest
were not looked at again, and nothing was run for this update.

Brought up to date again late on 2026-12-24 at `a094a57`, for the reviews of the fixes and what was done about them:
see "Fix reviews" below.

Brought up to date on 2026-12-25 at `c645781`, for the sweep of the tests, the three faults it found that were then
fixed, and release 0.1.9: see "Tests and the clock" below.

Brought up to date late on 2026-12-25, for the reviews of the review fixes and what was done about them: see
"Reviews of the review fixes" below.

Brought up to date at the end of 2026-12-25, for the owner's first test of 0.1.12 and what it found: see "The owner's
first test" below.

Brought up to date on 2026-12-29, for the owner's tests of the drift alignment against PHD2's simulator and what was
changed after them: see "Drift alignment after the hand tests of 2026-12-29" below.

Brought up to date on 2026-12-30, for release 0.1.16, which holds the GoTo side near the meridian, the drift
alignment fixes, Default as a park position, the Menu Items card, the limit notices, a site changed by a program and
the Developer card: see the sections dated 2026-12-30 below. None of its new hand tests has been run yet;
`mount-tests-to-run.md` lists them as "new in 0.1.16".

## Gym, stage 1, 2027-01-01

In `main` since #154, not released and not yet tried on a mount. The plan is `plans/2027-01-01-gym-tab.md`; the trial is in
`mount-tests-to-run.md`, sections 1 and 5.

- A cable check of a wide range is quick and coarse, as it has to fit in 5 minutes: it counts the whole range as clear
  though it went only round its corners. A cable that catches in between is found only by watching the sweeps.
- How long a run takes is planned from the speeds of an NEQ6 Pro. A slower mount takes longer than the 5 and 10 minutes.
- The server still has what the gear rings needed (`ReadGymMap`, `StartNewGymMap`, `GymClutchReleased`), which no page
  uses now. To be taken out, or used again in a later stage.
- Both axes sweeping at full speed: one that is done first but ends more than 0.05° short would be taken as not moving
  after 3 seconds. To be seen on a real mount.
- The count of a Sky-Watcher's encoders is taken to be in motor steps. No mount with encoders has been tried.
- The German, French, Italian and Chinese texts of the tab have not been read by a native speaker.
- "A setting that matters to safety was changed" names the setting as the code does, not as Setup does.
- A PEC playback counts the standstill during a sync as movement of the worm. It is small, and was so before Gym.
- On a fork with a horizon limit, the sweep of the RA axis covers little of the gear: the limit holds for the whole
  sweep.
- The progress bars of other pages (auto home, snap port, PEC, the setup wizard) are coloured by the browser, and are
  likely to have the bright white track in the Night theme that Gym's had.
- Not Gym's, but seen while testing it: ConformU 4.6.0 gives a simulated alt-az mount 11 to 14 issues, with Gym and
  without it. They are the smallest offset rates, and up to 0.09 seconds of right ascension during a pulse north.

## The help on the GoTo side, 2026-12-30

- The note "What changed" at the head of the help's section "GoTo side near the meridian" comes out two releases
  after the one that brings the setting, in all five languages.
- How SGP and APT flip is still to be found, and that NINA flips by telling the mount to change side has not been
  checked. The help names only NINA; the others join the list when it is known.

## Left by the final review of Default park, 2026-12-30

- "Set park here" on a mount's Setup page is greyed while the page has another mount type or driver than the saved
  one. Nothing on the page or in the help says why; a sentence would be new words in five languages.
- The phone's hand control writes the chosen park position's name under Unpark even when the mount parked where
  no saved position stands. To show the place it stands at: keep `ParkedAt` at connection when the settings say
  parked, carry it in `MountPanelState`, and use it in `HcMount.razor:184` (four files, one test).
- The help's GPS entry says a reading goes into the mount's own site. GPS is on the Sites page, in a site's form,
  and in the setup wizard; the mount's Setup page has Cartes du Ciel.

## Drift alignment after the hand tests of 2026-12-29

The owner ran the drift alignment against a real PHD2 and its simulator, and sent a list of what to put right. The
fixes were released in 0.1.16 on 2026-12-30. The two tests run passed on 2026-12-29; they were taken out of
`mount-tests-to-run.md` with the other passed tests on 2026-12-30, and what the fixes changed for a user is there as
new tests.

**Not done, or done otherwise than asked.** Nothing the owner still wants is left unbuilt. What differs:

- Session log: PHD2's Minimum star HFD is not in it, as PHD2's server does not give it. Whether the slew is reported
  finished before the mount is still was answered by reading the code only: a client can read "slewing" for one poll
  more, by default 50 ms while slewing and 250 ms when idle.
- PHD2 back without a calibration: built, and shown with a stand-in only. PHD2 loaded its calibration again after each
  of the owner's restarts.
- A star that will not settle: there is no further try when guiding was stopped in PHD2, when no star at all is found
  on the first try, when PHD2 refuses a request, when the connection is lost, or when PHD2 never says that settling is
  over. The time of the extra tries is not allowed for when the altitude star is chosen, so a star in the east may,
  rarely, show a little under half of the error; the card then says so.
- The message bar: a stage done on a star that showed too little is yellow, "done, but check it", not green. No button
  is marked when **Stop** and **Measure again** are both right. PHD2's own alerts stay on a line outside the bar. Stop
  clicked in PHD2 while a star is still looked for gives the message that PHD2 took no new picture.
- The knob's name: the bar does not say to turn a knob when the figure is as near as can be measured, too noisy, or
  from a star that showed too little.
- Closing the server while the connection to PHD2 is gone and PHD2 does not answer may end the program before PHD2 is
  told to stop.
- A stage that was as near as can be measured and is ended by a slew counts as finished, and the card does not say
  that the mount moved; the log does.

**Not checked against a real PHD2.** The owner's runs of 2026-12-29 were with a real PHD2 and its simulator, but
before these fixes. The fixes were tested against a stand-in written for the tests, and rest on the following. After
each is what would be seen if it is wrong.

- Guiding and settling:
  - PHD2 says that guiding or settling has begun before it says that guiding was stopped. If not: after Stop in PHD2
    the card tries another star instead of ending.
  - PHD2 gives "Guiding stopped" as its reason only when Stop or Loop was clicked there, goes on guiding after a
    settle that ran out of time, and is then found stopped or looping only if somebody ended the guiding. If not: the
    card says that guiding was stopped in PHD2 when nobody did, with no further try.
  - A star found again may be a better one. If PHD2 picks the same faint star on each of the three tries, all three
    fail. The card cannot say that Minimum star HFD is the cause; it shows PHD2's own reason.
  - Three tries take about 2 minutes more by default; this has not been timed at a mount. If longer: the note that the
    star shows less than half of the error comes more often in the east.
- Pictures and stars:
  - PHD2 reports each picture once while it loops. If it reports none: every stage ends with "PHD2 took no new
    picture". If more than once: the star may be from before the slew.
  - PHD2 looks for a star in the picture it last reported. If not: it picks a star that is not there, and settling
    fails.
  - The exposure PHD2 gives stays about right while a picture is waited for. If not, as with automatic exposure or a
    long delay between pictures: "PHD2 took no new picture" though its camera works.
  - PHD2 answers with an error code above 0 when it finds no star, and gives its reason for losing one as text. If
    not: a general message in place of "PHD2 found no star", or no second reason in the small print. PHD2's text is in
    the language PHD2 is used in.
  - Nobody has seen whether PHD2 refuses `loop` while it is only looping. The stage copes with both: a refusal by a
    PHD2 whose state was Looping or Selected is taken to mean that it loops already, and it is asked once more if no
    picture comes. If it refuses in some other state: "PHD2 could not do what it was asked". After the hand test
    "PHD2 already looping at Measure again" the session log shows which: it has "PHD2 refused to loop", or not.
  - After Stop is pressed in PHD2 while a stage waits for a picture, the stage may go on, and guide, where "PHD2 took no
    new picture" was expected. That is only if PHD2 had refused the stage's `loop`: the session log then has "PHD2
    refused to loop". It is by design, since that stop cannot be told from one that was ending. **Stop** on the card
    ends the stage.
- Calibration, and equipment not connected:
  - PHD2 says that it is calibrating while it calibrates, and is not disturbed by being asked every 2 seconds. If not:
    a stage could break a calibration off, or a calibration made while the card waits is poor.
  - PHD2 cannot be calibrating while its camera or mount is disconnected. If it can: the end of a stage breaks that
    calibration off.
  - A PHD2 whose camera or mount is disconnected cannot move the mount, so a stage that finds it so, at the slew
    question or at **Measure again**, ends without stopping it. Which devices PHD2's "connected" answer counts was not
    checked either. If wrong: PHD2 still guides after the card has said it is not connected; stop it in PHD2.
  - PHD2 does not guide without a calibration. If it does: a stage that ends leaves it guiding.
  - PHD2 can come back from a restart with no calibration. If it never does: the message for that is never seen. One
    whose equipment is not connected may say that it has none; the card then says that the connection was lost.
  - A calibration made with Dec guiding off may leave declination out. Dec guiding is put back while the card waits
    after a lost connection, but is off while it waits for the knob: the help says to press **Stop** first.
  - Whether PHD2 marks its mount as disconnected when the GS.Mounts mount is disconnected is not known. If it does, a
    stage ended by the loss of the mount relies on the rule that such a PHD2 is stopped. If that fails: PHD2 goes on
    looping or guiding after the stage has ended.
- Session log:
  - PHD2's own texts, its alerts and its answers to commands, go into the session log as PHD2 gives them, and are
    taken to name nothing private. If wrong: a log sent to others holds a path of the computer PHD2 runs on.

## The owner's first test: ConformU on a laptop, 2026-12-25

The owner ran ConformU 4.1 against mount 1 of release 0.1.12 on a laptop (Ryzen 5 2500U, 8 GB, Windows 11 Home), with
the mount set to the Simulator, and sent the logs, the settings copies and a support package
(the folder of logs from that test). All of it was read. ConformU: no errors and no issues in 32 minutes.
The server used about 1% of the processor and 200 MB throughout, and no command to the simulator took over 6 ms.

**Fixed, on the branch `laptop-test-fixes`, which is not pushed:** the owner has said that no CI run is to start
until the testing by hand is done. Each was shown by a test that failed first.

- **A false alert.** At 18:09:57 the notices showed the error "the right ascension axis is not turning at the tracking
  speed", gone a second later. ConformU had taken a rate offset off, switched tracking off 0.46 s after, and switched
  it on 1.07 s after that. `AxisSpeedMeter` measures over a window of a second, so the speed read wrong for a moment
  after each change, and the three ran into one wrong speed of over two seconds. A wrong speed that has not yet
  lasted is now counted from the last change of what is asked; one that has lasted stays a fault.
- **Names in the support package.** The server's log began with the Windows account in full and gave the user's
  folder in the path of every settings copy, though `GSSEnvironment...log` beside it has those names masked. They are
  now masked as a log begins and in every log line a package holds (`NameMask`).
- **Two wrong log lines.** Every save of the Settings page was logged as `SavePhoneAlerts|Webhook`, with nothing
  altered: `UiLog.Changed` took an array and a list holding the same as different. Leaving the gamepad panel was
  logged as `GamepadLearnCancelled` with no button being learned.

**The second run, 18:41 to 19:13 (`...\12-25-26-1`):** the server restarted, so listening on the network, and
ConformU again with no errors and no issues, FindHome among its tests this time. The false alert did not show: it
depends on where the polls fall.

- **Fixed on the same branch: a second of poll rate warning** at 19:00:33, as one slew ended and the next began.
  `MountStateService` noted the interval each poll's gap is held against before the pointing layer had acted on the
  poll, so the poll that found a slew over was held against the moving interval and then followed by the idle one:
  200 ms late on paper at the end of every slew. The interval is now read once, after the layer has acted, and is
  both what the poll thread waits and what the gap is held against.
- **DeviceState was over ConformU's 0.1 s again**, 0.152 s, again on the first call after connecting. The server's
  own part of a first call, measured in a fresh test process on the development computer, is 2 ms. The rest is
  between the two programs or in ConformU, and these logs cannot say which: the telescope driver's `LogFinished`
  does not write the line with each call's duration that `ComObjectBase` writes for the other objects. Left.

**Found by the owner on a phone the same evening, and fixed on the same branch:** from the phone's Actions page,
Gauges and Settings in the View menu went to the hand control. `HcActions` sent every choice to `hc/{slot}?view=...`,
which the hand control knows only for its own 3D model and pole-star clock; the Gauges and Settings pages each had
the right rule in a copy of their own. There is now one rule, `PhonePages.Address`, used by all four pages.

**Reported by the owner and not found:** "phone access didn't stay checked after a save". In both sets of files
mount 1's Phone access was saved as on at 18:00:19 and is on in every settings copy to 19:18, and nothing was found
in how the Setup page loads or saves it. Asked which box, when it cleared, and for the files from that time.

**Asked for by the owner the same evening, and done on the same branch:** a message at the foot of the page, closed
with its X, was back each time he came back to the page: the one saying ConformU had changed the mount's site, which
stays true until the site is linked again. Only the page that drew a message knew it was closed. Every message that
only closes itself now has a name (`Of`), and the window remembers those closed (`ClosedNotices`, one for each
browser tab). One shows again with something new to say, when taken off a page that stays and put back, and in a
window opened afresh. **Left:** a message closed, whose reason goes and comes back the same while another page is in
view, stays closed on coming back; the alert in the corner and on the Notices page is raised all the same.

**The owner's EQ6 on the laptop, 19:32 to 20:14** (release 0.1.12, files in `12-25-26-2`). ConformU 4.1.0 on mount 6,
a Sky-Watcher EQ6 over USB: **0 errors, 6 issues, 0 configuration alerts, 0 timing issues** (119 members timed;
DeviceState 0.081 s). The 6 issues are the right ascension offset rate of 0.05 arc seconds a second, as in the three
runs recorded in `POSITION-READS-VERIFICATION.md`; the 8 declination issues of those runs did not come, this ConformU
measuring for 15 seconds where 4.6.0 measured for 10. The link was sound: status reads within 2.4 ms 99 times in 100,
the poll rate 99.7% and over, nothing timed out, rejected or lost. Phone access for mount 6 was saved at 19:41:00, a
phone's PIN was accepted 42 seconds later, and it is on in every settings copy after.

- The false alert "the right ascension axis is not turning at the tracking speed" came on the real mount at
  19:44:14, a second after ConformU had written six right ascension rates a second apart. The fix made after the first
  run covers it: the sequence is a test (`Rates_written_a_second_apart_are_not_a_wrong_speed`) that fails as 0.1.12
  has it.
- Pulse accuracy was amber for three minutes of ConformU's pulse tests, at 2.15 ms against 2 ms. The limits stay, by
  the owner's decision.
- Connect was pressed twice before the mount had a site, and refused with "choose a site in Setup": as built.

**Seen and left, each as built:**

- **No codes for the phone.** Network access and the PIN were saved at 17:59:57 and Phone access ticked at 18:00:24,
  with no restart between. The pop-up of #119 says so at that moment; 0.1.12 does not have it.
- **The site.** ConformU's test of writing the latitude and longitude made mount 1's site a copy of its own, no
  longer linked to the saved site, and raised the notice that says so. The values are as before. Choose the site
  again in the mount's Setup to link it. *Since 2026-12-30 (branch `pushed-site`) a push that ends at the saved site's
  own values links the mount to it again by itself, about five seconds after the last one.*
- **DeviceState took 0.119 s**, against ConformU's 0.1 s, once: the first call after connecting. See the second
  run, above.
- `DriverVersion` is "0.1": ASCOM asks for the major and minor numbers only.

**Decided by the owner the same evening, and done on the same branch:**

- **`DriverInfo` gives the release in full**, as "GreenSwamp Mounts 0.1.13, GPL v3". ASCOM calls it descriptive and
  version information, in free text. It said "0.1".
- **The settings copies were used up fast.** 16 of the 20 kept were written in 40 minutes: one for each connection
  (the PEC's count), each sync (the PEC's step offset), each park and unpark, and each save, four of them the same
  as the one before. A copy is now taken only after a save that alters a setting or a site. A save of the server's
  own bookkeeping (`park.atPark`, `pec.lineage`, `pec.stepOffset`, `pec.lineagesEnded`) brings `LatestSettings` up
  to date and takes no copy, and a save that altered nothing does nothing (`SnapshotService.NothingToGoBackFrom`).
  **Not changed:** a copy is still taken at every start and every clean exit, altered or not, so ten runs of the
  server with no change still use up the twenty.

## Everything fixable fixed before the owner's tests, 2026-12-25 (#116, release 0.1.12)

The owner asked for every known fault that can be fixed without a mount to be fixed, and in a published build, before
testing by hand begins. What the fixes of #114 left, the notes of the sweep and the tests still trusting the clock
were all gone through. Each fault was shown by a test that failed first, and each rewritten test was seen to fail with
its behaviour broken. Release 0.1.11 was published without these: 0.1.12 is the build to test.

**Fixed in the server:**

- **PEC: the reason a curve is out of step lasts.** It is saved with the slot's PEC settings (`LineagesEnded`, at most
  64, the schema still version 3), so a later connection says "during an earlier connection" or "when an earlier
  connection was made". A curve that went out of step before 0.1.12 still reads "has started afresh since the curve
  was made". The list belongs to the mount's step count: settings from a file, from another mount and from the
  defaults keep the slot's own.
- **PEC: the words that named only the unparked cause.** The note under each curve, the PEC tour and three places in
  the help now name every cause, in five languages.
- **Drift alignment: Measure again with the connection to PHD2 gone.** Pressed as the connection drops, or after a
  measurement that ended with it gone, it ended the stage with "PHD2 refused a request". The card now shows the
  connection as lost, waits for PHD2 and measures when it is back. Three ways into it were found, and a fourth fault
  beside them: `Acquire` took its connection before it looked at the mount.
- **Drift alignment: the star-lost timer across a reconnection.** A star lost before a reconnection was counted
  against a star lost just after it. The timer is now ended where a reconnection is taken up.
- **Pointing model: two services on one mount's files.** A worker still at a long fit when its connection closed went
  on saving, and a reconnection started a second service on the same folder: the old one saved its frame over the new,
  and a rename queued behind the fit renamed the files under it. One service at a time now holds a folder
  (`PointingModelFolderHold`). The new connection takes it once the write under way has ended, within 10 s; the old
  worker ends at the next thing it would read or write, and the log has a warning.
- **The last log lines at shutdown.** When the 30 s wait for the log writer runs out, the closing thread now writes
  what is queued itself, for at most 10 s more, and a last warning says how many entries were not written. The notice
  of a warning is now raised after the entry's lines are written, where it was raised between two of them.
- **The notices file at shutdown.** The save made at closing is tried five times, half a second apart, where it was
  tried once.
- **The link: a reply that is already waiting.** A link thread kept from running past its wait reported no reply
  though the reply had arrived. `ReplyReader` now takes what is waiting before it gives up, without waiting longer.

**Tests made sound.** Each of these was listed below as still trusting the clock.

- The three PEC checks that nothing was played unasked, and `Play_on_connect_starts_nothing_with_the_PEC_tab_off`:
  `PecEngine.LooksFinished` counts looks wholly finished, in order. A late start made on purpose passed all four
  before and fails all four now.
- `PecDisconnectTests`: the wait for the session to close is asserted.
- `SlotHealthTests.Evaluating_asks_the_mount_nothing`: requests are counted between two questions put through the link
  (`SessionHarness.AskThrough`).
- `MountLinkSafeStopTests`: `MountLinkOptions.LongestRecovery` (30 s as before) is set to an hour, so no limit on real
  time is needed.
- The Sky-Watcher goto-pulse tests and the 4.5 s wait that had to run out: the driver's three limits of its own are
  timed by the link's clock, which a test can move. On the server that clock is the counter the stopwatch read.
- `An_ASCOM_MoveAxis_then_silence_stops_the_axis`: the read of the rate is gone, and the alert names the axis.
- `HealthGuidingTests`: the sleep before the check is a question through the link. Its 97 ms pacing is real time by
  intent and stays. Left: with the fault it covers put in, it fails 2 runs of 3, as it did before.
- `MonitorTests`: the close waits two minutes for the writer, not the server's 30 s.
- `PointingModelSwitchTests.A_mount_connected_with_the_switch_on_gets_a_model_in_its_own_folder` failed the first
  release run of 0.1.11. It looked once for `frame.json` as the service saved it a second time, and a save puts the
  new file in the place of the old, leaving a moment with none of the name. It now waits for the file.
- No test opens a socket to a PHD2 on the computer, and the harness now gives every test a PHD2 that is not running
  unless it brings a stand-in. Left: a future test of the pulse chart's connection, or of a dither on a real session,
  could still be given the settings' own port; that wants a seam in `PhdFeed` and `MountConnection`.

**Looked at and left as it is:**

- `MountSession.ConnectTimeout` of 30 s. No fault was found in what happens when it runs out: the caller is told the
  mount did not connect in time, the queued open is not withdrawn, and the mount connects when the port opens. A
  client told so is therefore connected a little later. That agrees with ASCOM's `Connecting`, and withdrawing the
  connect would make a retry open the mount twice.

**Left by these fixes:**

- PEC: a mount never parked, or slewed often from its own hand control, fills the list to 64 entries. A version before
  0.1.12 run for a while on the same settings can leave a home-sensor count with an older reason.
- Drift alignment: a connection that drops during a slew, or while acquiring or settling, still ends the stage "PHD2
  refused a request". (Changed 2026-12-29: it still ends the stage, but the card now says "PHD2 could not do what it
  was asked", with the reason and what to do.) In the instants at the end of a measurement the card shows Adjusting
  with the PHD2 link off until Measure again is pressed. A reconnection is tried for as long as the stage runs; a
  limit on it would be the owner's to set.
- Pointing model: when a connection takes the folder from a worker still at work, what that worker had not saved is
  given up, and the frame comes back uncertain. If the old worker's write does not end in 10 s the mount is connected
  without the model. `LoadFrame` sets a frame aside as corrupt on any read error, so a good one held by another
  program is set aside and the copy beside it used.
- Shutdown: the worst close is now about 40 s. A write by the closing thread that never returns, as to a log folder on
  a share that has gone, would hold the server open: it needs a stuck listener as well. Entries the closing thread
  writes raise no notice.
- The link: a read given up for a waiting stop is still given up whatever is in the buffer. That a read with no wait
  returns at once on the serial and network transports is from reading their code; no port was opened.
- The translations written with these fixes have not been read by a native speaker.

**Read again by a reviewer of threading, before the merge:** nothing that would stop a release. Its small notes: the
unbounded write at closing and the frame set aside, both above; `PointingModelFolderHold.Enter` ends a worker for good
if it were ever called before the folder is taken, which nothing does today; a linked cancellation source is not
disposed for each PHD2 reconnection; and a look of the PEC engine that never returned would hold the count of finished
looks back. One note was acted on: the worker that gives up its work now logs a warning, not an ordinary line.

**Not part of this, and why:** the fork rule below was the owner's to decide, and was kept the same day. The pulse
timing test's limits and the GoTo on a starved processor are as the owner left them. Code cleanup is not a fix.
Nothing here was tried on a mount, a phone or with PHD2.

## Reviews of the review fixes, 2026-12-25

The fixes of #95 to #97, and of #103 and #104, were reviewed: 1 high, 3 medium and 40 low findings. All were dealt
with the same day (#108, #109). The record, with what each fix left, is `reviews/2026-12-25-fix-reviews.md`. All of it
is in release 0.1.10, with nothing else.

**Decided by the owner, 2026-12-25, and so not open:**

- **Client watchdog:** with "Using the web pages counts" unticked, after the watchdog's own park and an unpark from
  the pages, each later command from the pages that sets the mount going now starts the whole wait again. Before,
  only the unpark did, so tracking turned on later brought the warning at once and a park 5 minutes after.
- **PEC:** a curve read from a file keeps what its fit left over, so a noisy one is held back by play on connect as
  "poor". That stays; the spec, which said a file's curve is not held back, is corrected.

**Changed in ways an owner may meet:**

- A phone that reaches the server by a name the router gives it (such as `pc.lan`) is no longer let in by its PIN, and
  is told to use the server's address. The address, the computer's name and its `.local` name work as before.
- A fast slew from the mount's own hand control, behind the server, now stops PEC playback and marks the curves out of
  step, as it is not told apart from a controller that started again.
- A site and park positions imported together across the equator are turned at the next connection, not at the import.

**Left by the fixes, and fixed afterwards (#114, 2026-12-25, in release 0.1.11).** Four faults, each shown by a
test that failed first. The tests named in the record as still trusting the clock were made sound as well: see the
second pass under "Tests and the clock" below.

- **A fork saved near the equator with the old through-the-pole "Home".** Put right at the next connection, with one
  line in the session log. Known only by its angles: within 0.01° of what versions before 0.1.10 worked out for the
  latitude the positions were made for (home up to about 5.07° north, park up to about 10.11° north; never south). A
  position somebody chose, another kind of mount and a slot with a home of its own are left alone. It now follows a
  change of latitude, which it did not before.
  - **Decided by the owner, 2026-12-25, and so not open.** A fork *parked* at the old position is taken to stand at
    the angles it was parked at, with an alert at each connection, and the position is put right at the unpark. The
    other reading is that such a mount was only ever labelled through the pole and stands at the usual position,
    which would be put right while parked. The first is the rule the server already has for a parked mount, and its
    fault if wrong is seen and warned of, where the other's is a silent wrong position. The owner kept the first.
  - Left: a fork parked by a version before 0.1.10 with no park position chosen stood at the old usual park, and
    nothing saved says so; since 0.1.10 it is taken to stand at the new one. It cannot be told from one parked by
    0.1.10. The second reading above would have settled it, and was not taken.
  - Left: a mount whose own counters still read the old angles makes a move of half a turn on axis 1 and nearly a
    whole turn on axis 2 at its next park. The log line and the alert say to check where the mount stands; nothing
    stops the move.
  - Left: nothing is put right until the mount connects, so Setup and the park pages show the old angles until then.
- **The words for a PEC curve out of step.** The tab, the Actions card and the phone's Actions page give the reason
  that ended the curve's own step count: not parked at the connection, a jump, a ReSync, an Auto Home, or imported.
  - Fixed afterwards (0.1.12, above): the reason was kept for the present connection only, and `PecResyncNote` and
    the help pages named only the unparked cause.
  - The words in German, French, Italian and Chinese were written with the fix.
- **A drift alignment reconnection that could guide through a slew.** It needed the connection to PHD2 to drop in the
  instant Measure again was accepted, or as a measurement completed. A reconnection is now ended, and waited for,
  before anything moves.
  - Fixed afterwards (0.1.12, above): one of the three new tests did not catch its fault on every run (now 25 of
    25); Measure again on the same star with a reconnection under way ended "PHD2 refused a request"; a star-lost
    timer begun before a reconnection was not ended when it was taken up.
- **`MountLink` counting one late reply twice.** The link remembers the request that had no reply until each of its
  tries has had its late one. Left: two different requests that fail back to back can still be miscounted, as the
  protocol gives no way to tell their replies apart; a command refused twice with nothing owed now counts as two
  failures where it read one.

**Not tried outside the tests:** everything. On a mount, a phone and with PHD2 the fixes are covered by the checklist
only where it already had a test for the area.

- **Fixed 2026-12-29.** A fork or altazimuth mount that was already past one axis's limit by some angle was not stopped
  when the other axis was moved past its own limit until that axis was further past than the first (the two axes shared
  one figure for how far past the mount was: `LimitExcess.cs`). Each axis now has its own. Older than the limit
  notices; found by their final review on 2026-12-29.

## Tests and the clock, 2026-12-25

- **Releases.** 0.1.8 is published as a pre-release. 0.1.9 holds the three fixes marked below (#103, #104). The
  rest of it is test code: the serial fault test (#101) and the sweep (#102).
- **Not tried outside the tests.** The three fixes are for a busy computer or a file held at the wrong moment, and
  each was shown by a test that failed first. None was seen on a running server.
- **Decided by the owner, 2026-12-25, and so not open:** nothing is to be done about the GoTo on a starved processor,
  and the pulse timing test keeps its limits. Both are below. To be looked at again only if either is seen on a mount
  or in CI.

Two tests that trusted fixed times turned CI red five times on 2026-12-24 (#100, #101). The whole suite was then swept
for the same: tests in 84 files were changed so as not to depend on how fast the computer is, and `CLAUDE.md` at the
top of the repository now says how tests are to be written. Test code only. Each rewritten test was seen to fail with
the behaviour it covers broken, unless only a wait's limit was lengthened.

**Found in the server by the sweep, and not fixed unless it says so:**

- **Fixed (#103).** `PointingModelService.Dispose` waited 10 s for its worker and then disposed the queue under it. A
  worker still busy threw `ObjectDisposedException` on its own thread, which ended the process: at a disconnect, or
  the pointing model switched off, during a long fit. The worker now lets go of the queue itself when it has finished
  what was queued. A call that comes after the dispose is dropped, where it threw before; one that waits for an answer
  is told the service is gone. Fixed afterwards (0.1.12, above): a worker that outlasted the wait went on saving to
  the mount's folder, and a reconnect in that time started a second service on the same files.
- **Fixed (#104).** `MountMonitor.Dispose` waited 5 s for its below-normal-priority writer. On a saturated computer it
  returned with entries unwritten and files open: the last log lines could be lost at shutdown. It now puts the writer
  at normal priority and waits 30 s. Fixed afterwards (0.1.12, above): a writer that needed longer still lost lines,
  and nothing said so.
- **Fixed (#104).** `AlertService`: a timed save of `notices.json` that failed, because something held the file at
  that moment, was not tried again until the next change or the shutdown. It is now tried again every 10 s
  (`AlertService.RetryAfter`) until it is made; a change in that time is still saved after 1 s. One warning is logged,
  as before. Fixed afterwards (0.1.12, above): the save made at shutdown was tried once.
- A GoTo to a tracking target can end "The mount did not reach the target" when the processor is starved: the slew
  planner times each correction by the last. No race was found. Seen in tests with eight runs at once.
- `MountSession.ConnectTimeout` of 30 s was passed three times with eight test runs at once. Looked into for 0.1.12
  (above): no fault in what happens when it runs out.
- Fixed afterwards (0.1.12, above): `ReplyReader.Read` looked at its deadline before it read, so a link thread held
  up for longer than the first-byte wait reported no reply though the reply was in the buffer.

**Tests still at risk, and why they were left:**

- `PulseTimingTests.Pulses_have_the_requested_length_while_polling`: an acceptance test on real time with limits the
  owner set (2 ms median; 5 ms at the 95th percentile, 20 ms on CI). It read 5.3 ms once with 72 runs at once.
- Made sound afterwards (0.1.12, above): `MonitorTests`, the Sky-Watcher goto-pulse tests, and the sleep in
  `HealthGuidingTests`.
- Most of `ClientWatchdogSessionTests` (Slow), and the pacing of `HealthGuidingTests`: end to end on real time.
- Any test with a blocking slew can meet the starved GoTo above.

**Second pass, 2026-12-25 (#112).** The tests that the reviews of the review fixes named as still trusting the clock,
and every fixed sleep left in the tests, were gone through again. Test code only: 38 test files, no product file.
More than 50 tests now wait for the thing itself: a look of the code that is counted, a signal, or a state that could
not be so otherwise. The sleeps that remain are polling loops with a limit, lower limits on time, or follow a state
that already shows the decision, and each says so in a comment. Each rewritten test was seen to fail with the
behaviour it covers broken. The changed classes pass held to two processor cores; the watchdog and PEC classes also
on one.

Found on the way:

- Two watchdog tests the first sweep missed slept 7 s and then checked that nothing had been stopped
  (`A_move_by_the_pages_or_a_hand_control_is_not_watched` and the one for a slot with the watchdog off).
- `VoiceAreaTests.A_guide_button_is_said_once_however_long_it_is_held` never covered a held button: tracking was off,
  so the first pulse was refused and the button never repeated. It does now.
- `GamepadTests.A_button_pressed_once_acts_once_however_long_it_is_held` could not tell one toggle from three.
- `PecLowFindingsTests.A_sync_of_more_than_the_turns_wanted_ends_a_capture…` failed on one starved core, on `main` as
  well: a sync stops tracking for a moment, and on a starved computer that moment outlasted the engine's look in
  every one of its eight goes. The test now keeps the engine from looking until the sync is over.

**Four made sound by a small change in the server, 2026-12-25 (#113).** Each change is something for a test to wait
on or to set, and alters nothing the server does. Each test was seen to fail with its behaviour broken, and passes
held to two processor cores and to one.

- `ReviewOfLimitsTests.A_stop_that_follows_the_limit_prevents_its_park`: `PointingLayer` counts the parks that limits
  ask for and those made or let go (`LimitParksAsked`, `LimitParksSettled`). The test waits for the two to be equal.
- `LostLinkTests.An_ordinary_disconnection_raises_no_warning`: `MountSession` counts what the link's news has started
  on pool threads and not finished (`LinkWorkUnderWay`). The test waits for none. Left: it takes the link's thread to
  have ended when the disconnection returns, which a close gives 5 s for; a computer stalled for longer could let a
  fault through, but cannot fail a sound server.
- `SetupTests.A_page_that_comes_back_in_time_keeps_the_request_open`: `SetupCoordinator` takes a `TimeProvider` and
  counts the times to come back in that have run out (`GracesOver`). The test moves the time itself.
- `PecLowFindingsTests.Playback_keeps_the_worms_phase_through_a_sync_whose_offset_is_saved_late`: the 5 s for which
  playback carries the worm on can be set (`PecEngine.LongestCarried`). The test makes it 30 minutes, so its eight goes
  and its 4.5 s gate are gone. Left: the simulated mount moves in real time, and the test allows an eighth of a turn
  (3.75 s) for the worm standing still in a sync.

**Still trusting the clock.**

- Made sound afterwards (0.1.12, at the top of this record): the three PEC checks that nothing was played unasked,
  `SlotHealthTests.Evaluating_asks_the_mount_nothing`, the sleep in `HealthGuidingTests`, `MountLinkSafeStopTests`,
  the 4.5 s wait in `SkyWatcherDriverTests`, `PecDisconnectTests` and `An_ASCOM_MoveAxis_then_silence_stops_the_axis`.
- The pulse timing test's limits and the GoTo on a starved processor are as the owner left them.

## Fix reviews, 2026-12-24

- **Releases.** 0.1.7 and 0.1.8 are published as pre-releases. 0.1.8 holds everything in this section. Work goes
  through pull requests again (#92 on).
- **Reviewed.** The fixes that followed the spec reviews, and the easter eggs, by nine reviewers at `75f64d5`. The
  record is `reviews/2026-12-24-fix-reviews.md`: 5 high, the medium and the low findings, and what was done about each.
- **Fixed.** The high findings (#95), the medium (#96) and the low (#97). Each fix has a test that failed first unless
  the record says it was checked by reading or a stub. **None of it has been tried on a mount, a phone, in a browser or
  with PHD2**, and the German, French, Italian and Chinese of the new words is unchecked.
- **Decided by the owner, and so not open:**
  - Comet Sweeper covers the phone's Stop and direction pad, and Cloud Busters the page's Abort buttons.
  - The moon story was rewritten and is bright green. The easter eggs are not listed in `CHANGELOG.md`.
  - Drift alignment on a star that shows too little of the error gives its warning and carries on: a figure under the
    target still ends the stage as Done.
  - Installs of 0.1.4 to 0.1.7 with pre-releases off, the default, are offered no update while every release is
    flagged a pre-release on GitHub.
  - South of the equator the phone's W button moves the scope east unless Flip E/W or Reverse E/W is on.
  - After a site saved across the equator the pole clock shows the new site's name over the old latitude until the
    next connection.
  - Setup's notices card cautions while Critical is unticked. One device is shut out for a day after 20 wrong PINs.
- **Left as it is, by the record's account:**
  - Settings: the parked flag is kept when only one side has an adapter identity and the port text matches. A fork that
    owed a turn across the equator before 0.1.8 has no latitude recorded and is still guessed at.
  - Client watchdog: **Keep going** on a phone page whose PIN was changed has no check; the page is sent away within a
    second.
  - Phone PIN: the 100-a-day limit stands, its counts are in memory, and typing the same PIN again asks every phone
    again.
  - PEC: raw commands pass no PPEC rule; a training begun outside the server does not stop a playing curve; the Reset
    to defaults button's click is not driven by a test.
  - Drift alignment: PHD2 lost while acquiring or settling ends the stage; the plot stays after Stop; `DriftPanelTests`
    still try localhost:4400. (Changed 2026-12-25: they no longer do; the test harness stands in for PHD2.)
  - Mount health: whether the controller keeps its low-voltage flag until power-off is not known.
  - Update check: GitHub's ordering of releases was not confirmed from its documentation.
  - Rate fault script: outside the final stop a status reply is matched by length only, and motion under about 20
    counts a second is below what its two reads can see.
- **To see on screen or on a mount.** The list that was here is now part of `mount-tests-to-run.md`, which on
  2026-12-25 became one checklist of everything to try by hand, the Load test on the N100 included, in the order of
  what is needed to hand: a browser, PHD2, the N100, a phone, the mount by day, the mount under the sky.

## Changed 2026-12-20 to 2026-12-24

- **Releases.** 0.1.4, 0.1.5 and 0.1.6 are published as pre-releases. Versions are written without leading zeros
  (`CHANGELOG.md` says why). Since #91 the work has been committed straight to `main`, with no pull requests.
- **Built.** The pointing model (the Points tab; `specs/pointing-model.md`, `pointing-model-guide.md`), health episodes
  and **Last Captured** on the Overview, a Notices tab for each mount and a Notices card on Setup, the watchdog's state
  bar and log lines, the drift alignment card's changes, network access for the phone pages behind a PIN, and the easter
  eggs (Cloud Busters, Comet Sweeper and the moon story, with sounds). The easter eggs have no spec; they were reviewed
  later that day.
- **Spec reviews.** Every spec in `docs/specs/` has been reviewed and its findings dealt with; the pointing model twice.
  `reviews/spec-review-priority.md` has each finding. Left open there, by the reviews' own account:
  - PEC: engine errors are English only.
  - Client watchdog: a program that hangs without exiting is not caught, and a server that crashes is not covered.
  - Pointing model: syncs in the wrong kind of coordinates taken close together cannot be told apart; the 15″ floor and
    the factor of 2 in the polar figure's ± are a judgement; the drift check compares sizes only. The second review did
    not look at a browser, two open pages, a real mount, a full restart, an import from another computer or
    permanent-pier sessions.
  - Phone alerts: emergency receipts are lost at a restart; the topic is still in exported settings; nothing was sent
    to a real service.
  - Hand control: a PIN of three digits is slowed, not strengthened.
  - Mount health: the spec and the code differ on a stopped Windows Time service; a fault turning Red after **Clear** in
    the same run is not counted; pulse latency has no limit in milliseconds.
  - Polar tab: altitude refraction is reported, not removed; nothing tried with PHD2 or on a mount.
    (Changed 2026-12-29: the drift alignment was tried with PHD2 and its simulator; not on a mount.)
  - Rate fault test: its fixes were run against a stand-in only, and `stash@{1}` is left as it is.
  - Notices: the pop-out's notice button fix passed in the desktop window on 2026-12-29.
  - Setup wizard and settings: the limits and the trade-off written under their findings.
- ~~**Reviews not made.** The fixes that followed the spec reviews have not been reviewed, but for the pointing model's.~~
  Reviewed and fixed on 2026-12-24; see "Fix reviews" above.
- **On the mount.** `mount-tests-to-run.md` is the list. Passed on mount 6 on 2026-12-23: Stop and the limit stop from a
  phone, the watchdog's warning, park, **Keep going** and Stop during its park (with Cartes du Ciel), and parked across
  a restart at home. Health colours after a pulled cable were seen in part. Not run: the sync run and the direction to
  move for the pointing model, PEC with PHD2 and PEC playback, the phone's Wi-Fi loss and PIN change, the watchdog with
  NINA ended or suspended and its phone warnings, drift alignment with PHD2, both imports, and a restart parked away
  from home. (Changed 2026-12-29: drift alignment was run with PHD2 and its simulator; not on the mount.)
- **Performance.** The Load test on the N100 has not been run (the owner, 2026-12-24). The server has gone on changing
  since the instrumentation was built, so its figures will be of the build that is run.

## Changed on 2026-12-06

- The Sky-Watcher driver exists (see `SKYWATCHER-DRIVER.md`) and is tested against a protocol-level fake controller
  only. The Celestron project is still empty.
- The GPS reader has been run against a receiver by the owner (COM4): it gave a position once the wait was 20 seconds.
  The wait is now 20 seconds to start, 5 to 120, and remembered.
- The gamepad's Learn works on a real Xbox 360 pad through Windows' joystick interface. The Xbox pad is now read through
  XInput instead (`346c3f3`), which has **not yet been tried on a real pad**; other pads still use the joystick
  interface, which leaves handles behind (about 13 a second while running).
- The web server refuses a request whose `Origin` is not its own address (`ef201cb`); before, a page of another site
  could open a circuit's web socket to it. Tested; nothing in the browser was seen.
- `PointingLayer.EndMotion` (found in the review of 2026-12-06) waited on the motion's task with no limit while holding
  the command lock. It now waits `PointingOptions.MotionEndLimit` (10 s) and then lets go of a motion that will not end,
  with a warning. Tested with a motion stuck where cancelling cannot reach it. Whether a real driver can hang that way
  was never shown.
- GSServer features found missing that are not on the "left out" list of `GSSERVER-GAPS.md`: a few voice messages only. The Notes page
  is left out by the owner, and a maximum slew rate is not wanted, as a Sky-Watcher controller sets its own goto speed.
  The ST-4 guide rate is built, untried on a real mount. See that file.
- The tests use xunit 2.9.3, which NuGet lists as legacy (xunit.v3 is its successor).

## Desktop window and page changes (2026-12-09)

The desktop window (`GS.Mounts.Desktop`, an Avalonia web-view window) and the page changes beside it were tested with
the LocalServer suite (1595 passed, 1 skipped, at `49dded7`) and a few runs of the window. Not verified:

- The tray's **Open in browser** menu, the **Tray Options** settings (On startup, On first connect, Start with
  Windows) and the Run-key entry they write have not been seen working. Opening on first connect has not happened.
- The installer's desktop-window parts (publish into `out/server`, the second `AppMutex` name, the Run-key removal on
  uninstall) have not been compiled with Inno Setup on this computer; CI does.
- The window came up blank once and the cause was never found (possibly contention on its web-view data folder). It
  retries three times at ten-second intervals and has a Reload command. Not seen again.
- The main window's title bar is drawn by the window with a diagonal pattern, so it is not Windows' own. Its icon sits close to the
  title, and a space before the title is a guess at the gap, never seen. Dragging it, double-click to maximise and its
  right-click Reload menu were not tried by hand. Windows still draws the minimise, maximise and close buttons, and an
  extra full-screen button beside them.
- Pop-out windows (`PopOutWindow`) now share that title bar (`TitleStrip`), the theme colours, F5/Ctrl+R and a
  right-click Reload, and open sized to the page's content once it has drawn (a page can instead declare its size with
  `data-popout-size`, as the gauges do; they also grow and shrink with the window). Only their place is kept
  (`popout.json`), not their size, and each further one open is set 32 pixels down and right. Seen working on 2026-12-09
  from the real window: hand control, actions, gauges, coordinates, PEC, snap, charts and 3D model each opened once at a
  sensible size. Pages taller than the screen (PEC) stop at 90% of it and scroll. Not yet tried in a pop-out: dragging,
  double-click maximise and the right-click Reload. Once one click opened two pop-outs, the first blank; it has not come
  back in about ten openings and its cause is not known. A pop-out has no remembered maximised state.
- The window restoring a maximised placement has not been seen.
- Not seen in a browser or window: the server settings page's foldable cards, the expand/collapse-all icon there and on
  the Setup tab, the help buttons (settings, gamepad, ASCOM Chooser, GPS dialog, Sites, Logs, Notices), the tighter
  margins and top bar, and the header's count with no label. The help in the GPS dialog's narrow columns may need
  adjusting.
- "Logs at that time" from a notice was not tried against real notices; the sample notices used had invented times.
- The text added in German, French, Italian and Chinese (the new settings, tips and help) was written from English.
  The tray's "Open Desktop" and "Stop All Movement" were changed in English only.
- The ASCOM Chooser help opens upward; the other new help pop-ups open downward and may run off the bottom of a short
  window.
- A hang of the whole web server was seen once while the server ran under Visual Studio; it was found by the owner
  and its cause was not recorded here.

## Overview and menu connection marks (2026-12-19)

Built on `main` at `35c7022` (PRs #82, #83, #85 and #86). Built and compiled only; none has been seen on screen, and none
has a test.

- **Overview rows** (#82). A row whose link is not Disconnected gets a green tint and bar (`live`); a mount that is set up
  but disconnected is dimmed (`idle`); an unused slot is plain (`unused`). No test for the three row classes.
- **Menu badge** (#83). A connected mount's number badge in the menu is green and idle ones are grey; the menu looks again
  every 2 seconds so the colour follows the link. Not seen changing colour as a mount connects or drops.
- **Overview check** (#85, changed in #86). A big check (`connected-check`) takes the place of the health dot when the
  link is anything but Disconnected, or an ASCOM or API client (`ComClients`; the pages' own are not counted) is on the
  slot. It takes the health colour, so a warning still shows. Not seen with a client attached and the link down, which the
  code allows (any COM call registers a client, connected or not), and not seen with a Degraded or SerialFault link.
  Open: the check sits inside the `slot.Health is { }` block, so a slot with no health data shows no check; and how long a
  client stays counted after its last call depends on `ConnectionRegistry`, which was not read.

## Phone pages, View menu and connection (2026-12-20)

Merged as #91 on 2026-12-20; checked with headless-Chrome screenshots and tests. On 2026-12-23 Stop and the limit stop were
tried from a phone on mount 6 and passed; the other pages have no recorded check on a phone. Every phone page
has a **View** menu (three bars): Home, 3D model, Polar, Gauges, Actions, Settings. A status bar at the bottom of every page holds
the state word and all messages (Not connected, faults, limit, guiding). Pages: `HcActions` (`/hc/{slot}/actions`: GoTo, Spiral
search, Flip SoP, Find home, Auto home, ReSync, Mount info, PEC and PPEC on/off, Stop; each that moves the mount asks first),
`HcSettings` (phone and desktop lights, Red, and which readings the Home page shows, kept on the phone), `HcGauges` (the desktop
gauges). Home: one move-rate dropdown (the mount's own rates), Axis 1/2, limit headroom coloured red/amber/green, readings in
equal columns, and the pad takes the height left so the bar always fits. The hand-rate chips are gone from Setup.
*Differences from the desktop:* the spiral has no map or camera calculator and Auto home no sensor positions; PPEC Training is not
on the phone. *Connection:* the phone connects as a client of its own (`MountPanel.PhoneClient`), apart from the desktop's; each sees
the mount only once it has connected itself (a program such as CdC still shows on the desktop). Per mount, **Speak while using phone**
(`VoiceWhenPhoneOnly`, on by default) off keeps the server's voice quiet while the phone is connected and the desktop is not.
The Actions, Settings and Gauges pages have not been tried against a real mount from a phone.

## Phone hand control banner (2026-12-19)

Removed at the user's request: the "Guiding active" banner on the phone hand control (`HcMount.razor`) is gone, with its
CSS. The guiding count still shows in the status list. The `HcGuidingActive` string is now unused.

## Performance instrumentation (2026-12-19)

The spec is `C:\Temp\GReenSwamp fixes\Flip-Issues\GS.Mounts performance instrumentation spec.md` (written 2026-12-19
against `main` at `27a63c2`). Build steps 1 to 5 are on `main` (PRs #66, #67 and #70). Step 6 and the checks below are not done.

- **Built.** Five timestamps per guide pulse and a `PulseTimingRecorder` per slot and axis; a `ProcessSampler` and the
  `Summary|process|...` line; the pulse part of the per-slot `Summary` line; a `Health|...` log line for each check
  status change and amber and red seconds per check; the five `gs.*` actions and `SupportedActions` through
  `PerformanceFigures`; and the new figures in `SixMountLoadTests` (a pulse table, `load-<stamp>-pulses.csv`, and
  `GS_LOAD_ACTIONS=1` to call the actions ten times a second).
- **Differences from the spec.** The recorder keeps the last 1000 pulses (5 minutes) and takes exact percentiles, not
  fixed-bucket histograms. `MountApi.AxisPulse` is not stamped, as `PulseAxis` is the layer's entry for it. The process
  figures are reset along with a slot by `gs.metrics.reset`, as they belong to the server.
- **ConformU.** Run on 2026-12-19 against `main` at `f3c646b`, on simulator slot 1 (`ASCOM.GS.Mount1.Telescope`, a
  per-user registration that was removed afterwards): 0 errors, 0 issues, with the five `gs.*` actions in
  `SupportedActions`. The run rewrote the `lineage` line of `%ProgramData%\GreenSwampMounts\settings.json` and changed
  `settings.json.bak` and `notices.json` (the last not looked at).
- **Not done** (still so on 2026-12-24). The Load test on the N100 (step 6), including ten action calls a second leaving the dispatch figures
  unchanged (`GS_LOAD_ACTIONS=1`). The `Summary` pulse part and the `Health|` lines have not been seen in a real session log with a connected mount; only
  the process line has (a simulated run on 2026-12-19).
- **Held back until a Load test scenario fails** (not built): letting `PulseGuide` hand its job over without waiting on
  `_commands` (P1, P2); clearing Windows power throttling at start and, if needed, raising the two pulse threads (P3, P5,
  S7); moving `Starting` handlers off the pulse thread and sustained low-latency GC (P4). A 15 s all-simulator load run
  on 2026-12-19 showed lock waits of up to about 2 s on mounts that were also slewing, with wake under 0.2 ms; that is
  not one of the plan's scenarios, but it is where the first of these would be looked at if the N100 run fails.

## Safety choices to revisit

| Item | Checked |
|---|---|
| The hand control's Abort does not ask; other stop buttons do, which adds a step to an emergency. | Yes |
| The hand control window has no button that stops tracking: its Abort leaves tracking on. | Yes |
| One click keeps the mount moving with nothing held. | |
| Dialogs (GoTo, spiral search, setup dialogs, GPS, health, auto home) cover STOP ALL while open. | Yes |
| Typed park positions on a German mount are not checked for collisions. | |
| Default guide pulses are the move rates, up to 4 °/s for 1000 ms. | Yes |
| An abort from an **ASCOM client** does not cancel a move or pulse a page still has waiting, so it could follow the abort. Stops from these pages and STOP ALL do. A move already being sent as a stop arrives starts and is stopped at once, not prevented. The mount API was not looked at. | ASCOM only |

## Not verified

| Item | Checked |
|---|---|
| Sky-Watcher on a real mount, reported by the owner on 2026-12-09: an EQ6 Pro over USB passed ConformU and GS.TestHarness, and Cartes du Ciel connected to it. **Not yet used under the night sky.** Which build was used, and which of the checks in `SKYWATCHER-REAL-MOUNT-TESTS.md` these cover, was not recorded. The Celestron project is empty. (Rewritten 2026-12-09.) On 2026-12-23 some of `mount-tests-to-run.md` passed on mount 6; see the top of this file. | Yes |
| The installer is built, installed silently and uninstalled by CI. It has **not been run by hand** on a desktop. | Yes |
| The COM test scripts (`tests/Test-Com.ps1`) are not run by CI, and have not run since the site properties became writable and the names changed. | CI part |
| Self-elevation, and elevated with non-elevated clients, are untested on the present server. | |
| Milestone 1 checks are not done. The express-wait criterion was missed earlier and awaits the owner. | |
| The Windows voice has not been heard; tests use a stand-in. Voices were only listed. | |
| ~~The GPS reader has not been run against a receiver.~~ Run by the owner on 2026-12-06; see above. | |
| The auto home pop-up, Mount health and the Main tab's switches have been run on the simulator only; the pop-up has not been seen in a browser. | Yes |
| Sleep and wake: the power registration is accepted by Windows, but the computer has **not been slept or woken** with it, attended or by a timer. | |
| Serial fault: a mount that does not confirm its stop after the line reopens is **disconnected** rather than resumed. Proven with stand-in transports only. | |

## Left from the reviews of 2026-11-28

| Item | What is left |
|---|---|
| Fast guide pulses | On an equatorial mount the pulse's end is checked against the limits. On an **altazimuth** mount only the horizon limit is checked, not axis travel. |
| "Slewing complete" | A fault reported after the announcer has already seen the slew end could still be followed or preceded by "complete". |
| Part dialogs and ASCOM setup | The change (a dialog's Save no longer ends a waiting `SetupDialog`) has **no test**. |
| Page-only fixes | STOP ALL's position, switches following the mount, the park list reverting, Escape and keyboard in the spiral map were checked in a headless browser, with **no automated test**. |
| Second review | Reviewed at `711559b`: 16 findings, all fixed but the old voice choice, below. |
| Fix reviews | The fixes to both reviews have not themselves been reviewed. |
| Old voice choice | A voice and volume chosen server-wide by an earlier build are not carried over to the mounts (left on the owner's word). |

## Mount health (2026-11-30)

| Item | What is left |
|---|---|
| Alerts nothing raises | Repeated device errors, adapter not found, low voltage, poll rate below target and link errors are in the catalogue only. No driver adds health checks. (2026-12-24: the review of 2026-12-23 had low supply voltage colour health Amber; the others were not looked at again.) |
| Pulse latency | Can show Amber now and then while guiding, when a pulse waits behind a poll and another pulse. |
| Round-trip baseline | 50 ms is assumed for every transport until measured, so a slower one may colour for its first 10 minutes. Since 2026-12-23 a link slow from the start cannot be learned as slower than that 50 ms. |
| Wording | The dialog's units ("per 100", "deg", "ms") and the alerts check's text are not translated. |
| Setup | A data freshness Red age below its Amber age is accepted. The narrowed thresholds table has not been looked at again. |
| Help | Does not say that after a failed connection a mount stays Red until a connection succeeds, a disconnect from these pages, or a restart. |
| Efficiency | The once-a-second evaluation copies more than it needs; the dialog does not dispose its cancellation source. |

## Main tab switches (2026-11-30)

- On a window narrower than 900 pixels with nothing kept, the 3D viewer starts and is then disposed.
- Charts are gathered and their log written only while a mount's page or charts window is open.

## Import from another mount and from a file (2026-12-01)

- Seen in a headless browser with the simulator only; applying and a file chosen in the browser were tested without one.
- The Settings page's whole-file import for a mount is no longer offered; `ISettingsFiles.ImportSlot` is unused by the pages.
- Fields of the GSServer path are unchanged; a clashing connection is blocked for mounts and files only, not for GSServer.

## Build and tests

| Item | What is left |
|---|---|
| CI | **For now runs quick only** (2026-12-01): no fault injection or Conform unless started by hand with "full" ticked. The last full pass was of `0bf77ea`, with Conform Universal 4.5.3, in about 35 minutes. A branch with no pull request is not tested. |
| Pulse timing | On CI, 95 % of pulses need only be within 20 ms; elsewhere 5 ms. Under load a local run can fail this test. |

## Not built or not ported

- Encoders, alternate PPEC, GoTo Dec pulse and full current: built in the Sky-Watcher driver (2026-12-02), not tried on a
  real mount.
- GPS: setting the computer's clock is built (it needs the server to run as an administrator).
- Voice: a server-wide on/off is built (`ServerSettings.VoiceOn`, on the server settings page). Gamepad and mouse-lock messages are not wanted; the spiral
  search, hand control rate, PPEC training and limit messages are built.
- Spiral search: step sizes, limits and camera figures are remembered now, and so are the GPS port, speed and wait.
- Refraction applies only to J2000 conversions (as GSServer), and ASCOM cannot set `DoesRefraction`.
- Network (LAN) access is built for the phone pages only, behind a PIN (`LanGuard`, `AccessPin`); every other page is
  not served to the network. (Changed 2026-12-24; it was "off and not implemented".)
- Restore from the Settings page: putting a kept set of settings back from the page. Suggested with the copies by
  version (2026-12-26, `specs/settings-backups.md`), not built; the help says how to do it by hand.
- Curves and models in the support package: suggested (2026-12-26), not built. The package is made from
  `LatestSettings` and holds neither.

## Documents

- The build specification needs updating for Notices (section 13.5), Mount health and the Main tab switches.

## Translations

- All page, tray and spoken text and the help guide are in the five languages. The translations are Claude's.
- Messages thrown by the server (refusals, faults, registration problems) and log entries are English only, and the
  guide quotes two of them in English.

## ProgIDs renamed (2026-12-01)

- Telescopes are now `ASCOM.GS.Mount1.Telescope` to `…Mount6.Telescope`, and the mount API `GS.Mount1.MountApi` to
  `GS.Mount6.MountApi`. Builds before had `ASCOM.GS.Mounts.TelescopeN` and `GS.Mounts.MountApiN`, which ConformU refuses.
- Registering again removes the old names; until then a PC that had them shows both. Applications and scripts that saved
  an old name must be pointed at the new one. The COM class IDs are unchanged.
- Not run: the registration itself on a real machine, and ConformU against the new names.

## Smaller

- The ASCOM `Name` is "GS Mount N", while the driver information and description still say "GreenSwamp Mounts".
- A PC already registered shows "GS Mounts N" in the Chooser until it is registered again.
- A browser holds a breakout window to its own smallest width and to the screen's size.
- The COM spike is kept on the branch `spike/com`, which shares no history with `main`.
