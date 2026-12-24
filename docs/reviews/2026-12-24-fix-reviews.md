# Reviews of the fixes, December 24

The fixes made after the spec reviews (`spec-review-priority.md`) had not themselves been reviewed, but for the
pointing model's. Nine reviewers each took one area of them, on the code at `75f64d5`, each on a copy of its own. They
also looked at the easter eggs, which have no spec. They read the code and ran probe tests on the simulator and fakes;
no mount, serial port, browser, phone, PHD2 or outside service was used, and the probes were thrown away.

The high and medium findings were fixed on 2026-12-24; see "What was done", "The medium findings" and "The low findings" at the end. "Run" means a probe test showed it; "read" means from the code. Every area's other fixes
were judged sound. None of this is new in 0.1.7: the code reviewed is the code of 0.1.6 with that day's later fixes.

## High

| # | Area | Finding | How |
|---|---|---|---|
| 1 | Sites | **A mount that connects parked is never turned after its site crosses the equator, and the alert says it was.** The turn changes the chosen park position while parked, the settings service refuses that, the refusal is swallowed and the alert raised all the same. A mount that keeps its parked state (as Sky-Watcher does) goes on parking in the mirror pose until it is disconnected while unparked. `MountConnection.cs:146-157`, `SettingsService.cs:224-226`, `MountSession.cs:327`. The test covers only a mount that is not parked. | Run |
| 2 | Client watchdog | **With "Using the web pages counts" unticked, the watchdog never arms again once it has acted.** It stops tracking; the owner turns tracking on from the pages and leaves; no warning and no action follow, and the bar says "Watchdog stopped tracking 181 min ago" while the mount tracks. The same when the box is unticked after the pages re-armed it. The default (pages count) is not affected, and a Park is re-armed by the unpark. `ClientWatchdog.cs:542-560`. | Run |
| 3 | Polar tab | **The drift card's advice compares raw slopes, not errors, so a change of hour angle reads as a turn of the adjuster.** With nothing changed, a fresh altitude star gave the same 8.0′ error and "turn the other way". A right turn that cuts the error by less than about 13% can read as wrong, and on a west star a wrong turn can be hidden. `DriftAlignService.cs:680-681`, `:618-624`, `DriftMath.cs:128-138`. The geometry, signs, units and refraction figure were checked from first principles and are right. | Run |
| 4 | PEC | **With the PEC tab off since the server started, nothing renews the lineage, so an old curve is later taken as in step and plays at the wrong phase with no warning.** A connection not at park, or an auto home, leaves the lineage as it was; the tab turned on and the mount connected at park, playback starts, and with "play on connect" by itself. `MountSession.cs:329`, `PecEngine.cs:617`, `:652-668`. | Run |
| 5 | Rate fault test | **If the trace file cannot be written, the script's final stop is skipped.** The `finally` block writes to the trace before it calls `Stop-All`; with the disk full or the output folder gone it throws there, and no stop is sent, no warning printed and no summary written. The stand-in's axis was left running. `Test-RateFault.ps1:673`. | Run |

## Medium

**Park positions and the hemisphere** (settings, imports, wizard)

- Both imports set `Park.South` to null, which is read as "made for the site as it is now". A site changed before the
  next connect or restart is then not followed, and the mount's own positions kept by an import lose a turn that was
  still owed. `MountSettingsMap.cs:89`, `GsServerSettingsMap.cs:269`. Run. Found by two reviewers.
- The wizard's Finish marks positions as made for the new hemisphere without turning them, when the site was moved
  elsewhere and the mount has not connected since. `SetupWizardViewModel.cs:55`, `WizardRules.cs:143`. Run.
- A slot stays "parked" when loading removes the position it is parked at (an angle over 360° is now rejected); the
  next connect writes the mount type's default park position into the mount. `SettingsValidator.cs:173`. Run.
- An upgrade that fails and falls back to the backup still trusts the backup's parked flag. `JsonStore.cs:240-247`.
  Run; rare.

**Client watchdog**

- The repeated stop still halts a move of an axis to an angle (`MoveAxisTo`, the mount API only) begun just after the
  watchdog's stop. `WatchdogTarget.cs:114-117`. Run.
