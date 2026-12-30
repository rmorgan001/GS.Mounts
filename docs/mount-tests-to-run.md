# Tests to run by hand

Saved 2026-12-22. Made into one checklist on 2026-12-25, for release 0.1.9, from this file and from the list "To see
on screen or on a mount" that was in `OPEN-ITEMS.md`. Kept up to date as changes are made. The automatic tests cannot
cover any of these.

- `[x]` is passed, with the date and the mount. `[ ]` is not run, or run only in part: the note under it says which.
- The sections are in the order of what you need to hand: a browser, PHD2, the N100, a phone, the mount by day, the
  mount under the sky.
- If one goes wrong, send the mount's session log for that day, and say which test.

On 2026-12-30: 98 tests, 26 passed, 2 run in part, 70 not run. Test with release 0.1.15 or later; those marked
"after 0.1.15" need the release that follows it.

## 1. At the desk: the browser and the desktop window

No mount is needed. A simulator slot will do.

- [x] **Phone access says what is missing (new in 0.1.13).** With network access never switched on, open a mount's
  Setup page and tick **Phone access**: a pop-up says network access is off; OK closes it and the tick stays. In
  Server Settings tick **Network access**, set a PIN and save, and do not restart. Untick and tick **Phone access**
  again: the pop-up now says to restart the server. Restart it and tick once more: no pop-up, and the code for the
  phone shows under the box. The help has a new section, "Phones and tablets", and the tour "How to use the phone"
  begins at network access and the restart.
- [x] **A message closed stays closed (new in 0.1.13).** With a message showing at the foot of a mount's page, such as
  the one saying a program changed the mount's site, close it with its X, go to another page and come back: it is not
  there. Open a second window: there it shows. 
- [x] **Closing a notice marks it read (new in 0.1.15).** In Server Settings tick **Show developer options** and press
  **Make test notices**: a critical notice and an error show in the corner of the page (a warning too, if warnings
  are shown as pop-up messages), and a message at the foot of the page. Close the critical one and the message at
  the foot with their X. On the Notices page, Server tab, both are under **Read** and neither is under **Unread**.
  The error, which goes by itself after 15 seconds, and the warning are still under **Unread**.
- [x] **Mark notices as Read, unticked (new in 0.1.15).** In Server Settings untick **Mark notices as Read** and save.
  Press **Make test notices** again and close the critical one and the message at the foot: on the Notices page all
  four of the new ones are under **Unread**. Tick it again and save.
- [x] **Unread and Read lists (new in 0.1.15).** On the Notices page, Server tab, with some test notices unread: the
  buttons say **Unread (N)** and **Read (N)**. Click a notice under **Unread**: it goes from that list at once, the
  first number falls by one, the second rises by one, and the notice is under **Read**. Press **Mark all read**: the
  button says **Unread (0)** and its list is empty. Under **Read**, type a word in the search box, choose a severity
  and change the order: the list and both numbers follow, as they do under **Unread**. Press **Remove read**: the
  test notices under **Read** are gone.
- [x] **Many messages at the foot of a page (new in 0.1.15).** In Server Settings press **Make test notices** eight
  times, closing nothing: eight messages stand at the foot of the page, in a strip that scrolls, beside the three
  pop-up messages in the corner. Nothing of the page shows through between the messages, or between them and the
  pop-up messages, also while the page is scrolled behind them. Each of them has the colour of its notice on the
  Notices page, yellow in the Day and Dark themes.
- [x] **A colour for each level (new in 0.1.15).** In the Dark theme press **Make test notices**: the top of the page
  counts the critical notice in red, the error in orange and the warning in yellow, each on its own; the pop-up
  messages and the rows on the Notices page are edged the same, and the message at the foot of the page is yellow.
  The tray icon's mark is red; read the critical notice and it is orange. Look again in the Day theme. In Night
  everything stays red.
- [x] **An information notice is blue (new in 0.1.15).** On a connected simulator mount press **Park** (unpark it first
  if it is parked). When it is parked, open the Notices page: the top of the page counts its notice in blue, and on
  that mount's tab "Parked at …" is edged in blue, in the Day and Dark themes. No pop-up message comes for it.
