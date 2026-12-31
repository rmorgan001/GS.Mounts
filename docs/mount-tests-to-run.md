# Tests to run by hand

Saved 2026-12-22. Made into one checklist on 2026-12-25, for release 0.1.9, from this file and from the list "To see
on screen or on a mount" that was in `OPEN-ITEMS.md`. Kept up to date as changes are made. The automatic tests cannot
cover any of these.

- A test that passes is taken out of the list; its notes stay in this file's history. `[ ]` is not run, or run only in
  part: the note under it says which.
- The sections are in the order of what you need to hand: a browser, PHD2, the N100, a phone, the mount by day, the
  mount under the sky.
- If one goes wrong, send the mount's session log for that day, and say which test.

On 2026-12-31: 53 tests left, 45 run in part and 8 not run. Test with release 0.1.17 or later. Tests that passed were
taken out on 2026-12-30 (26) and 2026-12-31 (49). So were two tests of updating from 0.1.15 with a park position of your
own called Default, which the automatic tests cover, and on 2026-12-30 six that repeated another test here or an
automatic one; three pairs were joined.

## What to do next (2026-12-31)

Release 0.1.17 holds the fixes for what was found in testing 0.1.16, with the messages and notice badge merged since:
the tests marked "new after 0.1.16" check those two. The two marked "new after 0.1.17" are for the support skill and
need the version after 0.1.18, which comes with it. These steps start with what could move a mount wrongly, not at the head of the list.

1. **Install the version after 0.1.18.** Release 0.1.18 was installed on 2026-12-31 and the "Check after the fix"
   steps of all 15 reports of 2026-12-30 were run on simulators, but for what the table below lists as not tried. Thirteen
   faults were gone. What was left of the wizard's model (`bug-wizard-model-shown-as-eq6r.md`), the tour card off the
   screen (`bug-tour-card-off-screen.md`) and the message over **Save settings** (`bug-message-covers-save.md`) are fixed
   after 0.1.18: run the "Check after the fix" steps of those three.
2. **At the desk** (section 1): nearly done. These are open: a restart on a mount that keeps its
   position, the GoTo line typed on another computer, listening to the flips tour, a
   program of your own that uses the mount API, what is left of the two tests marked "new after 0.1.16" and the two marked "new after
   0.1.17". NINA tells the mount to change side for its flip, which works with every option tried (all but **Shortest
   move**).
3. **At the mount, by day** (section 5): "Does my telescope clear the pier?", with a hand on the power switch, then
   the other entries there marked "new in 0.1.16".
4. **Under the sky** (section 6): "How does my program flip?", then the two tests of a NINA flip. Send the session logs.
   The drift alignment entries there marked "new in 0.1.16" can be done the same night.
5. **Last, the phone** (section 4), and the test in section 5 that ends NINA with phone alerts on.
6. **Report what you see as you go.** Each result is recorded here with its date, and a test that passes is taken out.
   Fixes are released together when you ask; a fault that could drive a mount into the pier or the tripod is worth
   releasing at once.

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
| `bug-wizard-model-guide-rates.md` | Partly fixed: EQ6-R, HEQ5, EQ8-R and EQM-35 are read back; AZ-EQ6, AZ-GTi and Star Adventurer GTi come back as EQ6-R, see `bug-wizard-model-shown-as-eq6r.md`. The guide rates stay at 50 % | A mount with no guide rates saved |

## 1. At the desk: the browser and the desktop window

No mount is needed. A simulator slot will do.

- [ ] **A limit parks the mount where it already stands (new in 0.1.16).** On a simulator slot with a German mount and
  tracking off, on the Setup page untick **Limits On**, see that **Meridian tracking limit** is 0° (or move the mount
  that much further) and press **Save settings**. Move the mount by hand past the west limit with the counterweight up,
  well above the horizon. On the Setup page, under **Park**, press **Add**, name it Here, press **Use current
  position**, then **Save**; leave **Park position** at **Default**. Tick **Limits On**, set **At the meridian limit**
  to **Park** and **Park at** to Here, press **Save settings** and turn tracking on. The mount parks at once, a notice
  says “The west hour angle limit was reached; parking at Here”, and **Park position** now reads Here while the mount
  shows as parked. On a mount that keeps its position (not a simulator, which always starts at home and unparked):
  restart the server and connect; it is still parked, **Park position** is Here, and the axis angles are as they were.
  *Run in part on the Simulator (Mount 1), 2026-12-30: it parked at once at Here (196.12° / 160°), with the notice as
  given, and a second one, "The west hour angle limit was passed; the mount was stopped". A Setup page that was already
  open went on showing Default as the park position until it was loaded again. Still to do: the restart, on a mount that
  keeps its position.*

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
  `bug-tour-card-off-screen.md`. Still to do: again with the version after 0.1.18, which has the fix.*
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
  the horizon limit gave its reason, and nothing moved. Still to do: the number on the button from PowerShell, and a program
  of your own.*

