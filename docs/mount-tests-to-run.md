# Tests to run by hand

Saved 2026-12-22. Made into one checklist on 2026-12-25, for release 0.1.9, from this file and from the list "To see
on screen or on a mount" that was in `OPEN-ITEMS.md`. Kept up to date as changes are made. The automatic tests cannot
cover any of these.

- `[x]` is passed, with the date and the mount. `[ ]` is not run, or run only in part: the note under it says which.
- The sections are in the order of what you need to hand: a browser, PHD2, the N100, a phone, the mount by day, the
  mount under the sky.
- If one goes wrong, send the mount's session log for that day, and say which test.

On 2026-12-29: 64 tests, 24 passed, 2 run in part, 38 not run. Test with release 0.1.15 or later; the one marked
"after 0.1.15" needs the release that follows it.

## 1. At the desk: the browser and the desktop window

No mount is needed. A simulator slot will do.

- [x] **Phone access says what is missing (new in 0.1.13).** With network access never switched on, open a mount's
  Setup page and tick **Phone access**: a pop-up says network access is off; OK closes it and the tick stays. In
  Server Settings tick **Network access**, set a PIN and save, and do not restart. Untick and tick **Phone access**
  again: the pop-up now says to restart the server. Restart it and tick once more: no pop-up, and the code for the
  phone shows under the box. The help has a new section, "Phones and tablets", and the tour "How to use the phone"
  begins at network access and the restart.
  *Passed on the simulator, 2026-12-29.*
- [x] **A message closed stays closed (new in 0.1.13).** With a message showing at the foot of a mount's page, such as
  the one saying a program changed the mount's site, close it with its X, go to another page and come back: it is not
  there. Open a second window: there it shows.
  *Passed on the simulator, 2026-12-29.*
- [x] **Closing a notice marks it read (new in 0.1.15).** In Server Settings tick **Show developer options** and press
  **Make test notices**: a critical notice and an error show in the corner of the page (a warning too, if warnings
  are shown as pop-up messages), and a message at the foot of the page. Close the critical one and the message at
  the foot with their X. On the Notices page, Server tab, both are under **Read** and neither is under **Unread**.
  The error, which goes by itself after 15 seconds, and the warning are still under **Unread**.
  *Passed on the simulator, 2026-12-29.*
- [x] **Mark notices as Read, unticked (new in 0.1.15).** In Server Settings untick **Mark notices as Read** and save.
  Press **Make test notices** again and close the critical one and the message at the foot: on the Notices page all
  four of the new ones are under **Unread**. Tick it again and save.
  *Passed on the simulator, 2026-12-29.*
- [x] **Unread and Read lists (new in 0.1.15).** On the Notices page, Server tab, with some test notices unread: the
  buttons say **Unread (N)** and **Read (N)**. Click a notice under **Unread**: it goes from that list at once, the
  first number falls by one, the second rises by one, and the notice is under **Read**. Press **Mark all read**: the
  button says **Unread (0)** and its list is empty. Under **Read**, type a word in the search box, choose a severity
  and change the order: the list and both numbers follow, as they do under **Unread**. Press **Remove read**: the
  test notices under **Read** are gone.
  *Passed on the simulator, 2026-12-29.*
- [x] **Many messages at the foot of a page (new in 0.1.15).** In Server Settings press **Make test notices** eight
  times, closing nothing: eight messages stand at the foot of the page, in a strip that scrolls, beside the three
  pop-up messages in the corner. Nothing of the page shows through between the messages, or between them and the
  pop-up messages, also while the page is scrolled behind them. Each of them has the colour of its notice on the
  Notices page, yellow in the Day and Dark themes.
  *Passed on the simulator, 2026-12-29.*
- [x] **A colour for each level (new in 0.1.15).** In the Dark theme press **Make test notices**: the top of the page
  counts the critical notice in red, the error in orange and the warning in yellow, each on its own; the pop-up
  messages and the rows on the Notices page are edged the same, and the message at the foot of the page is yellow.
  The tray icon's mark is red; read the critical notice and it is orange. Look again in the Day theme. In Night
  everything stays red.
  *Passed on the simulator, 2026-12-29.*