- [x] **A narrow window counts what matters (new in 0.1.15).** On a mount's Setup page, under **Notices**, tick
  **Warning** and save: it starts unticked, and without it the mount's own pages count no warnings. With a critical
  notice, an error and a warning unread, open that mount's hand control in its own window: the notice button counts
  the critical notices and errors only, and does not cover the mount's name. Make the window about twice as wide: the
  warnings are counted too. Put the tick back as it was.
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
- [ ] **Menu Items (after 0.1.15).** Open two windows, a browser and the desktop window. In Server Settings, under
  **Menu Items**, untick **Logs** and **GS Mount 3** and press **Save settings**. Both go from the menu in both
  windows without a reload, with the menu folded and open. Type `/logs` after the address in the browser: the page
  opens. Tick them again and save: both are back in both windows.
- [ ] **A hidden mount that is connected (after 0.1.15).** Under **Menu Items** untick a simulator mount and save. Open
  a second window and leave it on another page. Connect the mount from its page, which its name on the Overview page
  opens: it comes into the menu of both windows within a few seconds, without a reload. **STOP ALL MOUNTS** stops it
  while it moves. Disconnect it: it goes from both menus within a few seconds, and its row on the Overview page stays.
  Tick it again and save.
- [ ] **Tours with items hidden (after 0.1.15).** Under **Menu Items** untick **Logs** and save. Start the tour of the
  Logs page from the **Tour** button: it still opens the page and runs to its end. Tick it again and save.
- [ ] **The Menu Items card on a narrow page (after 0.1.15).** Open Server Settings in a browser window made as narrow
  as a phone, then in a wide one with the left menu folded. In both, the card's twelve boxes and their words are whole,
  nothing overlaps, and the **?** opens its note where it can be read. Do it in French too, which has the longest words.
- [ ] **The help and the menu's tour (after 0.1.15).** In the help, "Server settings and logs" has **Menu Items**,
  "Finding your way" lists the menu's entries as they are in the menu, and "Setup wizard" says what to do when Overview
  is not in the menu. In the desktop window untick **Overview** and save. The tour of the window still runs, and its
  step on the menu is true of what you see. As the help says, the window has no address line and nothing in it but the
  setup wizard's **Cancel** leads to the Overview page; tick **Overview** again and save, and its menu entry opens it.
  If you read German, French, Italian or Chinese, look at one of them too.
- [x] **Pop-out's notice button.** In the desktop window, open a mount in a pop-out window and press its notice
  button: the main window goes to Notices, also when the main window shows no badge of its own.
- [x] **Cloud Busters, keys for the page.** With the game open, move the keyboard with Tab to something outside it
  (STOP ALL, the language menu, a help "?", an unread notice, a box to type in) and press Space, Enter, an arrow or a
  letter: the key goes to that and the game is put away, as a click there does. With the keyboard still on the game,
  Space fires and presses nothing behind it.
  *Tried in Node with stand-ins for the browser's objects; never tried in a browser.*
- [x] **The moon's story, Unmute.** On a mount not connected, click five times on the moon, press Mute, wait ten
  seconds and press Unmute: the music is heard at once, not after a second and a half.
  *Tried in Node with stand-ins for the browser's objects; never heard in a browser.*
- [x] **Both games on Back.** Open Cloud Busters and press the browser's Back: the game closes. The same for Comet
  Sweeper.
- [ ] **A limit parks the mount where it already stands (after 0.1.15).** On a simulator slot with a German mount and
  tracking off, on the Setup page untick **Limits On**, see that **Meridian tracking limit** is 0° (or move the mount
  that much further) and press **Save settings**. Move the mount by hand past the west limit with the counterweight up,
  well above the horizon. On the Setup page, under **Park**, press **Add**, name it Here, press **Use current
  position**, then **Save**; leave **Park position** at **Default**. Tick **Limits On**, set **At the meridian limit**
  to **Park** and **Park at** to Here, press **Save settings** and turn tracking on. The mount parks at once, a notice
  says “The west hour angle limit was reached; parking at Here”, and **Park position** now reads Here while the mount
  shows as parked. On a mount that keeps its position (not a simulator, which always starts at home and unparked):
  restart the server and connect; it is still parked, **Park position** is Here, and the axis angles are as they were.