- While the watchdog's own park is under way the bar says "armed", and a **Keep going** pressed then is not honoured
  though the bar looks as if it was. `ClientWatchdog.cs:351-377`. Run.

**Phone hand control**

- South of the equator the wrong East or West button is greyed at a limit, so the only way back is disabled. The mount
  is still stopped at the limit. `HcMount.razor:34-36`, `AxisGeometry.cs:210-216`. Run.
- After one lost ping the page may never recover without a reload: no new ping is sent while one is unanswered. It
  fails safe, and Stop works. `handcontrol.js:190-208`. Read; needs a browser to settle.
- On the main page the park picker very likely covers Stop in portrait; the floating Stop was added to the Actions page
  only. `HcMount.razor:253-266`. Read.

**PEC**

- Renaming the curve that is playing puts an imported (EQMOD, PEMPro) curve on a clock, and its phase jumps.
  `PecEngine.cs:359`. Run.
- A curve or a capture can start while the mount is already training its own PPEC. `PecEngine.cs:991-994`. Run.
- Importing a mount's settings file brings back an old step offset and lineage. `SettingsFiles.cs:69-76`. Read.

**Polar tab**

- The old error and advice stay on the card as current through the next measurement and after a failure.
  `DriftAlignService.cs:603`, `:1027-1035`. Run.
- PHD2 closed while a measurement is paused leaves the stage stuck, with Dec guiding still off until Stop.
  `DriftAlignService.cs:940`. Run.
- A sign change inside the new slope's own noise gives "keep turning this way". `DriftMath.cs:133-137`. Read.

**Mount health**

- Low supply voltage now colours health Amber, and the Amber never clears for the rest of the connection: the
  driver's flag is reset only at connect. `SkyWatcherDriver.cs:57`, `AlertCatalog.cs:73`. Run.
- The tests of findings 1, 2 and 6 assert only the catalogue rows, not that health turns Amber. `AlertCatalogTests.cs:78-80`.

**Phone alerts**

- After an outage every waiting message goes separately and at once (40 in the probe); before the fix they were
  dropped after an hour. `PhoneOutbox.cs:276-279`. Run.
- A 429 whose reset time is already past is retried every second without end. `PhoneOutbox.cs:353-355`. Run.

**Update check**

- Skipping a release hides older full ones when the skipped release has a plain number, which is how every release
  here is tagged: whether it is a pre-release is judged from the version text. `UpdateChecker.cs:400-404`. Run.
- Tags that are not versions ("v2026", "v1") are now read as versions and offered to every install.
  `UpdateChecker.cs:355`. Run. Only the owner can make such a tag.

**Easter eggs**

- Comet Sweeper covers the phone hand control's Stop and direction pad, and a moving mount does not put it away.
  The file's header says this is intended; it needs the owner's decision. `sweeper.js:303-306`. Read.
- Cloud Busters takes Space and Enter from a keyboard-focused STOP ALL and covers the page's Abort buttons. A mouse
  click on STOP ALL works. `busters.js:348-360`. Read.

The music is made in code from note lists; no sound files are shipped. The moon story is a recognisable parody of the
first Star Wars film, which the owner may want to know ships in the installer.

## Low

Told in a line each; the reviewers' reasons are not kept here.

- **Settings and imports.** The wizard's import across the equator leaves a custom home unturned. The turn at connect
  is never saved while parked (the same root as High 1). One side with no adapter identity counts as the same mount.
  The wait for a held file sleeps inside the settings lock.
- **Wizard, sites, new install.** A type change on Setup keeps axis travel made for the old type. 0° is not offered on
  Setup when the simulator slot has saved limits with no horizon. A fork's "home" park position does not stay at home
  outside the wizard.
- **Client watchdog.** The "exited and still tracking" warning is lost if the dead program's object is released within
  a second. A normal close can be told as a crash in a window of milliseconds. Tests of findings 4, 7 and 12 do not
  drive the real thing.
- **Hand control.** `/export/pec/{slot}/{name}` passes the network guard with no PIN when the name ends like a script,
  and each request counts as presence to the watchdog. A circuit started without the persisted state is never revoked
  by a PIN change. The park picker is not checked after revocation. Stop on the Actions page acts on release. The lost
  banner hides behind full-screen sheets. The tracking offer covers Stop for up to 10 s. Park, Unpark and tracking
  block the page's dispatcher. 100 wrong PINs from anyone lock out new phones for a day. Most of the fixes' tests only
  search the source text.