**Messages, notices and the support skill**

- [ ] **Messages at the foot close by themselves (new after 0.1.16).** On a simulator mount's **Setup** page press
  **Save**: "Saved" goes from the foot by itself after 15 seconds. Press **Save**, and again 10 seconds later: it then
  has its whole 15 seconds. Under **Notices**, set **Close messages after (seconds)** to 0 and save: it stays until you
  close it. Set 5 and save: it goes after 5 seconds. Set 5 on the Notices card of **Settings** too, and save the
  settings. With 5 set, press **Create support package** on the Overview page, and on **Sites** delete a site that a
  mount uses: the file's place and the question both stay until you close them.
  *Run on the Simulator (Mount 1) with 0.1.18, 2026-12-31, with a fault. The times are right: 15 seconds, 15 again after a
  second **Save** at 10 seconds, 5 with 5 set (on Setup and on Settings), and with 0 it was still there after 22 seconds and
  closed with its ✕. With 5 set, the support package's place was still there after 12 seconds and the site question after 9.
  The fault: on **Setup** the message lies over **Save settings** and the buttons beside it, so they cannot be pressed until
  it goes, unless the page is scrolled to its foot. The second **Save** here was pressed by a script. With 0 set, they stay
  covered until the message is closed. See `bug-message-covers-save.md`. Still to do: again with the
  version after 0.1.18, which has the fix.*
- [ ] **The badge counts what you are looking at (new after 0.1.16).** With two simulator mounts, cause a critical
  notice or an error on each, for example by setting a limit close to where the mount stands and nudging past it. On
  mount 1's page the badge at the top counts mount 1's unread notices only, the same number as on its tab of the
  Notices page; press it: the Notices page opens on that tab. Choose mount 2's tab: the badge follows. On the Overview
  page it counts both, as the menu does. Open mount 2's **Hand control** in its own window: its badge counts mount 2
  only, and pressing it opens mount 2's tab in the main window. Stay on mount 1's page and cause a new critical notice
  on mount 2: it pops up in the corner there, and mount 1's badge does not count it. Mount 1's **Setup** has no tick
  for Information.
  *Run in part on two Simulators (Mount 1 and Mount 2) with 0.1.18, 2026-12-31, and all as described: Mount 1's badge showed
  16, as on its tab, and stayed so when a critical notice came on Mount 2, which popped up in the corner. Pressing it opened
  Mount 1's tab; on Mount 2's tab the badge showed 3; on the Overview page 21, as in the menu, with the server's own 2 in it.
  The hand control's page counts Mount 2 only and pressing its badge opens Mount 2's tab. That page opened in the same browser
  tab here. Still to do: the hand control in a window of its own, to see that the tab opens in the main window.*
- [ ] **The support skill in Claude (new after 0.1.17).** Add `gs-mounts-support.zip` to Claude as the help under
  **Support skill for Claude** says. Each in a new chat: ask how to connect a mount, naming neither the model nor the cable (it
  asks for both before giving steps). Ask the same for an EQ6 Pro on USB (a short list with the names as they are on
  screen, none from EQMOD or SynScan). Paste the lines of a session log where a limit stopped a mount (it quotes them
  and gives the fix). Attach a screenshot of a mount's **Setup** page (it names the cards and settings rightly). Ask how
  to set a dew heater (it says that is not covered and what to send the forum, without asking for logs). Claude should
  use the skill without being told to.