- [ ] **Default on the Setup page** (after 0.1.15). Connect a simulator mount and open its Setup page. Set both limits
  to **Park** and the watchdog's **Then** to **Park the mount**. Default is first in the Park card's list. In the
  limits' **Park at** lists it comes right after "Choose a position", and in the watchdog's right after "The selected
  park position". Each shows its degrees, and Default's row has no Edit or Delete. Choose Default in both limits' lists.
  Add a position called Roof with angles unlike where the mount stands, choose it in the Park card and press **Save
  settings**. Then choose Default in the Park card without pressing **Save settings**, and press **Set park here**:
  Default1 appears and is chosen, and Roof has the angles it had.
- [ ] **Default cannot be replaced** (after 0.1.15). On a simulator mount's Setup page, press **Add** in the Park card,
  type the name "default" and 10 and 20 for the two axes, and press **Save**. It is refused with "Default is the name of
  the built-in park position: choose another name". Press **Cancel**: the list is as it was.
- [ ] **Default through a change of mount type** (after 0.1.15). On a simulator mount's Setup page, disconnected, set a
  limit to **Park** and the watchdog to **Park the mount**, choose Default in the list of each, and press **Save
  settings**. Choose another mount type, and answer **Change the type** if it asks: both still say Default, with the new
  type's degrees, before and after **Save settings**.
- [ ] **Default on the mount's page** (after 0.1.15). Use a simulator set to German equatorial, with one saved park
  position well away from 90° / 90°, and connect. The list beside **Park** has "Default (90° / 90°)" first. Choose the
  saved position and press **Park** (answer the question if one is asked): the mount goes there. **Unpark**, choose
  Default and press **Park**: the mount moves to 90° / 90°. **Unpark** and press **ReSync**: "Sync to park position:
  Default" is right after "Sync to Home position", with X 90° and Y 90°. Press **Cancel**. Change the pages' language to
  Deutsch: the list and the ReSync dialog (**Neu abgleichen**) still say "Default".
- [ ] **Watchdog with only Default** (after 0.1.15). On a simulator mount's Setup page, set any limit that parks to
  another action and press **Save settings**. Look at the saved park positions and delete any that are listed. Set the
  watchdog's **Then** to **Park the mount**. With "The selected park position" chosen, the card says "No park position
  is saved, so tracking is stopped instead. To have the mount parked, choose Default here or save a position." Choose
  Default: that note goes.
- [ ] **The setup wizard offers Default** (after 0.1.15). Run the wizard on a mount that is not set up, as a simulator
  and a German equatorial. In step 3 the "Park position" list has "Default (90° / 90°)" first, and "Park at home" is
  chosen. Choose Default, tick "My mount is in this position" and go on. In step 4 set "At the horizon limit" to "Park":
  a list "Park at" shows, with Home chosen and Default first. Choose Default. The summary reads "Park position: Default"
  and "At the horizon limit: Park: Default". Press **Finish**. The mount's Setup page shows Default as the park position
  and for the horizon limit, and Home among the saved positions.
- [ ] **The setup wizard leaves a mount at Default alone** (after 0.1.15). On a simulator mount with a saved position,
  choose Default on the Setup page and press **Save settings**. Disconnect the mount: the wizard refuses a connected
  one. Go through the wizard, change nothing but the tick "My mount is in this position", and press **Finish**: the
  Setup page still has Default chosen and the saved position is still there. Start the wizard again, choose another
  "Alignment" in step 1 and go on to step 3: Default is chosen there too. Press **Cancel** and then **Discard**:
  finishing with another alignment would delete the saved positions.
- [ ] **An old position called Default, on the simulator** (after 0.1.15; begin before the update). In 0.1.15, on the
  Setup page of a simulator set to German equatorial, press **Add** in the Park card and save a position called
  Default with angles unlike 90 / 90. The card's **Park position** list now has two entries called Default: choose the
  **second**, which is yours. Set **At the horizon limit** to **Park**, choose Default in its **Park at** list, which
  has only yours, and press **Save settings**. Close the server, update and start it: the position is Default1 at the
  same angles, chosen, and the horizon limit parks at Default1. The Notices page, on the **Server** tab, says once
  "The saved park position Default of GS Mount 1 is now called Default1: Default is the name of the built-in park
  position. Its angles are unchanged" (with your mount's number). Restart: there is no second notice.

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