- [x] **An information notice is blue (new in 0.1.15).** On a connected simulator mount press **Park** (unpark it first
  if it is parked). When it is parked, open the Notices page: the top of the page counts its notice in blue, and on
  that mount's tab "Parked at …" is edged in blue, in the Day and Dark themes. No pop-up message comes for it.
  *Passed on the simulator, 2026-12-29.*
- [x] **A narrow window counts what matters (new in 0.1.15).** On a mount's Setup page, under **Notices**, tick
  **Warning** and save: it starts unticked, and without it the mount's own pages count no warnings. With a critical
  notice, an error and a warning unread, open that mount's hand control in its own window: the notice button counts
  the critical notices and errors only, and does not cover the mount's name. Make the window about twice as wide: the
  warnings are counted too. Put the tick back as it was.
  *Passed on the simulator, 2026-12-29.*
- [x] **The Developer card (after 0.1.15).** At the bottom of Server Settings, in **Developer**, tick **Show developer
  options**: the card shows **Make test notices**, a box for a support folder and **Simulate all mounts**. Tick that:
  the card says to restart the server, and the tray's **Support** menu has **Use my own data** and no other developer
  entry. Exit from the tray and start again: a banner says all mounts are simulated. Press **Use my own data** on the
  card and restart: the banner is gone. Type a folder that is not there and press **Use support data**: it is refused
  in words. Make a support package, unzip it, copy the path of its `LatestSettings` folder (**Copy as path**), paste it
  in the box, press **Use support data** and restart: the banner names that folder. This time go back with **Use my own
  data** in the tray's **Support** menu: it asks to restart now, and after that the banner is gone. The folder is still
  listed under **Recent support folders**: press it there, and the card says it will be used after a restart. Press
  **Use my own data** on the card to undo that. The Settings page tour has a **Developer** step.
  *Passed on the simulator, 2026-12-29.*
- [x] **Pop-out's notice button.** With an unread critical or error notice, open a mount's page in the desktop window
  and press the "Open in its own window" icon on its hand control card. Press the notice button in that small window:
  the main window goes to Notices and the small window stays as it is. Then put the main window on a second mount's
  page with its notice levels unticked on its Setup tab, so that it shows no badge, and press the button again: the
  main window still goes to Notices. Put the ticks back as they were.
  *Passed on the simulator, 2026-12-29.*
- [x] **Cloud Busters, keys for the page.** With the game open, move the keyboard with Tab to something outside it
  (STOP ALL, the language menu, a help "?", an unread notice, a box to type in) and press Space, Enter, an arrow or a
  letter: the key goes to that and the game is put away, as a click there does. With the keyboard still on the game,
  Space fires and presses nothing behind it.
  *Passed on the simulator, 2026-12-29.*
- [x] **The moon's story, Unmute.** On a mount not connected, click five times on the moon, press Mute, wait ten
  seconds and press Unmute: the music is heard at once, not after a second and a half.
  *Passed on the simulator, 2026-12-29.*
- [x] **Both games on Back.** Open Cloud Busters and press the browser's Back: the game closes. The same for Comet
  Sweeper.
  *Passed on the simulator, 2026-12-29.*

**Two installers: settings kept by version (new in 0.1.14)**

The first four tests are one run, in this order. They need two installers built on the development computer from the
same code, numbered 0.1.14 and 0.1.15, unsigned and not released: add `-p:Version=0.1.15` to both `dotnet publish`
commands and `/DMyAppVersion=0.1.15` to `ISCC` (the same with 0.1.14). Start from an installed 0.1.13. *If the data
folder already has a `GSMounts-0.1.14` folder from an earlier try, the first start over the files of 0.1.13 can give one
warning, which is on the Notices page, and keep that set for good. Delete `BackupSettings` first for a clean test.*

- [x] **Upgrade from 0.1.13.** Install 0.1.14 over 0.1.13: the settings carry on. Save a setting:
  `C:\ProgramData\GreenSwampMounts\BackupSettings\GSMounts-0.1.14` is there, and the old dated folders in
  `Documents\GS.Mounts\BackupSettings` are gone.
  *Passed on the simulator, 2026-12-27: the folder was made and the old dated folders were gone.*
- [x] **A version new to the computer.** Change a setting that is easy to see, then install 0.1.15: the change carried
  on, and `GSMounts-0.1.15` appears beside `GSMounts-0.1.14`. Change the setting again. On a simulator slot, capture
  or import a PEC curve and build a small pointing model.
  *Passed on the simulator, 2026-12-27: the change carried on, no notice, and the folder of 0.1.15 was there.*