- [ ] **The help on the support skill (new after 0.1.17).** Open **Help**: **Support skill for Claude** is the last line
  of the contents, and pressing it goes to the section, which has four numbered steps. The first gives a path: the zip is
  there on the computer that runs the server. Change the language: the section is there in each. Look at it in **Day** and **Night**.
  *Run in part in the browser pane with 0.1.18, 2026-12-31, and all as described in English, German, French, Italian and
  Chinese: the last of 24 lines, it goes to the section, four numbered steps, nothing over the edge. It reads well in Day
  (German, French, Chinese) and Night (English). Still to do: the path in the
  first step, which took the place of a link after 0.1.18.*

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

A simulator slot will do, unless the test names the mount. First set up phone access: **Network access** and the PIN in
Server Settings, a restart, and the mount's **Phone access** box.

*The notes of 2026-12-30 are from the phone's own pages (`/hc/1`) in a browser on the server's computer, at the size of
a phone, with touches made by a program. No phone was used, so no PIN was asked for. What needs a real finger, keyboard
or Wi-Fi is left open.*

*Seen there: the direction buttons turn the axes, whatever way that is on the sky. North of the equator all four are
right with pier side East; with pier side West, N goes south and S goes north. At a site south of the equator, with
pier side East, W goes east, E goes west, N goes south and S goes north. **Reverse N/S** and **Reverse E/W** were off.
See `bug-phone-directions.md`. With 0.1.18, 2026-12-31, the letters mean the sky: all four were right on both pier sides,
and at a southern site W went west and E went back.*

**Stop and the limits**

- [ ] On the Actions, Gauges and Settings pages, touch **Stop**: the mount stops as the finger goes down, not as it
  lifts.
  *Run in part on the Simulator (Mount 1), 2026-12-30: in a slew at 4°/s the stop was ordered as the
  touch went down, on each of the three pages and on the hand control, and the mount was at rest about 2 seconds later
  with the touch still down. Still to do: a finger on a phone.*
- [ ] **The warning that no flip has come, on the screen and the phone (new in 0.1.16).** With phone alerts on and
  **Limit hit** among them, use a German simulator slot, connected and unparked: **Flip Angle West of meridian (°)** 3,
  **Meridian tracking limit** 0°, **Limits On** ticked, **Keep clear of the meridian limit by (min)** 10, **GoTo side
  near the meridian** at **Keep current side**. Set up **Meridian test** with the west park and the target 2 minutes
  east (the button shows with **Show developer options** ticked under **Settings**), and press **Slew**. About four
  minutes later the Notices page, on the mount's tab, has one warning, "Meridian
  limit in 10 min — no flip requested", and one message of it comes to the phone. With the usual settings no pop-up
  comes for it on the pages. Nudge the mount with ▲ or ▼ of the hand control: there is no second warning. (◀ and ▶ move
  it along its way to the limit: one that takes it back by more than half a minute of tracking ends the warning, and a
  new one comes when it gets there again.) Leave the mount alone: at the limit the limit's own message comes, and none
  that says the warning has cleared. Press **Find home**, wait until the time before a repeat has passed (10 minutes
  unless you changed it), do it again, and press **Flip SoP** in time: the warning ends as the flip begins, and a
  message says that it has cleared, if the phone is set to tell you so. The session log has one `FlipOverdue` line for
  each warning. Do it a third time and stop the flip in mid-swing with **Abort**: no new warning comes, because the
  counterweight is already below level. The warning also ends when you park, disconnect, untick **Limits On** or set
  **Keep clear of the meridian limit by (min)** to 0: try two of these. Press **Find home** at the end.
  *Run in part on the Simulator (Mount 1), 2026-12-30: the screen part passed, before the phone test was joined to this
  one. One warning, on time; no second one after a nudge or after Abort in mid-swing. It ended with **Flip SoP**, and
  when **Limits On** was unticked or the minutes were set to 0. No pop-up came with **Show warnings as pop-up messages**
  off in Settings, which is how it is to start with; with it on, one comes on the Notices page, and on the mount's own
  page only if **Warning** is ticked in its Setup too.*
  *Run in part on the Simulator (Mount 1), 2026-12-30, with a webhook to a listener on this computer in place of a
  phone, and 2 minutes before a repeat. The message came 3 minutes 55 seconds after the slew was started. Left alone, 10
  minutes later the limit's own message came, and none that the warning had cleared. The second time the flip was asked for
  2 seconds after the message, and "Cleared after 3 s" followed. Still to do: a real phone.*