- [x] **Drift alignment against PHD2's simulator.** PHD2's simulator has no polar error setting, so its Dec drift
  stands in for one. In PHD2 choose the camera Simulator, the mount On-camera and the GS Mount as aux mount; fill in
  the focal length and the pixel size; turn on the server (Tools, Enable Server). In the camera simulator's settings
  set Stars 1 and Dec drift 2.62. In PHD2's settings set Minimum star HFD 1.0. Calibrate near Dec 0. On the card press
  **Start azimuth**, then **Slew**, and let it measure: azimuth should read 8′ to 12′.
  *Passed on the simulator, 2026-12-29: it read 19.3′ at Dec drift 5 (19.05′ expected) and 10.1′ at 2.62 (9.98′
  expected).*
- [x] **PHD2 closed while adjusting (new in 0.1.12).** With a measurement finished and the card showing its result,
  close PHD2: **Measure again** dims while PHD2 is gone, and the card says "The connection to PHD2 was lost. If PHD2
  was closed, start it and connect its camera and mount. The stage goes on by itself when PHD2 is back." Start PHD2
  and connect its equipment: when PHD2 is guiding again the button comes back. Press it: the card measures. Then close
  PHD2 during a measurement, start it again and connect its equipment: the measurement starts over by itself when PHD2
  is back.
  *Passed on the simulator, 2026-12-29.*

The tests below use the setup of the first one. If PHD2 will not let you change Dec drift while it guides, press Stop
in PHD2 first. Put Dec drift back to 2.62 after each test that changes it.

- [ ] **The message bar says what to do next, and names the knob (after 0.1.15).** With no stage run, the bar under
  **Azimuth** and **Altitude** is yellow with an arrow and says "Press Start azimuth to begin", and **Start azimuth**
  has a heavy edge and a small arrow head. Press it: "Press Slew if nothing is in the way", and **Slew** is marked.
  Press that: the bar is blue with an hourglass, no button is marked, and it says in turn "Slewing to the star", "PHD2
  is taking a new picture and finding a star", "PHD2 is settling on the star" and "Measuring the drift". With the
  result it is yellow, **Measure again** is marked, and it says "Turn the azimuth knob a little, either way, then
  measure again". Set Dec drift to 1.3, which stands in for turning the knob, and press **Measure again**: about 5′,
  and "keep turning the azimuth knob this way". Set it to 3.5 and measure again: about 13′, and "turn the azimuth knob
  the other way". In the altitude stage it is the altitude knob. Look once in the Night theme: all is red, and the
  icon and the words still tell the kinds apart.
- [ ] **Guiding stopped in PHD2 (after 0.1.15).** Start azimuth and slew, and while the bar says "PHD2 is settling on
  the star" press Stop in PHD2: the bar is red with a cross and says "Azimuth: the stage has stopped" and "Guiding was
  stopped in PHD2. Press Start azimuth to try again." No other star is tried. In the altitude stage it names **Start
  altitude**. Run azimuth again and press Stop in PHD2 during the measurement: now the bar is orange, with "Paused:
  nothing will move" and "Guiding was stopped in PHD2. Start it again to carry on." Start guiding in PHD2: the
  measurement starts again from the beginning.
- [ ] **A star that will not settle is given three tries (after 0.1.15).** On the back of the card set **Settle:
  within (px)** to 0.1 and **Settle: timeout (s)** to 15, and save. Start azimuth and slew. When the time is up the
  bar says "Finding a star again" and "PHD2 has not settled on a star yet. This is try 2 of 3.", and then the same
  with try 3 of 3. After that it is red: "PHD2 tried 3 times and could not hold a star steady. Focus the guide camera
  or lengthen the exposure in PHD2, then press Start azimuth to try again." Under it, in small print, is PHD2's own
  reason. Start once more and press **Stop** during the second try: the stage ends at once. Put both settings back
  (1.5 and 60).