- **PEC.** A poor "Tonight" curve is still played at the next connection. "Play on connect" starts with the tab off.
  Several tests would pass without their fix.
- **Polar tab.** The 0.5 cut-off is tested when the star is chosen, not when the error is reported. Stop at the slew
  question still ends PHD2's guiding. Two small races, and the owed Dec mode can be applied at the wrong moment.
- **Health, gauges, notices.** A nudge clears a serial fault's Amber with tracking still off. 99 later notices can push
  out a condition that colours health. The "low" mark vanishes with an unreadable voltage, and a Degraded link is never
  asked. `/notices?slot=abc` is a server error. A pop-out's notice button can miss the main window since each mount
  chooses its levels. Critical can be unticked with no caution.
- **Phone alerts and update check.** A cache with bad entries keeps its ETag, so "Up to date" can stay wrong. "Cleared"
  can still pass its alert at shutdown or after a refused send. Open alerts are given up an hour after posting, not an
  hour after they end as the spec says. A reset time far ahead blocks a channel, and an absurd one faults Send test.
  Only the first 100 releases are read.
- **Rate fault test.** A stop is taken on one status reply; replies are matched by length only; `$WarningPreference`
  of Stop defeats "never throws".
- **Easter eggs.** A key event with no key throws on every page. Cloud Busters stays open over Back and Forward. All
  egg text is English only.

## What was done, 2026-12-24

Each fix has tests that failed before it. Simulator, fakes and the stand-in only; nothing tried on a mount or with PHD2.

1. **Parked across the equator.** The turned angles are another pose, and a parked mount has not moved, so the turn is
   not made at connect: the mount is taken to stand where it was parked, the alert says the positions are turned when
   it is unparked, and they are turned and saved then, once. The old code also wrote the mirror pose into the counters
   at connect, which the review had not seen. A mount that starts at home is turned at connect. A turn that cannot be
   saved is said so. A saved home position now applies to a connected mount at once, as a park position did.
   Left: a parked fork with no park position chosen is still taken to stand at the new hemisphere's default.
2. **Watchdog.** Tracking on, a GoTo, a move, a flip, Find home or an unpark from the pages arms the watchdog again
   after it has acted, whether or not the pages count, with the whole wait from that command. A page merely open or
   used for anything else still does not count when the box is unticked. Before the watchdog has acted, nothing is
   changed. Left: the box ticked and unticked again with no page use between goes back to "acted".
3. **Drift advice.** Each measurement is turned into a signed error at its own star's hour angle at the middle of its
   own run, with its standard error scaled the same way, and the advice compares those. The card's error is the same
   figure. A cut of a tenth is only just outside the noise of a three-minute run.
4. **PEC lineage.** The session, not the engine, renews the lineage: at a connection not at park, an auto home and a
   ReSync (the third was not in the finding). The engine no longer saves it. The pointing layer has a new `ReSynced`
   event for this.
5. **Rate fault test.** A trace that cannot be written is let go of before the stop, with a warning.

## The medium findings, fixed 2026-12-24

Each has a test that failed first unless said. Simulator, fakes, fixture files and local listeners only.

- **Park positions and the hemisphere.** Both imports now record the hemisphere the positions were turned for and turn
  the mount's own kept positions and home with them; a source that still owed a turn is read as it would park once
  turned. A parked target that owes a turn refuses an import of park positions until it is unparked. The wizard starts
  from the hemisphere `Park.South` records, follows a site moved while it is open, and turns a custom home on import.
  A slot parked at a position that loading removed is no longer taken to be parked, and neither is one read from a
  backup after a failed upgrade. Left: a fork's park position at the old default home is turned, not moved to the new.
- **Client watchdog.** A move of an axis to an angle counts as the axis taken over. A new state says the watchdog is
  parking, stopping tracking or raising its alert while it does so; a **Keep going** then is logged as too late and
  does not end the park. Left: the help pages do not mention the new wording.
