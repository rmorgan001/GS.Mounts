# Tests to run by hand

Saved 2026-12-22. Made into one checklist on 2026-12-25, for release 0.1.9, from this file and from the list "To see
on screen or on a mount" that was in `OPEN-ITEMS.md`. Kept up to date as changes are made. The automatic tests cannot
cover any of these.

- A test that passes is taken out of the list; its notes stay in this file's history. `[ ]` is not run, or run only in
  part: the note under it says which.
- The sections are in the order of what you need to hand: a browser, PHD2, the N100, a phone, the mount by day, the
  mount under the sky.
- If one goes wrong, send the mount's session log for that day, and say which test.

On 2026-12-31: 31 tests left, 23 run in part and 8 not run. Test with release 0.1.17 or later. Tests that passed were
taken out on 2026-12-30 (26) and 2026-12-31 (76). So were two tests of updating from 0.1.15 with a park position of your
own called Default, which the automatic tests cover, and on 2026-12-30 six that repeated another test here or an
automatic one; three pairs were joined.

## What to do next (2026-12-31)

Release 0.1.19 holds the fixes for what was found in testing up to 0.1.18. The test marked "new after 0.1.17" is for the
support skill, and needs 0.1.19. The three marked "new in 0.1.20" need that release. These steps start with what could move a mount wrongly, not at the head of the list.

1. **Nothing to fix before the next tests.** Release 0.1.19 was installed on 2026-12-31 and the seven reports of that day were
   checked: see the table below. All seven are fixed; the last was seen on Mount 6 with its cable pulled.
2. **At the desk** (section 1): nearly done. These are open: the GoTo line typed
   on another computer, listening to the flips tour, a program of your own that uses the mount API, and the support skill in Claude.
   NINA tells the mount to change side for its flip, which works with every option tried (all but **Shortest move**).