- [ ] **The star is found in a picture from after the slew (after 0.1.15).** Set PHD2's exposure to 10 s and leave it
  looping. Start azimuth and slew: the bar says "PHD2 is taking a new picture and finding a star" for about two
  exposures before PHD2 settles. In the mount's session log, "the picture came after" stands between the end of the
  slew and "to PHD2: find_star". Press **Stop**, start again, and press Stop in PHD2 as soon as the bar says that it
  is taking a new picture: within a minute the bar is red and says "PHD2 took no new picture. Check that its camera is
  connected, and do not press Stop in PHD2 while a star is being looked for. Then press Start azimuth to try again."
  If the stage goes on instead, look in the mount's session log for "PHD2 refused to loop": PHD2 was then still ending
  its own stop, and the stage asked it once more after the wait, as it is meant to; press Stop in PHD2 again during
  the second wait to see the red message.
  Put the exposure back.
- [ ] **As near as can be measured (after 0.1.15).** Set Dec drift to 0 and run azimuth: "Azimuth is done", and "Press
  Start altitude next." If it is not done at once the figure is noisy: press **Measure again**. Run altitude, with
  **Altitude target height (°)** at 20 and no horizon profile: the bar says "As near as this can measure: press Stop
  or Measure again", with neither button marked and no way to turn (if the refraction figure is under 2′ the stage
  says Done instead). Press **Stop**: the box says "As near as can be measured", and the bar is green with "Azimuth
  and altitude are done" and "Turning the altitude knob can move azimuth a little. Press Start azimuth once more to
  check it." Run altitude to the same place again, and this time slew the mount away instead of pressing **Stop**: the
  box says the same, with no red message.
- [ ] **A stage leaves PHD2's calibration alone (after 0.1.15).** Make PHD2 calibrate again (if it is guiding, press
  Stop in PHD2, loop and choose a star first; then hold Shift and click Guide), and while it does press **Start
  azimuth**: the bar is red and says "PHD2 is not calibrated yet, and GS.Mounts never asks it to calibrate. Calibrate
  it in PHD2, or let it finish, then press Start azimuth to try again." PHD2 finishes. Calibrate again the same way at
  three more moments: when the card asks about the slew, then press **Slew** (the same words, and the mount does not
  move); with a result showing, then press **Measure again** (the same words); with a result showing, then press
  **Stop** (the stage ends). Each time PHD2 finishes its calibration. Calibrate once more at the end, with no stage
  running: PHD2's Dec guiding was off for the last two.
- [ ] **PHD2 back without a calibration (after 0.1.15).** Run azimuth to a result. In PHD2 press Stop, clear its
  calibration (Tools, Modify Calibration, Clear Mount Calibration), close it, start it and connect its equipment. The
  bar is orange, "Paused: nothing will move", and once PHD2 is back it says "PHD2 is back, but it is not calibrated
  yet. Calibrate it in PHD2 with the mount left where it points: slewing it ends the stage. The stage goes on by
  itself when PHD2 is calibrated." PHD2 does not loop or guide by itself, and its Dec guide mode is your own, not Off.
  Calibrate it: when PHD2 is guiding, **Measure again** can be pressed.
- [ ] **Park during a stage's slew (after 0.1.15).** Have **Park** at hand on the mount's page in a second window, and
  the mount well away from the star, so that the slew takes a while. Press **Start azimuth**, then **Slew**, and while
  the bar says "Slewing to the star" press **Park**: the mount goes on to its park position and is parked. The bar is
  red and says "Azimuth: the stage has stopped" and "The mount slewed, flipped, moved or stopped tracking, so the
  measurement was ended. Check that it is tracking and that nothing else moves it, then press Start azimuth to try
  again." Before, the mount stopped, was not parked and went on tracking.
- [ ] **PHD2 already looping at Measure again (after 0.1.15).** Run azimuth to a result. In PHD2 press Stop and then
  Loop, and press **Measure again**: the bar says "PHD2 is taking a new picture and finding a star", "PHD2 is settling
  on the star" and "Measuring the drift", and a new result comes. It has gone wrong if the bar is red and says
  "Azimuth: the stage has stopped" with either "PHD2 could not do what it was asked: …", where PHD2's own words may
  be that it could not start looping, or "PHD2 took no new picture. …". Do it once more with only Stop pressed in
  PHD2, not Loop: it measures again too.