- [ ] **GoTo on the phone (new in 0.1.16).** On the phone's Actions page press **GoTo** and type 12:30:00 as the right
  ascension and -23:30:00 as the declination: the phone's full keyboard comes up, with a colon and a minus sign. The
  question that follows **Slew** shows both as typed, and the slew is not refused because of how they are written.
  *Run in part on the Simulator (Mount 1), 2026-12-30: the question shows both as typed and the slew
  started. The fields are plain text fields. With tracking off the slew is refused, with "SlewToCoordinatesAsync needs
  tracking to be on". Still to do: the keyboard on a phone.*

**Losing the connection**

- [ ] Turn the phone's Wi-Fi off while holding a direction: the mount stops and a red banner shows within a few
  seconds, on the hand control and on the Actions page.
  *Not run, 2026-12-23: reaching for the Wi-Fi switch lifts the finger first, which stops the mount for that reason.
  The Wi-Fi has to go away without the phone being touched, such as by unplugging the router.*
  *Run in part on the Simulator (Mount 1), 2026-12-30, with the network frozen by a program while E was held at 1°/s: the
  mount was told to stop 0.3 seconds later, and the red banner came after 4.5 seconds on both pages. Still to do: a
  phone's Wi-Fi.*
- [ ] Let the Wi-Fi drop for a few seconds and come back: the "Disconnected" banner shows, also above the park
  position list or a question, and clears by itself without the page being loaded again.
  *Run in part on the Simulator (Mount 1), 2026-12-30, with the network frozen by a program for 8 seconds:
  the banner was on top of the list and of a question too, and cleared by itself within 0.1 second of the network's
  return, on the same page. Still to do: a phone's Wi-Fi.*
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
  *Run in part on the Simulator (Mount 1), 2026-12-30, with a PowerShell script in place of NINA: the axis was told to
  stop 1.0 second after the script was killed. With NINA (3.2), ended while its **W** was held at 4°/s: the axis was at rest 1.3
  seconds later. Still to do: a real mount.*
- [ ] Start a move from NINA and suspend its process: the axis stops at the timeout.
  *Run in part on the Simulator (Mount 1), 2026-12-30, with a PowerShell script in place of NINA: stopped after 10
  seconds without a call, as set. With NINA (3.2), suspended while its **S** was held at 4°/s: the stop came 10 seconds after
  its last call, with a notice that names NINA. Still to do: a real mount.*
- [ ] Set the gone time to 5 minutes and the warning to 2. With the mount tracking, end NINA in Task Manager (a
  warning comes about 3 minutes later, a park at about 5) and watch the bar under the mount's name: an amber shield
  says the watchdog is armed, then counts down in red, then says what it did and how long ago. The mount's health
  turns amber until the alert is read.
  *Run in part on the Simulator (Mount 1), 2026-12-30, with a PowerShell script in place of NINA. The warning came 3
  minutes after the last call, the park began at 5. The bar was amber while armed, and afterwards said "Watchdog parked
  the mount" and how long ago. In the log, health went to warning at the first alert and back to ok once the messages
  were closed. In a second run, with the warning at 4 minutes, the countdown was red ("Parking in 3:51") with **Keep
  going** beside it, which put it back to amber. With NINA (3.2): the warning came at 3 minutes and the park began at 5. The amber
  shield was seen; the red countdown and the health were not looked at in that run. Still to do: a real mount.*
- [ ] With phone alerts on and the mount tracking, end NINA in Task Manager while another program stays connected: a
  warning reaches the phone.
  *Run in part on the Simulator (Mount 1), 2026-12-30, with two PowerShell scripts in place of NINA and the other
  program, and a webhook to a listener on this computer in place of a phone: half a second after one was ended the warning
  came, "powershell exited and the mount is still tracking; it is not parked while another program keeps calling".
  On 2026-12-31 with NINA 3.2, ended while it was taking images, and a PowerShell script as the other program: the same
  warning came 1.4 seconds later, naming NINA, and the mount went on tracking. Seen beside it: the message ended "(still
  happening, 2 times since 18:13)", though the time before was another program, 7 hours earlier, with the mount parked in
  between. With a second program ended 30 seconds after the first, its warning was held back until the time before a repeat
  had passed (2 minutes in this run). See `bug-phone-alert-still-happening.md`. With 0.1.18, 2026-12-31, a second
  program ended 12 seconds after the first was reported within a second, and the message ends "(5 times since 05:49)". Still
  to do: a real phone.*