- [x] **Back to the version before.** Install 0.1.14 again: a notice says the settings of GS.Mounts 0.1.14 were
  restored and are now in use, and stays, through a restart too, until you close it or mark it read. It shows in the
  corner of every page on the computer, a mount's own pages too, and on the Notices page. Look for it on the computer,
  not on the phone's hand control. The setting is what 0.1.14 had. The curve and the model made under 0.1.15 are not in
  use, and are in `GSMounts-0.1.15` with the rest of what 0.1.15 had. Check where the mount stands.
  *Passed on the simulator, 2026-12-27, with installers that still said "were put back": the notice showed, stayed
  through a restart and went once closed; the setting was that of 0.1.14; no curve and no syncs were listed. Where the
  mount stood was not looked at, and the hand control was not tried.*
- [x] **A version's folder deleted.** Install 0.1.15 again: a notice says the settings of GS.Mounts 0.1.15 were restored
  and are now in use, and its setting, the curve and the model are back. Stop it, delete `GSMounts-0.1.15` and start
  it: the notice says the settings of GS.Mounts 0.1.14 were restored and are now in use (they were brought forward to
  0.1.15). The setting is what 0.1.14 had, and the curve and the model are not in use. `GSMounts-0.1.15\Earlier\1` holds
  what 0.1.15 had, the curve and the model too, and is kept however many sets come after it.
  *Passed on the simulator, 2026-12-27: both notices showed, the curve and the points came back with 0.1.15, and
  after the folder was deleted the setting was that of 0.1.14 and `Earlier\1` held the files. Not tried: that
  `Earlier\1` is still there after six or seven more saves.*
- [x] **Export of a pointing model.** Press Export on the pointing model card once in a browser and once in the desktop
  window: the file is saved as before. *Passed on the simulator, 2026-12-27, in the desktop window and in a
  browser.*

## 2. At the desk, with PHD2 and the simulator

- [ ] **Drift alignment against PHD2's simulator.** With the Simulator as PHD2's mount and its camera simulator's
  polar error set to 10′, azimuth should read about 10′.
- [ ] **PHD2 closed while adjusting (new in 0.1.12).** With a measurement finished and the card showing its result,
  close PHD2 and press **Measure again**: the card shows the connection to PHD2 as lost and waits, where it used to
  end with "PHD2 refused a request". Start PHD2 again and connect its equipment: the measurement begins by itself.

## 3. On the N100: the load test

Simulators only. It slews, pulses and moves axes without pause, so `GS_LOAD_REAL_SLOT6` is to stay unset. It needs
the repository and the .NET SDK on the N100.

- [ ] **Six mounts for a minute.** In PowerShell, from the top of the repository:

  ```powershell
  $env:GS_LOAD_TEST = '1'
  dotnet test tests/GS.Mounts.LocalServer.Tests --filter "FullyQualifiedName~SixMountLoadTests"
  ```

  It passes if every link is healthy at the end. `GS_LOAD_SECONDS` sets how long it runs, 60 by default. The figures
  go to `out\load`: send that folder.
- [ ] **The same, with the actions called ten times a second.** Set `$env:GS_LOAD_ACTIONS = '1'` as well and run it
  again: the pulse figures should be much as they were without it. Send that folder too.

## 4. With a phone

A simulator slot will do, unless the test names the mount.

**Stop and the limits**

- [x] Hold a direction, then tap **Stop** with another finger: it stops at once. With tracking on it then asks about
  tracking; with tracking off it does not. *Passed on mount 6, 2026-12-23.*
- [x] Hold a direction into an east or west limit until the button greys, then lift: the mount is stopped.
  *Passed on mount 6, 2026-12-23: stopped 0.15° past the hour-angle limit, tracking switched off.*
- [ ] On the Actions, Gauges and Settings pages, touch **Stop**: the mount stops as the finger goes down, not as it
  lifts.
- [ ] **The View menu from every page (fixed in 0.1.13).** From each of the hand control, Actions, Gauges and
  Settings pages, open the View menu and choose each of the other pages, the 3D model and the pole-star clock: each
  opens. *In 0.1.12, Gauges and Settings chosen from the Actions page went to the hand control: found by the owner
  on a phone, 2026-12-25.*