- [ ] **The session log tells a stage's story (after 0.1.15).** After the tests above open the mount's session log for
  the day. Each stage has its settings, each phase, the slew with where the mount was before and after, what PHD2 was
  asked and answered ("to PHD2:", "PHD2 answered"), a line about every 10 seconds of a measurement, and why the stage
  ended. It does not name the computer PHD2 is on.

## 3. On the N100: the load test

Simulators only. It slews, pulses and moves axes without pause, so `GS_LOAD_REAL_SLOT6` is to stay unset. It needs
the repository and the .NET SDK on the N100.

- [ ] **Six mounts for a minute.** In PowerShell, from the top of the repository:

  ```powershell
  $env:GS_LOAD_TEST = '1'
  dotnet test tests/GS.Mounts.LocalServer.Tests --filter "FullyQualifiedName~SixMountLoadTests"
  ```
  note: "Run on a laptop held to 4 processors, 2026-12-29: no timeouts, about 13% processor use."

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
- [ ] **The notice names the side (after 0.1.15).** Hold a direction into the east limit and read the notice on the
  Notices page, then do the same into the west. They say “The east hour angle limit was passed; the mount was stopped”
  and “The west hour angle limit was passed; the mount was stopped”: the side whose Flip Angle on the Setup page was
  passed. Read each as it comes: while the first is unread, the second takes its place, with a count of 2.
- [ ] **The log tells of a limit (after 0.1.15).** After that, the session log has two `Limit:` lines for each stop,
  with Asked `Phone` in the first of the two.

**Losing the connection**

- [ ] Turn the phone's Wi-Fi off while holding a direction: the mount stops and a red banner shows within a few
  seconds, on the hand control and on the Actions page.
  *Not run, 2026-12-23: reaching for the Wi-Fi switch lifts the finger first, which stops the mount for that reason.
  The Wi-Fi has to go away without the phone being touched, such as by unplugging the router.*
- [ ] Let the Wi-Fi drop for a few seconds and come back: the "Disconnected" banner shows, also above the park
  position list or a question, and clears by itself without the page being loaded again.
- [ ] With network access on, change the PIN on the computer: the phone goes back to the keypad.

**Park positions**

- [ ] **Default on the phone** (after 0.1.15). First set up phone access: network access and the PIN in Server Settings,
  a restart, and the mount's **Phone access** box. Use a simulator with one saved park position, chosen and well away
  from Default, and connect it on the phone. Move the mount well away first: a German simulator starts at Default's
  angles. On the phone's hand control, tap **Park**: "Default" is first in the list, with its degrees, and the saved
  position is marked. Pick Default: under **Park** the button says "Default · Hold to park". Hold **Park** for a second:
  it asks "Park the mount at Default?". Answer **Park**: the button says "Parking to Default…" and the mount parks
  there. **Unpark**, delete the saved position on the Setup page at the desk (set a limit that parks at it to another
  action first) and tap **Park** again: the list has only Default, and says "More park positions can be added on the
  full pages."