- [ ] With a large rate offset set, so that the mount tracks well off the sidereal rate, start a move from NINA and
  end NINA in Task Manager: the axis stops and the mount goes on tracking. There is no notice that the mount "has not
  confirmed that it stopped".
  *Run in part on the Simulator (Mount 1), 2026-12-30, with a PowerShell script in place of NINA and a rate offset of 0.5
  seconds of right ascension a second: the axis stopped, tracking went on, and no such notice came. With NINA (3.2), ended
  while its **W** was held at 4°/s, the same. Still to do: a real mount.*
- [ ] **The watchdog parks at Default** (new in 0.1.16). Keep a hand on the power switch. Before anything else, press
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
  *Run in part on the Simulator (Mount 1), 2026-12-30, with a PowerShell script in place of NINA: the first half went as
  described, and the notice says "Parked at Default". The second half too, on Mount 2 (Simulator, a fork) with no saved
  position: the warning came at 3 minutes, and at 5 tracking stopped, "and no park position is saved". **Import settings**
  was not used then. The first half with NINA (3.2) went as described, with "Parked at Default". Later **Import settings**
  from an exported file, with Park and Limits ticked, put the park choice and the limits back; it asks you to unpark
  first, and it keeps a position the file does not have. Still to do: a real mount.*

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
  *Not run: a simulator has no COM port. Seen on the Simulator (Mount 1), 2026-12-30, without saving: another **Mount
  type** asks first, names the park positions it will remove, and says that the mount is no longer marked parked. Another
  **Driver** asks nothing: the saved park positions go from the page, and no text there names them.
  **Discard changes** brought all back.*
  *Then saved, on Mount 2 (Simulator, a fork, parked), with **Driver** changed to SkyWatcher: the alert came, "GS Mount 2 is
  no longer marked parked, as its driver has changed. Check where it stands before moving it". But **Save settings** asked
  nothing either: both saved park positions were gone for good, and only the parked mark was spoken of. The example site
  goes too, which the page does say; another site stays. See `bug-driver-change-drops-parks.md`.*
  *With 0.1.18, 2026-12-31, another **Driver** asks first and names the positions and the parked mark, and the alert came.*
- [ ] With the mount parked, save a site on the other side of the equator and connect: the mount is taken to stand
  where it was parked, not in the mirror image of it. Unpark: the park and home positions are turned then.
  *Run in part on the Simulator (Mount 1), 2026-12-30, parked away from home. A simulator starts unparked
  at home, so where a parked mount is taken to stand is not known. At connecting, the park positions were turned (110° to
  70° on axis 1), with a notice to check them, and turned back exactly with the northern site. Still to do: a real mount.*
- [ ] On a fork mount with a park position at home, move the site to another latitude: the park position is still at
  home, and a parked fork is taken to stand where it was parked.
  *Known and left: a fork whose site crossed the equator before 0.1.8 has no latitude recorded and is still guessed
  at.*
  *Run in part on the Simulator (Mount 2, a fork), 2026-12-30: the park position saved at home followed home when the mount
  next connected, from -56.39° at latitude 28.6° to -40° at 45° and -50.8° at -34.2°, and was exact again after going
  back. Parked there, the mount was shown at home. One saved away from home kept its angles, but for axis 1 changing sign
  across the equator. Still to do: a real fork, for where a parked one is taken to stand; a simulator starts at home.*
- [ ] **Default on the real mount** (new in 0.1.16). With a hand on the power switch, choose Default in the list beside
  **Park** on the mount's page and press **Park**: a German equatorial mount goes to counterweights down, the
  telescope looking at the pole. The Notices page, on the mount's own tab (such as **Mount 1**), says "Parked at
  Default".
  *Run in part on the Simulator (Mount 1), 2026-12-30: from 4° off home it parked at 90°/90°, and the notice says
  "Parked at Default". Still to do: the real mount.*