- **Phone hand control.** The mount now says which way axis 1 turns to go further past a limit, and the page greys the
  button with that sign: tested at latitudes 51.5 and -35 with each reversal. Found on the way and **not changed**:
  south of the equator W moves the scope east unless Flip E/W or Reverse E/W is on. The ping is numbered and given up
  after 3 s, checked with a stub in Node only. A second Stop floats above the main page's sheets, checked on a static
  mock in headless Chrome no narrower than 500 px. Neither of the last two was seen on a phone.
- **PEC.** One routine prepares a curve for playback, used by Select, SetPlayback and Rename. PPEC on or training
  refuses playback, capture, resync and play on connect; the driver API a COM client reaches could switch PPEC on under
  a playing curve, and now asks first. Raw commands still pass no rule. A settings file imported onto a slot keeps the
  slot's own lineage and step offset.
- **Polar tab.** The error and advice are published only while they stand; after Measure again, a failure or Stop the
  card says "last measured". A lost PHD2 is reconnected to from a paused stage too. An error within twice its own
  standard error gives "as near as this measurement can tell", which also takes the place of "no clear change" when
  both readings are inside the noise.
- **Mount health.** A low supply report ends when the voltage next reads 11.0 V or more, whatever the controller's
  flag says: whether that flag is kept until power-off is not in the command document and needs a mount to settle.
  End-to-end tests now show Amber for a moving axis, a mount left stopped after a serial fault and a low supply, and
  Red for a limit with nothing to stop the mount; each was checked to fail with the behaviour broken.
- **Phone alerts.** More than three messages that waited through an outage go as one summary; news of an alert not yet
  delivered takes the place of its waiting message. A rate limit holds a channel for at least a minute, doubling to an
  hour. A reset time is capped at an hour and read for Pushover only, so a Pushover over its monthly allowance is now
  tried hourly.
- **Update check.** A skip hides exactly that version and several are kept; a release is a pre-release if GitHub flags
  it or its number has a label. A tag must be three or four numbers. A cache that lost an entry forgets its ETag. The
  release link must be of this repository. **To know:** installs of 0.1.4 to 0.1.7 have the old code, and with
  pre-releases off, the default, they are offered nothing while every release is flagged pre-release on GitHub.
- **Cloud Busters.** Space and Enter go to a control the keyboard was moved to since the game opened, and the game is
  put away, as a click there does. Read only; not tried in a browser. The game still covers the page's Abort buttons,
  as Comet Sweeper covers Stop.

Low findings fixed along the way: the wizard's import leaving a custom home unturned, the "low" mark lost with an
unreadable voltage, the uncapped reset time and Send test faulting, the cache keeping its ETag, the release link, and a
key event with no key. A test of the PEC auto home that asked for tracking a moment too soon was put right.

## The low findings, fixed 2026-12-24

Seven lots, each with tests that failed first unless said. Simulator, fakes, fixture files, stub handlers and the
script's stand-in only; nothing on a mount, a phone, in a browser or with PHD2. Translations of new words are unchecked.

- **Settings, wizard, sites.** A type change on Setup drops axis travel and lists it. 0° is offered over limits with no
  horizon. A fork's former latitude is now recorded (`ParkSettings.Latitude`, forks only), so `Follow` moves a park
  position at home to the new home on either side of the equator; German mounts are untouched. Readers of settings no
  longer wait for a save that waits on a held file: a client's MoveAxis and PulseGuide read settings first and could be
  a second late. **Left as it is:** `SameDevice` with an adapter identity on one side only; dropping the flag there is
  no safer. Left: a fork that owed a turn before this build has no latitude recorded and is still guessed at.
- **Client watchdog.** A client removed as lost is judged at that moment, so "exited" is told whichever of the check
  and the release comes first; it is also told for a lost last client when the mount is kept open for the gone rule. A
  disconnect seen on a second read is not a crash. The stop's confirming read compares with where tracking would have
  taken the axis: shown wrong before with a rate offset of 40 and with an alt-az mount at 89.5°. Found by the new page
  test: the phone page setting its move rate counted as page use; it no longer does. Real-target tests of each hold
  added. Dismissed: ticking and unticking "Using the web pages counts" says nothing untrue.