- [ ] **Set park here while only the phone has the mount** (after 0.1.15). With phone access set up as in the test
  above. On a simulator mount's Setup page at the desk, save a position called Roof (or use the one there) with angles
  unlike where the mount stands, choose it and press **Save settings**. Then disconnect at the desk and connect the
  mount from the phone only. On the Setup page at the desk choose Default without pressing **Save settings**, and
  press **Set park here**: the page refuses with "The mount is not connected", no new position appears, and Roof has
  the angles it had.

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
- [ ] **The watchdog parks at Default** (after 0.1.15). Keep a hand on the power switch. Before anything else, press
  **Export settings** on the mount's Setup page, and note how the watchdog is set. On that page tick **Watch the
  clients of this mount**, set **Then** to **Park the mount** and pick **Default** in the list under it, with the gone
  time at 5 minutes and the warning at 2, and press **Save settings**. Connect NINA, point the mount well away from
  its home, leave it tracking and end NINA in Task Manager: the warning says the mount will park, and at about 5
  minutes it parks at Default. The Notices page, on the mount's own tab (such as **Mount 1**), says "Parked at
  Default". For the second half, set any limit that parks at a saved position to park at Default, pick **The selected
  park position** for the watchdog and press **Save settings**. Delete the saved positions. Connect NINA again,
  unpark, start tracking and end NINA in Task Manager: the warning says the mount will stop tracking because no park
  position is saved, and the mount stops where it is. Afterwards put the positions, the choice and the limits back
  with **Import settings** (from a GS Mounts file, with Park and Limits ticked), and set the watchdog as you had it.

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
- [ ] **Default on the real mount** (after 0.1.15). With a hand on the power switch, choose Default in the list beside
  **Park** on the mount's page and press **Park**: a German equatorial mount goes to counterweights down, the
  telescope looking at the pole. The Notices page, on the mount's own tab (such as **Mount 1**), says "Parked at
  Default".
- [ ] **Set park here with Default chosen** (after 0.1.15). Connect and move the mount a little. On the mount's Setup
  page, choose Default and press **Set park here**: the list has a new position, Default1 (or the next free number),
  and it is chosen; Default is still there. With a hand on the power switch, press **Park** on the mount's page: the
  Notices page, on the mount's own tab (such as **Mount 1**), says "Parked at Default1" and, with voice on, it says
  "parked at Default1". Close the server, start it and connect: the mount is shown as parked, at the angles where it
  stands.
- [ ] **An old position called Default, on the real mount** (after 0.1.15; begin before the update). In 0.1.15 save a
  position called Default on the real mount, with angles unlike the built-in one's. In the **Park position** list of
  the Setup page's Park card choose the **second** Default, which is yours, and press **Save settings**. With a hand
  on the power switch, press **Park** on the mount's page, leaving the list beside it as it is. Close the server,
  update, start it and connect: Default1 is chosen, and the mount is still parked, at the angles where it stands.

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

- [ ] Azimuth: turn the azimuth knob one way and **Measure again**; the card should say which way to go. Turn well past,
  and it should say you have gone past.
  If PHD2 keeps losing a faint star, the card tries up to three times, says which try it is, and then gives PHD2's own
  reason in small print. Send the log if it happens.
- [ ] After a turn that throws the star out of PHD2's box, **Measure again** should find a new one.
- [ ] **Stop** mid-measurement: PHD2's Dec guide mode is back as it was.
- [ ] Altitude: note the refraction figure the card gives, and compare with a drift run or plate solve from another
  program.
- [ ] Watch each stage as its slew ends: the stage should go on to measure. It should not end saying the mount has
  moved. *The card takes where the mount is when the slew ends; a position that lagged the end of the slew by over 1°
  would end the stage wrongly.*
- [ ] **Altitude ends as near as can be measured (after 0.1.15).** Finish azimuth, then work altitude, with **Altitude
  target height (°)** at 20 and no horizon profile, down until the bar says "As near as this can measure: press Stop or
  Measure again" (if the refraction figure is under 2′ the stage says Done instead). Press **Stop**: the box says "As
  near as can be measured", and the card asks for one more azimuth run, not for altitude again.
- [ ] **No star (after 0.1.15).** Leave the cap on the guide camera and run azimuth: after several exposures the bar
  is red and says "PHD2 found no star. Check for a cap, cloud or dew, focus the guide camera or lengthen the exposure
  in PHD2, then press Start azimuth to try again." If PHD2 takes a hot pixel for a star, it ends as a star that would
  not settle instead. Take the cap off and press **Start azimuth**: the stage runs.

**After any night with guiding**

- [ ] Send the session log. Its `Summary` lines should have the pulse figures and it should have `Health|` lines:
  neither has been seen in a log from a connected mount.

## Not in this list

`OPEN-ITEMS.md` names other things that have never been seen on a screen or a mount, each under its own heading: the
Overview and menu connection marks, the phone's Actions, Settings and Gauges pages against a real mount, the table
headed "Not verified", and the Sky-Watcher driver under the night sky (`SKYWATCHER-REAL-MOUNT-TESTS.md`).