- [ ] **Set park here with Default chosen** (new in 0.1.16). Connect and move the mount a little. On the mount's Setup
  page, choose Default and press **Set park here**: the list has a new position, Default1 (or the next free number),
  and it is chosen; Default is still there. With a hand on the power switch, press **Park** on the mount's page: the
  Notices page, on the mount's own tab (such as **Mount 1**), says "Parked at Default1" and, with voice on, it says
  "parked at Default1". Close the server, start it and connect: the mount is shown as parked, at the angles where it
  stands.
  *Run in part on the Simulator (Mount 1), 2026-12-30, where Default1 was taken: Default2 was made at the
  mount's angles and chosen, Default stayed, and Park ended with "Parked at Default2". Still to do: a real mount, and
  closing the server.*

**The meridian**

- [ ] **Does my telescope clear the pier? (new in 0.1.16).** With a hand on the power switch, and the telescope and
  camera you use, follow "Does my telescope clear the pier?" in the help, under "GoTo side near the meridian". Does
  the mount stop in step 2 with the counterweight bar about 15° above level, and does everything clear the pier and
  the tripod? Are the steps easy to follow at the mount? Note any that is not.
  *Run in part on the Simulator (Mount 1), 2026-12-30, at 4°/s: with the arrow still held the mount stopped by
  itself 15.1° above level with **◀** and 15.2° with **▶**, each time with the notice
  that a limit was passed. The up and down arrows swung the telescope to both sides of the pole, with nothing to stop them,
  as the help says. The steps could be followed as written. Still to do: the real mount and telescope, which is the point.*

**Imports**

Do these with the clutches loose enough to stop the mount by hand, or be ready at the power switch.

- [ ] Import from GSServer on the real mount's slot and read the preview before applying: latitude, park positions and
  the selected park position.
  *Run in part on the Simulator (Mount 1), 2026-12-30: the preview gave the latitude, the four park positions and the
  selected one as they stand in GSServer's settings file. Still to do: the real mount's slot.*
- [ ] Apply, then park at each imported position in turn: the mount points where GS Server parked it.
  *Run in part on the Simulator (Mount 1), 2026-12-30, with two positions put into GSServer's settings file for a
  moment: it parked at exactly 0°/90° and 120°/60°, and at Home, 90°/90°. Still to do: the real mount.*
- [ ] With "Park at horizon" on in GS Server, the imported horizon limit parks there and does not just stop.
  *Run in part on the Simulator (Mount 1), 2026-12-30: with "Park at horizon" at the position Home and a limit of
  10°, set in GSServer's settings file for a moment, the import gave "Park at Home" and 10°. Tracking down in the west, the
  mount stopped at 9.998° and then parked at Home. Still to do: the real mount.*
- [ ] Copy Park from the simulator (or another mount) onto the real mount, then park at each imported position with a
  hand on Stop: each must be where its name says, with no cable or pier strike.

**PEC and PPEC**

- [ ] With the mount's PPEC on, **Start playback** is refused, and the other way round.
- [ ] A PEC curve that is out of step says why (new in 0.1.11). Connect with the mount not parked and a saved curve
  chosen: the note under the curve on the PEC tab begins "The mount was not parked when it connected." If the mount
  has a hand control of its own, connect parked with a curve that is in step and slew fast from that hand control:
  playback stops, and the note says the mount's step count jumped during this connection.
  *Run in part on the Simulator (Mount 1), 2026-12-30: the first note is as given. Still to do: the hand control.*
- [ ] The reason is still given at the next connection (new in 0.1.12). After the test above, park, disconnect and
  connect again: the note now says "during an earlier connection" (or "when an earlier connection was made").
  *Run in part on the Simulator (Mount 1), 2026-12-30: it said "when an earlier connection was made". Still to do: a
  mount that is still parked when it connects again; a simulator is not.*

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

- [ ] **How does my program flip? (new in 0.1.16).** Do this after the pier check in section 5. Follow "How do I know
  how my program flips?" in the help with your imaging program. Does one of its three outcomes fit what you saw, and
  does the option it names then work?
  *Run in part on the Simulator (Mount 1) with NINA 3.2, 2026-12-30, by the help's steps, with a target
  that crossed three minutes after the start: the first outcome fits. NINA told the mount to change side 2 min 41 s after
  the crossing, with 0:57:15 on the dial, and the page went from "Pier side: West" to "East". The help says to leave the
  setting then, at **Normal side, keep for small moves**, and it worked. Still to do: on a mount, after the pier check.*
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