- **Phone hand control.** The guard passes only `/_framework/`, `/_content/` and the manifest; a test walks every
  mapped route from the network. A phone with no PIN stamp is revoked. Park picker and mount list check revocation.
  Stop on Actions acts on pointer-down; Gauges and Settings have a Stop and the banner; the banner is above the sheets;
  a Stop floats over the tracking offer and the pad is quiet for 750 ms after the offer closes by itself. Park, Unpark
  and Tracking run off the page's dispatcher. Twenty wrong PINs from one address shut that address out for a day; a PIN
  post from another origin is refused and not counted. The script and styles were changed by reading only. **The
  owner's:** the 100-a-day limit, the figure 20, counts kept in memory, and that typing the PIN again asks every phone
  again. Left: the watchdog's Keep going on a revoked page.
- **PEC.** A poor curve and a hidden tab both stop "play on connect"; this holds for every captured curve, not only
  Tonight's. A capture ends on the counter write itself (real: a 1.3-turn sync went to the fitter when the offset was
  saved late). Playback carries the worm on through a sync for up to 5 s. The half-turn "before" figure is a whole
  turn's. Tests tightened and added as the finding listed; the Reset button's click itself is still not driven.
- **Polar tab.** A star showing under 0.5 at the middle of its measurement gets a note, gives no advice and is no
  reference, and Measure again takes a fresh star. **Decided by the owner:** the warning is given and the stage carries
  on, so a figure under the target from such a star still ends it as Done. A stage undoes only what it did to PHD2.
  Phase writes are refused after a failure. A late reconnection is closed. Start is refused while the Dec mode is put
  back. The star is placed again until the horizon agrees. The move baseline is taken when the slew ends: **watch on a
  mount** that a position lagging the end of the slew by over 1° does not end the stage. The site is not saved while a
  stage runs. A socket lost at the slew question is reconnected before the slew. Left: a socket lost while acquiring or
  settling ends the stage; the plot stays after Stop; after a cross-hemisphere site save the clock shows the new name
  over the old latitude until the next connection; `DriftPanelTests` still try localhost:4400.
- **Health, gauges, notices.** `fault.Link` ends as the other faults do. An unresolved condition is never trimmed, so
  a colour's list may pass 99. A link not Connected marks the supply unread. `slot` and `session` are read as text and
  the sentinel is gone. Mark all read marks what was drawn. The limit wording looks at every limit reached. The link
  window counts a failed request once. The pop-out script navigates the opener itself: read and run in Node, not in a
  browser. A caution shows while Critical is unticked: an addition to the owner's card. A default-threshold test runs
  on a controlled clock.
- **Phone alerts, update check.** Shutdown sends alerts, then each "cleared" whose alert got through; a refused raise
  is recorded. Give-up is an hour after the alert ended. Header names merge by element. The old token goes before a
  new server is saved. Packages are scrubbed line by line; a topic under six characters is not searched for in free
  text. Pushover's reset within 32 days is waited for, which undoes the hourly retry of the medium fix. The update
  check follows `rel="next"` to 10 pages and redirects only to GitHub, and holds the running version to the tag form.
  GitHub's ordering of releases was not confirmed from its documentation; the paging removes the dependence on it.
- **Rate fault script.** Stop-All wants "stopped" and two agreeing position reads; warnings cannot throw; the summary
  is guarded; only `!0` means no pPEC question. Stand-in suite only. Left: outside Stop-All a status reply is still
  matched by length, and motion under about 20 counts a second is below what the two reads can see.
- **Easter eggs.** Cloud Busters closes on an address change; Comet Sweeper handles a lost pointer and compares
  troubles by their text; best scores are read once; muted, the story schedules nothing and unmutes in place; the note
  list is built on first use. Node stubs and reading only.

**Decided by the owner, 2026-12-24:** Comet Sweeper covering the phone's Stop and direction pad is to stay as it is.
The moon story was written anew, with nothing taken from the film, and its words are bright green.

## Not covered

No browser, phone, mount or PHD2. The fixes to the reviews of 2026-11-28 were not taken up apart: the full code review
of 2026-12-17 and the spec reviews have been over that code since. Each reviewer's own list of what it did not look at
was not kept.