- [ ] On the main page, open the park position list, then a question, then the offer to turn tracking on: a Stop
  button stays on top of each.
- [ ] With the site south of the equator, hold a direction into an hour angle limit: the button that would go further
  is the one greyed, and the way back still works.

**Losing the connection**

- [ ] Turn the phone's Wi-Fi off while holding a direction: the mount stops and a red banner shows within a few
  seconds, on the hand control and on the Actions page.
  *Not run, 2026-12-23: reaching for the Wi-Fi switch lifts the finger first, which stops the mount for that reason.
  The Wi-Fi has to go away without the phone being touched, such as by unplugging the router.*
- [ ] Let the Wi-Fi drop for a few seconds and come back: the "Disconnected" banner shows, also above the park
  position list or a question, and clears by itself without the page being loaded again.
- [ ] With network access on, change the PIN on the computer: the phone goes back to the keypad.

## 5. At the mount, by day

No sky is needed. Keep a hand near the power switch for anything that parks or moves the mount.

**Health colours**

- [ ] Pull the USB cable while tracking, leave it out for a full minute, put it back and connect: the dot goes Red,
  and stays Red until the critical notice is marked read, then turns green about 30 seconds later. If a message about
  the fault stands at the foot of the mount's page, closing it with its X marks its notice read: it is then under
  **Read** on the Notices page (new in 0.1.15). Then read Axis 1 on the mount's page: it shows whether the mount went on
  tracking while the cable was out (about 0.25° further) or not.
  *Run in part on mount 6, 2026-12-23, out about 20 seconds: Red, then green once read. It came back reading exactly
  home, where about 0.14° of tracking was expected, so whether the mount kept tracking is not known. Amber after a
  recovery was not seen: a cable pulled by hand is out too long for the line to be recovered.*

**Client watchdog**

- [ ] Start a move from NINA and end NINA in Task Manager: the axis stops within a couple of seconds.
- [ ] Start a move from NINA and suspend its process: the axis stops at the timeout.
- [x] Set the gone time to 5 minutes and the warning to 2. With the mount tracking, end NINA in Task Manager: a
  warning about 3 minutes later, a park at about 5. A program that is still running and asking for the position counts
  as present however idle it is, so leaving it connected never parks the mount.
  *Passed on mount 6, 2026-12-23, with Cartes du Ciel: told at once that it had exited and left the mount tracking,
  warned 3 minutes after its last call, parked 2 minutes later.*
- [x] The same, but press **Keep going** when warned: no park then, and the wait starts again.
  *Passed on mount 6, 2026-12-23: no park, and the next warning came 3 minutes later.*
- [x] While the watchdog is parking, press **Stop**: the mount stops, the notice says the park was stopped, and there
  is no "could not park".
  *Passed on mount 6, 2026-12-23: stopped 3 seconds into the park, said so, and no "could not park".*
- [ ] During the gone-time test, watch the bar under the mount's name: an amber shield says the watchdog is armed,
  then counts down in red, then says what it did and how long ago. The mount's health turns amber until the alert is
  read.
- [ ] With phone alerts on and the mount tracking, end NINA in Task Manager while another program stays connected: a
  warning reaches the phone.
- [ ] With only the phone's hand control open, leave the mount tracking: a countdown and **Keep going** appear on the
  phone before it parks.
- [ ] With a large rate offset set, so that the mount tracks well off the sidereal rate, start a move from NINA and
  end NINA in Task Manager: the axis stops and the mount goes on tracking. There is no notice that the mount "has not
  confirmed that it stopped".

Closing NINA normally stops the mount without parking it. That is intended (decided Dec 23).
*Cartes du Ciel, on mount 6, 2026-12-23: closed the usual way it disconnects first, so no "exited" notice. With a web
page also connected the mount stayed connected and tracking, and the watchdog stayed armed.*

For any of these that goes wrong, the lines of the session log starting `Watchdog:` say when it armed, what held it
off, what it warned and did, and why.

**Parked, and the site**

- [ ] Park, close the server, switch the mount off and on, start and connect: it is taken to be at the park position,
  and a go to lands where it should.
  *Run in part on mount 6, 2026-12-23, parked at home: it came back as parked, and after Unpark, a move and Park it
  returned to the same place. No go to was tried. A power-up also assumes home, so run this again parked away from
  home.*