3. **At the mount, by day** (section 5): the check that the telescope clears the pier passed on Mount 6 on
   2026-12-31, with flip angles of 15°. Next, with a hand on the power switch, the other entries there marked "new in
   0.1.16". `mount-day-plan.md` puts the 20 tests that Mount 6 can do by day in one order; 18 are done, 2 are left
   (PEC: one needs a mount with PPEC, one the mount's own hand control). The imports passed on Mount 6 on 2026-12-31 too. Its stage 4, the park tests, passed on Mount 6 on 2026-12-31 and left two things to ask about. After the
   site crossed the equator, **Unpark** turned the saved park position from 135°/60° to 45°/120° while the mount stood where it
   was, so **Park** would have swung it 90° and 60°; the notice says to check the positions first, and Park was not pressed. That is
   as designed: the positions are turned for a mount set up on that side of the equator, and this one had not been. And a
   deleted park position stays as **Park at** of the meridian limit (an empty box) when that limit is set to **Stop tracking**. It does
   nothing there, and **Park** cannot be saved with it.
   Both are in `note-park-position-findings.md`. Both are changed in 0.1.20: see the two tests of park positions in
   section 5.
4. **Under the sky** (section 6): `mount-night-plan.md`, beside the reports of 2026-12-31, puts the 16 tests in one order, over
   three nights. The most important are "How does my program flip?", then the two tests of a NINA flip. Send the session logs.
   The drift alignment entries there marked "new in 0.1.16" can be done the same night.
5. **The phone** (section 4): done on 2026-12-31, with the test that ends NINA with phone alerts on.
6. **Report what you see as you go.** Each result is recorded here with its date, and a test that passes is taken out.
   Fixes are released together when you ask; a fault that could drive a mount into the pier or the tripod is worth
   releasing at once.

### The automated run on 0.1.20 (2026-12-31)

Scripts that use the installed program as a person or an imaging program would, run one by one on the laptop with Mount 2 as a
simulator; no real mount was connected. 175 passed, 2 failed and 1 was skipped (PPEC, which the simulator has not). They
cover the driver, every page, the limits and the mount API, settings and sites in five languages, killed programs and the
client watchdog, PEC, all 17 tours at four window sizes, and a restart. The scripts and `test-report-0.1.20.md` are in the
folder of reports `12-31-26-1`. The two failures are mended in 0.1.21 (#148), and
have still to be seen on the laptop, by running `20-pages.ps1` and `40-settings-sites.ps1` with that release:

| Report | What it is |
| --- | --- |
| `bug-minutes-before-a-repeat-no-message.md` | A wrong value on the **Phone alerts** card is refused, but the card is not drawn again, so the reason does not show |
| `bug-sites-page-too-wide.md` | In a window 375 wide the table of sites is 116 pixels too wide: **Edit** and **Delete** are off the edge |

The first whole run with `run-all.ps1`, 16:02 to 16:17 the same day (`run-20261231-1602.txt`): 173 passed, 4 failed and 1 was
skipped. Two failures are those above. The other two passed when the scripts were run one by one, and were mistakes in
the scripts. Both scripts were corrected and passed when run again by themselves; the whole run was not repeated:

| Test | What is known |
| --- | --- |
| Health: red at a limit, and no longer red 45 s after tracking goes on | As designed: a limit alert that was not over when GS Mounts closed keeps the health red until its notice is read. The script now reads the notices of the mount first |
| Tour: This page, at 768 x 1024 | The menu of tours was not there after the press, once; the other 67 tours passed. The script did not wait until the menu had opened. It now waits for the menu, and presses again |

### The reports checked on 0.1.19 (2026-12-31)

On the Simulator, Mount 1 and Mount 2, in the browser pane on the server's computer. Then on Mount 6,
tracking from home, with its USB cable out from 11:07:50 to 11:09:01.

| Report | Result | Not tried |
| --- | --- | --- |
| `bug-connect-question-home.md` | Fixed, with a clearer text than the one suggested, in all five languages; seen on Mount 6. A parked mount is asked about its park position instead. Connected 0.4° from home, the position was right (90.403°, 90.402° expected) | |
| `bug-health-red-after-problem-over.md` | Fixed in another way than suggested, as the help now says: red until the mount tracks again or is parked, then 30 seconds. After a limit both ended it, and reading the notice did not. Moving back inside the limit by hand is not enough. What is left: a watchdog notice from five hours before ("parked: no client has called for 5 min") still colours the mount amber until it is read, though it was tracking again. On Mount 6 it was red while the mount was disconnected by the fault, and amber 30 seconds after connecting again, with the critical notice unread | |
| `bug-help-skill-download-missing.md` | Fixed: `gs-mounts-support.zip` comes with the program, is for 0.1.19, and step 1 says where it is, in all five languages | Uploading it to Claude |
| `bug-message-covers-save.md` | Fixed at the four sizes of the report, and on **Settings** with its cards as they were: the buttons stand above the message and a second press works | Two messages at once, and with 0 set |
| `bug-serial-fault-message-too-early.md` | Fixed: "Serial fault: the connection failed. Stopping the mount and reopening the connection", and nothing said "stopped" before the mount had confirmed it. What is left: at 11:09:10.9 it "gave up the connection: COM5 is not there", 9 seconds after the cable was back. After 0.1.19 the log says how long ago that failure was | The other languages; a short fault that recovers |
| `bug-tour-card-off-screen.md` | Fixed: at 1000 x 400, 900 x 500, 1040 x 400 and 375 x 740 every card of the Setup tour is in the window, and of the flips tour at all but 900 x 500, where it was not run | |
| `bug-wizard-model-shown-as-eq6r.md` | Fixed: all seven models are read back, and a mount set up before the fix still shows EQ6-R | |

### The reports checked on 0.1.18 (2026-12-31)

On the Simulator, Mount 1 and Mount 2, in the browser pane on the server's computer. Mount 6 was not connected.

| Report | Result | Not tried |
| --- | --- | --- |
| `bug-arrows-creep-past-limit.md` | Fixed: at the west, east and horizon limits, by page and by script, at 4 and 0.01 degrees a second | |
| `bug-day-theme-background.md` | Fixed, in every theme and in light colours of your own | |
| `bug-driver-change-drops-parks.md` | Fixed: it asks first and names the positions; choosing the old driver before saving brings them back | |
| `bug-goto-crashes-page.md` | Fixed: 120 presses by script, 40 of them on a fork, all opened. A page that breaks now says so and offers **Load again** | |
| `bug-goto-dialog.md` | Fixed in all five languages. A refused flip still says "SideOfPier: East", a programmer's word | The desktop program's Actions window |
| `bug-help-driver-and-tab-names.md` | Fixed in all five languages | |
| `bug-killed-clients-stay-counted.md` | Fixed: a killed program is dropped within 4 seconds, with the watchdog on or off. With it off, an axis the program was moving turns on while another program is connected | |
| `bug-menu-notices-language.md` | The menu stayed in its language as notices came | Only in Chinese did the number change |
| `bug-mountapi-powershell.md` | Fixed, in 64- and 32-bit Windows PowerShell | A program of your own |
| `bug-phone-alert-still-happening.md` | Fixed: a second program ended 12 seconds after the first was reported at once, and "still happening" is gone | A real phone |
| `bug-phone-directions.md` | Fixed: the letters mean the sky, on both pier sides and at a southern site | A real phone |
| `bug-tour-card-covers-field.md` | Fixed on a narrow window but for a third of "Limits"; on a low, wide one the card now hangs off the screen | With **Normal side, keep for small moves** saved |
| `bug-undo-import-after-park.md` | Fixed | |
| `bug-wizard-card-covers-question.md` | Fixed at 375 x 740 and 800 x 646 | |
| `bug-wizard-model-guide-rates.md` | Partly fixed: EQ6-R, HEQ5, EQ8-R and EQM-35 are read back; AZ-EQ6, AZ-GTi and Star Adventurer GTi come back as EQ6-R, see `bug-wizard-model-shown-as-eq6r.md`. The guide rates stay at 50 %, and a mount with none saved is given 0.5x, shown as 50 % on Setup | The three models |

## 1. At the desk: the browser and the desktop window

No mount is needed. A simulator slot will do.

**GoTo side near the meridian (new in 0.1.16)**

Use a simulator slot set to German equatorial, connected and unparked. Unless a test says otherwise, on its Setup page
under **Limits**: both flip angles 15°, **Limits On** ticked, **Meridian tracking limit** 0°, **Keep clear of the
meridian limit by (min)** 10 and **At the meridian limit** at **Stop tracking**.

- [ ] **The line in the GoTo dialog (new in 0.1.16).** With the mount tracking, open **GoTo** and type a target a
  little west of the meridian: the line says whether the counterweight will be down or up, and why. With the mount
  pointing half an hour east of the meridian, type a target two hours west: the line says the mount will turn over.
  Type a right ascension as 12:30:00 and a declination as -23:30:00: they are taken. Do that quickly in a browser on
  another computer too: no character is lost. Type a target below the lowest altitude: the line says why it would be
  refused; press **Slew**, and the reason stands there once, not twice. Change the option in a second window: the line
  follows. Turn tracking off there: the line says that tracking must be on. In German or French, in the Actions window
  of its own too, the line fits and the buttons do not jump as you type. On a fork or altazimuth simulator no
  counterweight is spoken of.
  *Run in part on the Simulator (Mount 1), 2026-12-30: the line was right for each target, with tracking off, and when the
  option changed in a second window. The
  pop-up for the refused slew shows a raw error name, "SlewException", and a line of three rows sits tight against the
  buttons. In German and French the line fits, on the page and in the Actions window's layout at 360 pixels, but the
  buttons move a little: 8 pixels down when the line needs a fourth row, and sideways when it first appears (11 in
  English, 7 in French). A right ascension of 25 gives an English message with a raw name, "RightAscension must be 0 to
  24 (Parameter 'RightAscension')". See `bug-goto-dialog.md`. On a fork (Mount 2, Simulator) no line shows and no
  counterweight is spoken of, for five targets. But five times in 45 presses, on both mounts, **GoTo** crashed the page:
  no dialog, a clock standing still, and **Stop** without effect until the page was loaded again. All five were a script's
  clicks; twelve by mouse were fine. See `bug-goto-crashes-page.md`. In a real Actions window of the desktop program, in
  English, two targets were taken, the line fits in two rows and the buttons stayed where they were. In German and
  French in that window the line fits, in two rows, or four when the mount will turn over; two hours west was typed from
  half an hour east. The buttons move about 9 pixels down for four rows and, in French, about 9 sideways when the
  line first appears.*
  *Again with 0.1.18 on the Simulator, 2026-12-31: these faults are gone. Four wrong entries (25, -1, 95, abc) each give a
  plain sentence in all five languages, the buttons stay still, and **GoTo** opened at each of 120 presses. Still to do:
  typing on another computer.*
- [ ] **The tour "How meridian flips work" (new in 0.1.16).** Fold every card of the Setup page, and **Gauges** on the
  mount's page, and start the tour with the mount connected: it has ten cards, on the Setup page, the mount's page and
  the Notices page. **Limits** opens with the first flip angle lit, and **Gauges** opens at the dial. Look at the
  picture on the first card in each theme and in a window as narrow as a phone, and listen to it once with **Read
  aloud**. Then take it with **Gauges** switched off: the dials are passed over. With the mount not connected there
  are seven cards, after a wait of about three seconds at the missing ones. On a connected fork or altazimuth
  simulator there are four: the picture, the headroom dial, the notice, and where to read more; not connected, three,
  without the dial. Last, make the window as narrow as a phone, and then low and wide, and take this tour and "How the
  Setup page works" again: does a long card cover the field it speaks of? If it does, say which card.
  *Run in part on the Simulator (Mount 1), 2026-12-30: ten cards connected, eight with **Gauges** off and seven not
  connected, after 3.4 seconds. The picture is whole in Day, Dark, Dusk and Night, and as narrow as a phone (in Dark).
  On a fork (Mount 2, Simulator) four cards connected and three not connected, the right ones; connected, the first card
  says "Step 1 of 8" and the second "Step 2 of 4". The picture is whole in a dark and a light set of your own colours
  too. **Read aloud** made the server speak within two seconds, went on with the second card, and was silent once
  switched off; this was measured, not heard. Still to do: listen to it.*
  *In a small window, run in part on the Simulator (Mount 1), 2026-12-30, with a fault: yes, it does. At 375 x 740,
  Setup tour: "GoTo side near the meridian" and "Keep clear of the meridian limit by" all of it, "Observing site" two
  thirds, "Limits" a third. Flips tour: "The meridian limit and the margin" all, and about half of "Which side a GoTo
  uses", "What happens at the meridian limit" and "Flip the mount yourself". At 1000 x 400, Setup tour: nearly all of
  "This mount", "Observing site", "Mount abilities", "Notices" and "Move rates", which are in the left column (the card
  is 12 pixels too wide to stand beside them), two thirds of "Health thresholds", half of "Open and close the cards" and
  a third of "Limits" and "Saving"; flips tour: none. See `bug-tour-card-covers-field.md`.*
  *Again with 0.1.18 on the Simulator (Mount 1), 2026-12-31. At 375 x 740 the card covers a third of "Limits" and 17 % of
  "Observing site", and nothing in the flips tour. At 1000 x 400 it covers nothing in either tour, but at seven Setup
  steps it hangs 147 pixels off the left edge, and at 900 x 500 its **Skip tour** button is out of sight. See
  `bug-tour-card-off-screen.md`.*
  *Again with 0.1.19, not connected, 2026-12-31: no card leaves the window at 1000 x 400, 1040 x 400 or 375 x 740 in either
  tour, nor at 900 x 500 in the Setup tour. Still to do: listen to the flips tour.*
- [ ] **GetGotoSide from a script (new in 0.1.16).** With GS Mounts installed and the simulator connected and tracking,
  run in PowerShell `$m = New-Object -ComObject GS.Mount1.MountApi` (with the simulator's number), `$m.Connect()` and
  `$m.GetGotoSide(5.5, 20)`. The script has to connect for itself, though the page has the mount connected: the number
  at the corner of the page's **Disconnect** button goes up by one. The answer shows `Side`, `Reason`, `Guarded` and
  `Problem`, they agree with the GoTo dialog for the same target, and nothing moves. End with `$m.Disconnect()`: the
  number goes down again and the mount stays connected. If you have a program of your own that uses the mount API and
  was built before this release, run it: it works as before.
  *Run in part on the Simulator (Mount 1), 2026-12-30. The PowerShell lines above fail in Windows PowerShell 5.1:
  `Connect()` and `GetGotoSide()` both give "Type library is not registered" (0x80131165). The same calls from VBScript,
  64- and 32-bit, work: for four targets the side and reason agreed with the GoTo dialog, nothing moved, and the number
  went up by one and down again. See `bug-mountapi-powershell.md`.*
  *With 0.1.18, 2026-12-31: the PowerShell lines work, in 64- and 32-bit; for four targets the side was right, a target below
  the horizon limit gave its reason, and nothing moved. From PowerShell the number on the button went from 1 to 2 and
  back to 1, and the mount stayed connected. Still to do: a program of your own.*

**Messages, notices and the support skill**

- [ ] **A closing time for each level of message (new in 0.1.19).** On the Notices card of **Settings**, **Close messages
  after (seconds)** has four times: critical 0, and error, warning and information 15. Set information to 0 and save:
  "Saved" on a mount's **Setup** page stays until you close it. Set 5 and save: it goes after 5 seconds, on both pages.
  Cause an error: it goes from the corner after 15 seconds; with 0 set for errors, the next one stays until you close it.
  With 5 set for all, press **Create support package** on the Overview page, and on **Sites** delete a site that a mount
  uses: the file's place and the question both go after 5 seconds, and the site is still there.
  *Run in part on the Simulator. With 0.1.18, 2026-12-31, when there was one time for all levels, it was kept. With 0.1.19,
  2026-12-31, the message no longer covers the buttons, and a second press works. Still to do: the four times, and the
  file's place and the question, which now go too.*
- [ ] **The support skill in Claude (new after 0.1.17).** Add `gs-mounts-support.zip`, which comes with the program from 0.1.19, to Claude as
  the help under **Support skill for Claude** says. Each in a new chat: ask how to connect a mount, naming neither the model nor the cable (it
  asks for both before giving steps). Ask the same for an EQ6 Pro on USB (a short list with the names as they are on
  screen, none from EQMOD or SynScan). Paste the lines of a session log where a limit stopped a mount (it quotes them
  and gives the fix). Attach a screenshot of a mount's **Setup** page (it names the cards and settings rightly). Ask how
  to set a dew heater (it says that is not covered and what to send the forum, without asking for logs). Claude should
  use the skill without being told to.

**Gym, stage 1 (in `main` since #154, in no release yet)**

A simulator slot, connected and unparked, with **Gym** ticked on its Setup page. All of it before the Gym tests in
section 5.

- [ ] **Gentle start** from beginning to end, with ranges of 90° and 180° or more. The model moves with it. Under 10 minutes.
- [ ] **Full gear workout** with ranges of 150° and 240°, and its cable check: no question comes, under 5 minutes for the check and under 10
  for it all.
- [ ] Stop by the **STOP** button, by Escape, by **STOP ALL MOUNTS** and from the phone. Nothing moves afterwards.
- [ ] The tab closed, reloaded, left for another tab, and hidden for two minutes. Only the last goes on again.
- [ ] A limit changed on Setup in another window during a move. The card says what changed.
- [ ] The laptop's lid closed during a run, and opened again: the run has ended and says why.
- [ ] Sync the mount more than 1° away after a finished cable check: the next start says so, above the risks.
- [ ] **Save as CSV** opens in your spreadsheet program with its columns right.
- [ ] Every theme, and a window 375 wide.
  *Seen by Claude, 2027-01-01: Day, Dark and Night, and 375 wide. Still to do: Dusk and Custom.*

## 2. At the desk, with PHD2 and the simulator

Nothing left to run here: its eleven tests passed on 2026-12-30.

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

Done: every test here passed with an Android phone on 2026-12-31, on the Simulator (Mount 1), with the one phone test of
section 5. `phone-tests-plan.md`, beside the reports of that day, has the steps and the results, for the next release.

*The notes of 2026-12-30 are from the phone's own pages (`/hc/1`) in a browser on the server's computer, at the size of
a phone, with touches made by a program. No phone was used, so no PIN was asked for. What needs a real finger, keyboard
or Wi-Fi is left open.*

*Seen there: the direction buttons turn the axes, whatever way that is on the sky. North of the equator all four are
right with pier side East; with pier side West, N goes south and S goes north. At a site south of the equator, with
pier side East, W goes east, E goes west, N goes south and S goes north. **Reverse N/S** and **Reverse E/W** were off.
See `bug-phone-directions.md`. With 0.1.18, 2026-12-31, the letters mean the sky: all four were right on both pier sides,
and at a southern site W went west and E went back.*

## 5. At the mount, by day

No sky is needed. Keep a hand near the power switch for anything that parks or moves the mount.

**Client watchdog**

Closing NINA normally stops the mount without parking it. That is intended (decided Dec 23).
*Cartes du Ciel, on mount 6, 2026-12-23: closed the usual way it disconnects first, so no "exited" notice. With a web
page also connected the mount stayed connected and tracking, and the watchdog stayed armed.*

For any of these that goes wrong, the lines of the session log starting `Watchdog:` say when it armed, what held it
off, what it warned and did, and why.

**The USB cable, again (new in 0.1.19)**

- [ ] While tracking, pull the USB cable for a full minute. The first message says "Serial fault: the connection failed.
  Stopping the mount and reopening the connection". Put the cable back and press **Connect**: the question says that a
  mount that stayed on can be connected where it is. Switch tracking on. The health on the **Overview** page turns green
  within about a minute, without the critical notice being read, and the notice is still unread on the **Notices** page.
  *Run in part on Mount 6 with 0.1.19, 2026-12-31, the cable out from 11:07:50 to 11:09:01: the message and the question
  are right, and the position was right after connecting 0.4° from home. The health was red while the mount was
  disconnected by the fault, and amber 30 seconds after connecting again, with the critical notice unread. Still to do:
  that it turns green once tracking is on.*
- [ ] **A short break (new in 0.1.20).** Set **Reconnect attempts** to 8 on the mount's **Setup**, connect, track, then
  pull the USB cable for about 10 seconds and put it back. A message says that the connection is open again and the mount
  was stopped. Tracking is off, and the mount has not been disconnected.
- [ ] **A deleted park position (new in 0.1.20).** On **Setup**, not connected: choose **Park** at a position of your own
  for the meridian limit and save. Deleting that position is refused, and the message says to choose another position there
  first. Set the limit back to **Stop tracking**, save, and delete the position. Choose **Park** again: **Park at** says
  "Choose a position". Do the same with the horizon limit and the watchdog; the watchdog's box then says that it uses the
  chosen park position.
  *Run in part by a script on 0.1.20, 2026-12-31: with the meridian limit back at **Stop tracking**, the deleted position is no
  longer in the settings. Still to do: the message when it is refused, what the box says, the horizon limit and the watchdog.*
- [ ] **Park after the equator (new in 0.1.20).** With **Ask before parking** ticked and a saved park position chosen,
  park, disconnect, choose a site on the other side of the equator, connect and unpark. **Park** now asks with how far each
  axis will move. Cancel. Choose the right site again and connect: the question is the short one again.

**Stopping from a fast rate**

- [ ] **No false alert after a fast stop (new in 0.1.19).** Hold an arrow at 3°/s for a few seconds, clear of the pier,
  and let go. Do it on both axes, with tracking off and with it on. The Notices page has no "axis is moving although the
  mount reports it should be still", which came on Mount 6 on 2026-12-31 half a second after the axis was at rest.

**Parked, and the site**

- [ ] On a fork mount with a park position at home, move the site to another latitude: the park position is still at
  home, and a parked fork is taken to stand where it was parked.
  *Known and left: a fork whose site crossed the equator before 0.1.8 has no latitude recorded and is still guessed
  at.*
  *Run in part on the Simulator (Mount 2, a fork), 2026-12-30: the park position saved at home followed home when the mount
  next connected, from -56.39° at latitude 28.6° to -40° at 45° and -50.8° at -34.2°, and was exact again after going
  back. Parked there, the mount was shown at home. One saved away from home kept its angles, but for axis 1 changing sign
  across the equator. Still to do: a real fork, for where a parked one is taken to stand; a simulator starts at home.*

**PEC and PPEC**

- [ ] With the mount's PPEC on, **Start playback** is refused, and the other way round.
  *Not possible on Mount 6, 2026-12-31: its controller has no PPEC and the buttons are grey, with "Needs a connected mount that
  has PPEC". It needs a mount that has it.*
- [ ] A PEC curve that is out of step says why (new in 0.1.11). Connect with the mount not parked and a saved curve
  chosen: the note under the curve on the PEC tab begins "The mount was not parked when it connected." If the mount
  has a hand control of its own, connect parked with a curve that is in step and slew fast from that hand control:
  playback stops, and the note says the mount's step count jumped during this connection.
  *Run in part on the Simulator (Mount 1), 2026-12-30: the first note is as given. The same on Mount 6,
  2026-12-31, with a curve made on it. Still to do: the hand control.*

**Gym: the trial of the slow hops**

A bare mount, a hand on the power switch. The script and how to run it: `Tools/gym-hop-trial/README.md`.

*Run on Mount 6, 2027-01-01, by day, with nothing on it. Basic, both axes: 2.5° hops reach 2.06° a second, 0.45° hops 0.82°.
Every hop ended where it was sent, the tape marks lined up again, and the short hops sounded smooth. Advanced, axis 1 only,
2.5° hops: the same speed.*

- [ ] The 0.45° hops with the **Advanced** command set: `-HopDegrees 0.45 -Hops 10`. How fast, and any knock.
- [ ] Two tape marks on an axis. Pull the USB cable in the middle of a hop: the axis stops by itself within that hop.

**Gym, stage 1 (in `main` since #154, in no release yet)**

After those of section 1. A bare mount, a hand on the power switch, in this order:

- [ ] The model and the mount look the same at home and 30° away on each axis, each way.
- [ ] **Gentle start**. Note the time it said and the time it took.
- [ ] Stop during a Gentle sweep, then during a Fast one. About how far each axis ran on.
- [ ] The USB cable pulled during a Gentle sweep: it ends within the hop. Then during a Fast one: it ends at its
  angle.
- [ ] The browser closed during a Gentle sweep: the mount stops.
- [ ] A cable check with both ranges at 180°, stopped halfway. The next start goes through it from the beginning.
- [ ] **Full gear workout** with ranges of 150° and 240°. Look at your marks at home before and after.
- [ ] A mount with encoders, if there is one: the results show how far the encoders and the motor counts are apart, and
  it stays near 0. Item 20 of `SKYWATCHER-REAL-MOUNT-TESTS.md`.
- [ ] ConformU with the Gym tab shown and idle, as before a release.
- [ ] Only then, with the telescope and cables on: the cable check with both ranges at 60°.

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
  *Run in part on the Simulator (Mount 1), 2026-12-30, with a script that syncs it as if its polar axis were off by a
  known amount: 12 syncs over 8 h, both sides, declination -15 to 60. Put in: 8.0′ east, 6.0′ high. The card said "Polar axis
  8.0′ east, 6.0′ high", score 100. Each `measurement` line has `coast=0.0`, and the error did not grow from sync to sync. Syncs
  sent in J2000 from an axis with no error showed 6.6′ west and 6.1′ high, which is 9.0′ in all. Still to do: under the sky.*
- [ ] **The direction to move.** When the card says which way to move the polar axis, turn that way, press **Pole
  adjusted** and sync again. The polar error should be smaller. The east–west figure is measured on the sky, so at 28°
  latitude the adjuster has to turn about 14% more than the figure.
  *Run in part on the Simulator (Mount 1), 2026-12-30, after the run above: the card said to move the axis west and down.
  With the simulated axis moved that way, **Pole adjusted** and 10 syncs, it said 1.5′ east and 1.1′ high, for 1.5′ and
  1.0′ put in. Still to do: a real adjuster.*

**PEC, with PHD2 guiding**

- [ ] Untick **Reverse PHD2's right ascension** if it is ticked, and capture a new curve. With it playing, the RA
  error should get smaller, not larger. *The direction has not been checked on a mount.*
- [ ] Change gain while playing, then **Reset to defaults**: the RA error follows both.
  *Run in part on the Simulator (Mount 1), 2026-12-30, with **Simulator's own error**: at
  gain 0 the error ran off by about 10″ in 50 s on the steep part of the curve. **Reset to defaults**, on the card's back,
  asks first, puts gain back to 1.00 on the playing curve, and the error is flat again. Still to do: on a mount.*
- [ ] **Resync curve** keeps the curve as it was, named "… before resync", and playing that one is worse.
  *Run in part on the Simulator (Mount 1), 2026-12-30, with **Simulator's own error** and half
  a worm turn: it took 3 min 36 s, said "Moved +0.3° along the worm; explains 97 % of the error", played the curve, and kept
  the old one as "… before resync" (a second time, "before resync 2"). After a **ReSync** the page warned that the curve
  is probably out of step and asked before playing it. Still to do: that the old one plays worse. The simulator's error
  goes by its step count, so a curve made on it stays in step there.*

**Drift alignment, with PHD2**

- [ ] Azimuth: turn the azimuth knob one way and **Measure again**; the card should say which way to go. Turn well past,
  and it should say you have gone past.
  If PHD2 keeps losing a faint star, the card tries up to three times, says which try it is, and then gives PHD2's own
  reason in small print. Send the log if it happens.
  *Run in part on the Simulator (Mount 1) with PHD2 2.6.14, 2026-12-30; its simulated drift was
  the knob. From 3.9′ (4.4′ at the base), the wrong way gave 7.6′ and "turn the azimuth knob the other way"; well past gave
  "you have gone past: turn the azimuth knob back a little"; no drift gave Done. With no star to hold, the card tried three
  times, said which try, and gave PHD2's reason. When PHD2 was closed and started again, the stage paused and went on by
  itself. Still to do: a real knob.*
- [ ] After a turn that throws the star out of PHD2's box, **Measure again** should find a new one.
  *Run in part on the Simulator (Mount 1) with PHD2 2.6.14, 2026-12-30: the star was moved about 50
  pixels, with PHD2's box at 25. **Measure again** found one there and measured. Still to do: a real knob.*
- [ ] **Stop** mid-measurement: PHD2's Dec guide mode is back as it was.
  *Run in part on the Simulator (Mount 1) with PHD2 2.6.14, 2026-12-30: PHD2's Dec guide mode went to Off
  for the stage and came back to Auto within a second of **Stop**. Set to North first, it came back to North, both after
  **Stop** and after a stage that ended in red.*
- [ ] Altitude: note the refraction figure the card gives, and compare with a drift run or plate solve from another
  program.
  *Run in part on the Simulator (Mount 1) with PHD2 2.6.14, 2026-12-30: at 20° altitude, in the east,
  the card gives 3.3′. Still to do: the comparison.*
- [ ] Watch each stage as its slew ends: the stage should go on to measure. It should not end saying the mount has
  moved. *The card takes where the mount is when the slew ends; a position that lagged the end of the slew by over 1°
  would end the stage wrongly.*
  *Run in part on the Simulator (Mount 1) with PHD2 2.6.14, 2026-12-30: four azimuth stages went on
  to measure or to look for a star, one of them after a slew of 25 s across 90°. None said the mount had moved.*
- [ ] **No star (new in 0.1.16).** Leave the cap on the guide camera and run azimuth: after several exposures the bar
  is red and says "PHD2 found no star. Check for a cap, cloud or dew, focus the guide camera or lengthen the exposure
  in PHD2, then press Start azimuth to try again." If PHD2 takes a hot pixel for a star, it ends as a star that would
  not settle instead. Take the cap off and press **Start azimuth**: the stage runs.
  *Run in part on the Simulator (Mount 1) with PHD2 2.6.14, 2026-12-30, with the camera simulator's
  Cloud % at 100 for the cap: PHD2 looked for a star five times in 9 s, then the bar was red with these words exactly.
  With Cloud % back at 0, **Start azimuth** ran and measured. With 8 hot pixels under the cap, PHD2 took them for
  stars, and after three tries the card said that PHD2 could not hold a star steady.*

- [ ] **As near as can be measured, on a mount (new in 0.1.16).** Run both stages until the altitude error is under the
  refraction figure the card gives: the bar says "As near as this can measure: press Stop or Measure again", with
  neither button marked and no way to turn (if the refraction figure is under 2′ the stage says Done instead). Press
  **Stop**: the box says "As near as can be measured", the bar is green with "Azimuth and altitude are done", and it
  asks for one more azimuth run.
  *Passed on the Simulator (Mount 1) with PHD2 2.6.14, 2026-12-30. Still to be seen on a mount.*

**Meridian flips, with an imaging program**

- [ ] **How does my program flip? (new in 0.1.16).** The pier check passed on Mount 6 on 2026-12-31. Follow "How do I know
  how my program flips?" in the help with your imaging program. Does one of its three outcomes fit what you saw, and
  does the option it names then work?
  *Run in part on the Simulator (Mount 1) with NINA 3.2, 2026-12-30, by the help's steps, with a target
  that crossed three minutes after the start: the first outcome fits. NINA told the mount to change side 2 min 41 s after
  the crossing, with 0:57:15 on the dial, and the page went from "Pier side: West" to "East". The help says to leave the
  setting then, at **Normal side, keep for small moves**, and it worked. Still to do: on a mount.*
- [ ] **A NINA flip under Keep current side (new in 0.1.16).** With **GoTo side near the meridian** at **Keep current
  side** and a hand on the power switch, let NINA image a target through the meridian and do its meridian flip. Note
  whether the mount turns over once, ends with the counterweight down and NINA goes on with the target, or whether
  NINA says that no flip is needed. Send the session log: it shows how NINA asked for the flip.
  *Run in part on the Simulator (Mount 1) with NINA 3.2, 2026-12-30, its simulated camera, and in place of
  a plate solver a small program that reports a pointing error of 6′ at each centring. NINA set the side of pier; the mount
  turned over once, in 48 s, and ended with the counterweight down. NINA centred again, on the same side, and went on taking
  images. Eight GoTos between the crossing and the flip did not turn it over. Still to do: on a mount.*
- [ ] **A NINA flip under Normal side, keep for small moves (new in 0.1.16).** The same with that option. When NINA
  centres the target, before and after the flip, the mount does not turn over for a small correction. Send the session
  log.
  *Run in part on the Simulator (Mount 1) with NINA 3.2, 2026-12-30, set up as in the test above: seven
  GoTos between the crossing and the flip, four of them corrections of 6′ after a sync, did not turn the mount over. It
  turned over once, at NINA's flip, and the centring after it did not turn it back. Still to do: on a mount.*

**After any night with guiding**

- [ ] Send the session log. Its `Summary` lines should have the pulse figures and it should have `Health|` lines:
  neither has been seen in a log from a connected mount.
  *Run in part on the Simulator (Mount 1), 2026-12-30: its session logs have both, the pulse figures at the end of
  `Summary` lines, for right ascension and declination, and `Health|` lines. On mount 6, a real one, 2026-12-31,
  connected for 27 seconds: `Health|` lines are there, and a `Summary` line with the reply times of its commands (half
  of them within 0.6 to 3.2 ms). Still to do: the pulse figures in a real mount's log, as no guide pulse was sent.*

## Not in this list

`OPEN-ITEMS.md` names other things that have never been seen on a screen or a mount, each under its own heading: the
Overview and menu connection marks, the phone's Actions, Settings and Gauges pages against a real mount, the table
headed "Not verified", and the Sky-Watcher driver under the night sky (`SKYWATCHER-REAL-MOUNT-TESTS.md`).