- [ ] While parked, change the mount's COM port in Setup: an alert says it is no longer marked parked.
- [ ] With the mount parked, save a site on the other side of the equator and connect: the mount is taken to stand
  where it was parked, not in the mirror image of it. Unpark: the park and home positions are turned then.
- [ ] On a fork mount with a park position at home, move the site to another latitude: the park position is still at
  home, and a parked fork is taken to stand where it was parked.
  *Known and left: a fork whose site crossed the equator before 0.1.8 has no latitude recorded and is still guessed
  at.*

**Imports**

Do these with the clutches loose enough to stop the mount by hand, or be ready at the power switch.

- [ ] Import from GSServer on the real mount's slot and read the preview before applying: latitude, park positions and
  the selected park position.
- [ ] Apply, then park at each imported position in turn: the mount points where GS Server parked it.
- [ ] With "Park at horizon" on in GS Server, the imported horizon limit parks there and does not just stop.
- [ ] Copy Park from the simulator (or another mount) onto the real mount, then park at each imported position with a
  hand on Stop: each must be where its name says, with no cable or pier strike.

**PEC and PPEC**

- [ ] With the mount's PPEC on, **Start playback** is refused, and the other way round.
- [ ] A PEC curve that is out of step says why (new in 0.1.11). Connect with the mount not parked and a saved curve
  chosen: the note under the curve on the PEC tab begins "The mount was not parked when it connected." If the mount
  has a hand control of its own, connect parked with a curve that is in step and slew fast from that hand control:
  playback stops, and the note says the mount's step count jumped during this connection.
- [ ] The reason is still given at the next connection (new in 0.1.12). After the test above, park, disconnect and
  connect again: the note now says "during an earlier connection" (or "when an earlier connection was made").

## 6. At the mount, under the sky

**Points: a sync run**

- [ ] Take the run and have the log read:
  1. Check that NINA, or whatever you sync from, sends the same kind of coordinates as the mount's setting
     (Topocentric). A mismatch shows a false polar error of about 9′. The card catches it only when the syncs are
     spread over time.
  2. Press **New sync series**.
  3. Take 12 syncs: both sides of the pier, at least 4 hours of sky, at least 40° of declination, with one within 20°
     of the celestial equator.
  4. After the first 4 or more, ask Claude to read the session log. Each `measurement` line should show `coast=` of a
     few arcseconds, and the RA error should no longer grow by about 5″ a sync.
- [ ] **The direction to move.** When the card says which way to move the polar axis, turn that way, press **Pole
  adjusted** and sync again. The polar error should be smaller. The east–west figure is measured on the sky, so at 28°
  latitude the adjuster has to turn about 14% more than the figure.

**PEC, with PHD2 guiding**

- [ ] Untick **Reverse PHD2's right ascension** if it is ticked, and capture a new curve. With it playing, the RA
  error should get smaller, not larger. *The direction has not been checked on a mount.*
- [ ] Change gain while playing, then **Reset to defaults**: the RA error follows both.
- [ ] **Resync curve** keeps the curve as it was, named "… before resync", and playing that one is worse.

**Drift alignment, with PHD2**

- [ ] Azimuth: turn an adjuster one way and **Measure again**; the card should say which way to go. Turn well past,
  and it should say you have gone past.
- [ ] After a turn that throws the star out of PHD2's box, **Measure again** should find a new one.
- [ ] **Stop** mid-measurement: PHD2's Dec guide mode is back as it was.
- [ ] Altitude: note the refraction figure the card gives, and compare with a drift run or plate solve from another
  program.
- [ ] Watch each stage as its slew ends: the stage should go on to measure. It should not end saying the mount has
  moved. *The card takes where the mount is when the slew ends; a position that lagged the end of the slew by over 1°
  would end the stage wrongly.*

**After any night with guiding**

- [ ] Send the session log. Its `Summary` lines should have the pulse figures and it should have `Health|` lines:
  neither has been seen in a log from a connected mount.

## Not in this list

`OPEN-ITEMS.md` names other things that have never been seen on a screen or a mount, each under its own heading: the
Overview and menu connection marks, the phone's Actions, Settings and Gauges pages against a real mount, the table
headed "Not verified", and the Sky-Watcher driver under the night sky (`SKYWATCHER-REAL-MOUNT-TESTS.md`).
