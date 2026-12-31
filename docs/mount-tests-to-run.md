# Tests to run by hand

Saved 2026-12-22. Made into one checklist on 2026-12-25, for release 0.1.9, from this file and from the list "To see
on screen or on a mount" that was in `OPEN-ITEMS.md`. Kept up to date as changes are made. The automatic tests cannot
cover any of these.

- `[x]` is passed, with the date and the mount. `[ ]` is not run, or run only in part: the note under it says which.
- The sections are in the order of what you need to hand: a browser, PHD2, the N100, a phone, the mount by day, the
  mount under the sky.
- If one goes wrong, send the mount's session log for that day, and say which test.

On 2026-12-31: 101 tests, 47 passed, 43 run in part, 11 not run. The 26 that had passed earlier were taken out of the
list on 2026-12-30; they and their notes are in this file's history. So are the two tests of updating from 0.1.15 with a
park position of your own called Default: the automatic tests cover the renaming. The same day six more were taken out
that repeated another test here or an automatic one, and three pairs were joined. Test with release 0.1.17 or later.

## What to do next (2026-12-31)

Release 0.1.17 holds the fixes for what was found in testing 0.1.16, with the messages and notice badge merged since.
On 2026-12-31 the list has 59 tests marked "new in 0.1.16": 34 in section 1, 11 in section 2, 1 in section 3, 5 in
section 4, 4 in section 5 and 4 in section 6. Forty-three have passed: 28 in section 1, all of section 2, the one in
section 3 and three in section 4. Sixteen are run in part: six in section 1, two in section 4, four in section 5 and
four in section 6. Two more, in section 1, are marked "new after 0.1.16": that work, on messages and the notice badge,
is in 0.1.17. Two more, also in section 1, are marked "new after 0.1.17": the support skill for Claude and its help,
which need a build later than 0.1.17. These steps start with what could move a mount wrongly, not at the head of the
list.

1. **Install 0.1.17.** Run the check at the end of each fault report, and then the four tests in section 1 that
   waited on a fix: the page in the Day theme (two), a tour card over the field it speaks of, and the mount API from
   Windows PowerShell.
2. **At the desk** (section 1): nearly done. Besides those four, these are open: a restart on a mount that keeps its
   position, the GoTo line typed on another computer, listening to the flips tour, the two tests marked "new after
   0.1.16" and the two marked "new after 0.1.17". NINA tells the mount to change side for its flip, which works with
   every option tried (all but **Shortest move**).
3. **At the mount, by day** (section 5): "Does my telescope clear the pier?", with a hand on the power switch, then
   the other entries there marked "new in 0.1.16".
4. **Under the sky** (section 6): "How does my program flip?", then the two tests of a NINA flip. Send the session logs.
   The new drift alignment entry there can be done the same night.
5. **Last, the phone** (section 4), and the test in section 5 that ends NINA with phone alerts on.
6. **Report what you see as you go.** Each result is recorded here with its date. Fixes are released together when you
   ask; a fault that could drive a mount into the pier or the tripod is worth releasing at once.

## 1. At the desk: the browser and the desktop window

No mount is needed. A simulator slot will do.

- [x] **Menu Items (new in 0.1.16).** Open two windows, a browser and the desktop window. In Server Settings, under
  **Menu Items**, untick **Logs** and **GS Mount 3** and press **Save settings**. Both go from the menu in both
  windows without a reload, with the menu folded and open. Type `/logs` after the address in the browser: the page
  opens. Tick them again and save: both are back in both windows.
  *Passed, 2026-12-30, first in two browser tabs, with **GS Mount 1** in place of GS Mount 3, which was already unticked:
  both entries went from both tabs within a second and came back the same way, and `/logs` opened by its address. Then
  in the desktop window: both went and came back without a reload, with the menu folded and open.*
- [x] **A hidden mount that is connected (new in 0.1.16).** Under **Menu Items** untick a simulator mount and save. Open
  a second window and leave it on another page. Connect the mount from its page, which its name on the Overview page
  opens: it comes into the menu of both windows within a few seconds, without a reload. **STOP ALL MOUNTS** stops it
  while it moves. Disconnect it: it goes from both menus within a few seconds, and its row on the Overview page stays.
  Tick it again and save.
  *Passed on the Simulator (Mount 1), 2026-12-30, in two browser tabs: it came into both menus within about 3 seconds
  of connecting and went about 2 seconds after disconnecting; its row on the Overview page stayed. On 2026-12-31,
  with the mount hidden and slewing at about 4°/s, and mount 6 not connected, **STOP ALL MOUNTS** on the Overview page
  asked "Stop all mounts?"; it was at rest within 0.3 second of **Stop**, and tracking was off.*
- [x] **Tours with items hidden (new in 0.1.16).** Under **Menu Items** untick **Logs** and save. Start the tour of the
  Logs page from the **Tour** button: it still opens the page and runs to its end. Tick it again and save.
  *Passed, 2026-12-30, started from the Sites page: all nine cards. Seen beside it: the Logs page says "newest first", but
  a saved log is listed oldest first, as the tour's last card says ("The newest are last").*
- [x] **The Menu Items card on a narrow page (new in 0.1.16).** Open Server Settings in a browser window made as narrow
  as a phone, then in a wide one with the left menu folded. In both, the card's twelve boxes and their words are whole,
  nothing overlaps, and the **?** opens its note where it can be read. Do it in French too, which has the longest words.
  *Passed 2026-12-30, in English and French, 375 pixels wide and 1024 wide with the menu folded.*
- [x] **The help and the menu's tour (new in 0.1.16).** In the help, "Server settings and logs" has **Menu Items**,
  "Finding your way" lists the menu's entries as they are in the menu, and "Setup wizard" says what to do when Overview
  is not in the menu. In the desktop window untick **Overview** and save. The tour of the window still runs, and its
  step on the menu is true of what you see. As the help says, the window has no address line and nothing in it but the
  setup wizard's **Cancel** leads to the Overview page; tick **Overview** again and save, and its menu entry opens it.
  If you read German, French, Italian or Chinese, look at one of them too.
  *Passed 2026-12-30: the three help topics say what they should, in English. In the desktop window without
  **Overview** the tour ran to its end, its step on the menu true ("To start with, the menu has Overview"); the wizard's
  **Cancel**, then **Discard**, led to the Overview page; ticked again, the entry opened it. Seen beside it: the wizard's
  guide card lies in front of the question "Discard what the wizard has so far?" and covers its buttons in a narrow window.
  See `bug-wizard-card-covers-question.md`. In German, in a browser: the three topics and the tour's step on the menu
  say the same and name the entries as the menu does. In both languages the help begins by saying that the Simulator is
  the only mount driver, though SkyWatcher can be chosen. The German tours say "Polar" for the tab "Polausrichtung".
  See `bug-help-driver-and-tab-names.md`.*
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
- [x] **Default on the Setup page** (new in 0.1.16). Connect a simulator mount and open its Setup page. Set both limits
  to **Park** and the watchdog's **Then** to **Park the mount**. Default is first in the Park card's list. In the
  limits' **Park at** lists it comes right after "Choose a position", and in the watchdog's right after "The selected
  park position". Each shows its degrees, and Default's row has no Edit or Delete. Choose Default in both limits' lists.
  Add a position called Roof with angles unlike where the mount stands, choose it in the Park card and press **Save
  settings**. Then choose Default in the Park card without pressing **Save settings**, and press **Set park here**:
  Default1 appears and is chosen, and Roof has the angles it had.
  *Passed on the Simulator (Mount 1), 2026-12-30. A Default1 was there already, so the new position was Default2.*
- [x] **Default on the mount's page** (new in 0.1.16). Use a simulator set to German equatorial, with one saved park
  position well away from 90° / 90°, and connect. The list beside **Park** has "Default (90° / 90°)" first. Choose the
  saved position and press **Park** (answer the question if one is asked): the mount goes there. **Unpark**, choose
  Default and press **Park**: the mount moves to 90° / 90°. **Unpark** and press **ReSync**: "Sync to park position:
  Default" is right after "Sync to Home position", with X 90° and Y 90°. Press **Cancel**. Change the pages' language to
  Deutsch: the list and the ReSync dialog (**Neu abgleichen**) still say "Default".
  *Passed on the Simulator (Mount 1), 2026-12-30, in English and Deutsch.*
- [x] **Watchdog with only Default** (new in 0.1.16). On a simulator mount's Setup page, set any limit that parks to
  another action and press **Save settings**. Look at the saved park positions and delete any that are listed. Set the
  watchdog's **Then** to **Park the mount**. With "The selected park position" chosen, the card says "No park position
  is saved, so tracking is stopped instead. To have the mount parked, choose Default here or save a position." Choose
  Default: that note goes.
  *Passed on the Simulator (Mount 2, a fork), 2026-12-30. The note comes back with "The selected park position".*
- [x] **The setup wizard offers Default** (new in 0.1.16). Run the wizard on a mount that is not set up, as a simulator
  and a German equatorial. In step 3 the "Park position" list has "Default (90° / 90°)" first, and "Park at home" is
  chosen. Choose Default, tick "My mount is in this position" and go on. In step 4 set "At the horizon limit" to "Park":
  a list "Park at" shows, with Home chosen and Default first. Choose Default. The summary reads "Park position: Default"
  and "At the horizon limit: Park: Default". Press **Finish**. The mount's Setup page shows Default as the park position
  and for the horizon limit, and Home among the saved positions.
  *Passed on the Simulator (Mount 2, not set up before), 2026-12-30. Seen when clearing the mount afterwards: with **Driver** at
  Not configured and saved, the Setup page shows Simulator there again once it is loaded anew, though the mount is not set
  up.*
- [x] **The setup wizard leaves a mount at Default alone** (new in 0.1.16). On a simulator mount with a saved position,
  choose Default on the Setup page and press **Save settings**. Disconnect the mount: the wizard refuses a connected
  one. Go through the wizard, change nothing but the tick "My mount is in this position", and press **Finish**: the
  Setup page still has Default chosen and the saved position is still there. Start the wizard again, choose another
  "Alignment" in step 1 and go on to step 3: Default is chosen there too. Press **Cancel** and then **Discard**:
  finishing with another alignment would delete the saved positions.
  *Passed on the Simulator (Mount 1), 2026-12-30. The limits warning in step 4 had to be ticked too.*

**GoTo side near the meridian (new in 0.1.16)**

Use a simulator slot set to German equatorial, connected and unparked. Unless a test says otherwise, on its Setup page
under **Limits**: both flip angles 15°, **Limits On** ticked, **Meridian tracking limit** 0°, **Keep clear of the
meridian limit by (min)** 10 and **At the meridian limit** at **Stop tracking**. After a test with **Meridian test**
press **Find home**: the test moves the mount without slewing it. From release 0.1.17 the button shows
only with **Show developer options** ticked under **Settings**.

- [x] **The help and the tours, read as a new user (new in 0.1.16).** Do this one first, before you try the setting.
  Read the help's section "GoTo side near the meridian" from its start, then take the tours "How the Setup page works"
  and "How meridian flips work" from the **Tour** button. For each of these users, say which option they should pick:
  one who only observes by eye; one whose program flips the mount; one whose program sends the same GoTo again; one
  who does not know. You should be able to answer after each of the three on its own, with the same answers. Note
  every word or sentence you had to read twice.
  *Passed, 2026-12-30.*
- [ ] **The help section on the screen (new in 0.1.16).** In a mount's Setup press the "?" beside **GoTo side near the
  meridian**, then **More in the help**: the help opens at that section. Look at it in each theme, and in a window as
  narrow as a phone: both pictures are whole and their numbers can be read and match the lists under them, and no list
  or note runs over the edge.
  *Run in part on the Simulator (Mount 1), 2026-12-30, with a fault: in **Day** the page stays black, so its dark text
  cannot be read. `handcontrol.css` sets `html, body` to #050505 on every page, over the theme's colour in `app.css`;
  without that rule Day is right. In Dark, Dusk and Night, and as narrow as a phone (in Dark), all is as it should be.
  A background of your own is not used either: dark colours of your own read well on the black, light ones have the
  same fault as Day. See `bug-day-theme-background.md`. Still to do: Day and light colours of your own once it is fixed,
  and the second picture in full in your own colours.*
- [x] **The Setup fields (new in 0.1.16).** Under **Limits** choose each option of **GoTo side near the meridian** in
  turn: the sentence under the list changes with it. **Keep the side for moves under (°)** shows only with **Normal
  side, keep for small moves**. Set it to 3: the sentence names 3°. Set both flip angles to 0: the list and that box
  are greyed, and a line says the setting has no effect. Put 15 back, save and load the page again: what you chose is
  there. Change the mount type to a fork: the setting and **Keep clear of the meridian limit by (min)** are gone. Do
  not save that. Look at the card in one other language too.
  *Passed on the Simulator (Mount 1), 2026-12-30: all as described, the fork and German too.*
- [x] **Meridian test: which side each option takes (new in 0.1.16).** If your site is nearer the equator than about
  40°, first set **Lowest altitude (°)** to **No limit**. For each option: choose it on the Setup page and save, press
  **Meridian test** on the Actions card (the last button), choose the park and the target, and press **Set up the
  test**. The position jumps, tracking is on, nothing slews, and the GoTo dialog is open and filled in. Read its line,
  press **Slew** within a minute, and compare where the mount ends with this:

  | Start, target | Keep current side | Normal side; and keep for small moves | Shortest move |
  | --- | --- | --- | --- |
  | West, 10 min east | Down, West | Down, West | Up, East, turns over |
  | East, 10 min east | Up, East | Down, West, turns over | Down, West, turns over |

  "Down" and "Up" are the counterweight, "West" and "East" are **Pier side**. The dialog's line said the same
  before the slew.
  *Passed on the Simulator (Mount 1), 2026-12-30: all 8 cases, and the dialog's line was right each time. Find home was
  not pressed between them.*
- [x] **Meridian test: crossing the meridian (new in 0.1.16).** With **Keep current side**, choose the park on the west
  side and **Target 2 minutes east: it crosses while you watch**, and press **Slew**. The mount ends with the
  counterweight down. Watch for about three minutes: the counterweight passes level and goes up, and **Pier side**
  stays West. The session log has a `MeridianTest` line and a `GotoSideDecision` line.
  *Passed on the Simulator (Mount 1), 2026-12-30, with Flip Angle West at 3°, not 15°: it was run together with the
  warning that no flip has come.*
- [x] **Meridian test: when it is not offered (new in 0.1.16).** The button is greyed while the mount is parked or
  slewing. It is not there on a fork or altazimuth simulator, nor on a real mount's page. With **Lowest altitude (°)**
  at 0 and a site nearer the equator than about 40°, the park on the east side is refused with a message that says to
  start at the west one or lower that limit, and the mount has not moved.
  *Passed. On the Simulator (Mount 1), 2026-12-30: greyed while slewing and while parked, and the east park refused
  in the dialog without moving. The pop-up for that shows a raw error name, "InvalidOperationException". On a connected
  fork (Mount 2, Simulator) the button is not there. On mount 6, a real Sky-Watcher,
  connected at home on 2026-12-31, it is not there either: the other buttons of the Actions card are. Nothing was moved.*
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
  line first appears. Still to do: typing on another computer.*
- [x] **A GoTo keeps clear of the limit (new in 0.1.16).** Set **Flip Angle West of meridian (°)** to 1 and the option
  **Keep current side**, and save. Set up **Meridian test** with the west park and the target 2 minutes east: the line
  in the dialog says the GoTo will end with the counterweight up, and that the mount will turn over, because the other
  side would reach the meridian limit too soon. Press **Cancel**, set **Keep clear of the meridian limit by (min)** to
  0, save and set the test up again: now it says the counterweight will be down.
  *Passed on the Simulator (Mount 1), 2026-12-30.*
- [x] **A flip just past the west limit (new in 0.1.16).** Set **Flip Angle West of meridian (°)** to 0, **Meridian
  tracking limit** to 1°, **Keep clear of the meridian limit by (min)** to 0 and the option **Keep current side**, and
  save. Set up **Meridian test** with the west park and the target 2 minutes east, and press **Slew**. About three
  minutes later, when the counterweight is just above level, **Flip SoP** has its thumbs-up: press it and confirm, and
  the mount turns over onto the same target, counterweight down. Do it again without flipping: about six minutes after
  the target was set the limit stops the mount, and **Flip SoP** is then refused in words.
  *Passed on the Simulator (Mount 1), 2026-12-30: flipped at 180.17°; without a flip, stopped at 181.00°. The pop-up for
  the refused flip shows a raw error name, "InvalidOperationException", and Flip SoP asks "Accept to flip mount" before
  it refuses.*
- [x] **PEC: too little time before the limit (new in 0.1.16).** On the Setup page, under **Visible tabs**, tick
  **PEC** and save: the tab is off to start with. Set **Flip Angle West of meridian (°)** to 3 and the option **Keep
  current side**, save, set up **Meridian test** with the west park and the target 2 minutes east, and press **Slew**.
  When the counterweight is up, open the PEC tab, choose **Simulator's own error** with **Worm turns** at 3 (set on the
  back of the card), and press **Start capture**: the question gives the minutes to the meridian limit and the minutes
  needed, and has three buttons. Look at it in a narrow window too. Press **Counterweight down first**: the mount turns over onto the same
  target and no capture starts. Press **Start capture** again: the meridian is not spoken of. Do it once more with
  **Limits On** unticked: no word of the meridian and no third button. Last, tick it again, set **Worm turns to
  capture** to 1 and set the mount up once more. As soon as the counterweight is above level press **Start capture**:
  the meridian is not spoken of. Leave the question open for five minutes: nothing in it moves or appears. Press
  **Cancel** and **Start capture** again: the warning and the third button are there.
  *Passed on the Simulator (Mount 1), 2026-12-30: 11 min to the limit and 23 needed with three worm turns; 6 and 9 with
  one, after the five minutes. No capture was run.*
- [x] **A flip stopped half way (new in 0.1.16).** For each option: set up **Meridian test** with the west park (the
  east one for **Shortest move**) and the target 2 minutes east, press **Slew**, wait until the counterweight is above
  level, press **Flip SoP** and confirm, and in mid-swing press **Abort**, the middle button of the hand control. Then
  **Find home**, turn tracking on, and send the GoTo to the same target again: the mount ends with the counterweight
  down under every option.
  *Passed on the Simulator (Mount 1), 2026-12-30, under all four options.*
- [x] **The Setup tour with every card folded (new in 0.1.16).** Fold every card of the Setup page and start "How the
  Setup page works": at the step on the GoTo side the card **Limits** opens and the field is lit. Load the page again:
  the card is still open. With **Normal side, keep for small moves** saved there is a step on the small move; with
  another option it is passed over.
  *Passed on the Simulator (Mount 1), 2026-12-30: 20 steps with that option, 19 with **Keep current side**.*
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
  a third of "Limits" and "Saving"; flips tour: none. See `bug-tour-card-covers-field.md`. Still to do: again once it is
  fixed.*
- [x] **The wizard's question on meridian flips (new in 0.1.16).** Disconnect the simulator and run the setup wizard on
  it, with the option at **Keep current side**. On the Limits step **No** is marked, with a sentence under it. Press
  **Yes**: the sentence changes and names 5°. The "?" leads to the help's section. The summary says "Normal side, keep
  for small moves"; press **Finish**, and the Setup page says the same. There choose **Normal side** and save, and run
  the wizard again without touching the question: neither answer is marked, a sentence says that “Normal side” is set
  and stays unless you press Yes or No, and it is still set after **Finish**. With the alignment set to a fork the
  question and the summary's line are gone. Look at the step in Italian, in Chinese and in a window as narrow as a
  phone. In a low window the guide card scrolls and its buttons can be reached.
  *Passed on the Simulator (Mount 1), 2026-12-30, in English, Italian and Chinese, 375 pixels wide too, and 300 high in
  English. The fork was looked at and discarded, not finished. Noticed on the way: step 1
  shows the mount model as "Another model" while the summary says EQ6-R, which is what is saved. **Finish** stores the
  guide rates rounded (0.002089), so the Setup page then shows "49.9991 %" in place of 50 %.
  See `bug-wizard-model-guide-rates.md`.*
- [x] **The tracking limit imported from GSServer (new in 0.1.16).** In GSServer's **Limit Options** set **Tracking
  Limit (deg)** to 15, the highest its list offers, and tick **Turn off tracking** or **Park** for the same limit;
  with both off GSServer does nothing there and no tracking limit is imported. On a simulator's Setup page press
  **Import settings**, then **Import from GSServer**. Under **Limits** the preview has a line "Tracking past the
  limit" that ends in 15, and a line "At the meridian limit" that ends in "Stop tracking" or in "Park at" and the
  position's name. No note says that the tracking limit is more than GS.Mounts allows. With only **Park** and
  **Limits** ticked press **Apply selected**: **Meridian tracking limit** is 15°, and **At the meridian limit** and its
  park position are those of GSServer (a position called Default there is Default1 here, or the next free number). A
  value over 15 cannot be chosen on GSServer's page; a settings file that holds one is imported as 15°, with a note, and
  an automatic test covers that.
  *Passed on the Simulator (Mount 1), 2026-12-30: the preview read this computer's GSServer 1.2.3.5. With both of
  GSServer's meridian options off it offers no tracking limit, and says that GSServer does nothing at its meridian limit
  and that this mount's own choice is left as it is. Then with 15, set in GSServer's settings file for a moment, not on
  its page: both lines were right, "Stop tracking" with **Turn off tracking** and "Park at Default1" with **Park**, and
  no note about the tracking limit. **Park** was applied: 15°, and park at Default1.*
  *Seen beside it: **Undo import** works straight after an import, but not once the mount has parked: "GS Mount 1's
  settings have been changed since this import, so it is not undone". Nothing but parking had happened, and the help
  says the undo is there until the panel is closed. After an unpark it works again. See `bug-undo-import-after-park.md`.*
- [x] **A program's flip, and the log (new in 0.1.16).** Connect your imaging program to the simulator and choose
  **Normal side, keep for small moves**. Set up **Meridian test** with the west park and the target 2 minutes east,
  and press **Slew**. After the crossing have the program do its flip, and note what happens. If it tells the mount to
  change side, the mount turns over once, and in the session log `SideOfPierRequest`, `SideOfPierChanged` and
  `SideOfPierResult` follow each other with the same number, the last saying that the flip was completed. If nothing
  turns and there is no `SideOfPierRequest`, though the program says that it did its flip, it sends the GoTo again:
  that is not a fault. Choose **Normal side** and try again: the mount turns over at the GoTo. Make a support package:
  it holds `GotoSide.txt`, with the settings line and the latest choices of side.
  *On the Simulator (Mount 1), 2026-12-30, with a PowerShell script as the program. Asked to change side after
  the crossing, the mount turned over once; the three log lines came in order with the same number, the last "completed".
  With **Normal side** the same GoTo sent again turned it over. The package holds `GotoSide.txt` as described.*
  *Passed with NINA (3.2) the same day, by a sequence with its Meridian Flip trigger and no camera, so without centring. NINA
  tells the mount to change side: about a minute after the crossing, as set, it turned tracking off, turned it on again
  a few seconds later, and set the side of pier. The three log lines came with the same number, "completed" after 48 seconds,
  and the mount turned over once. NINA then sent the GoTo to the target, and the mount stayed on the new side. It went
  the same way with **Normal side** and with **Keep current side**.*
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
  went up by one and down again. See `bug-mountapi-powershell.md`. Still to do: the PowerShell lines once that is fixed,
  and a program of your own.*

**A site changed by a program (new in 0.1.16)**

- [x] **A site pushed by a program (new in 0.1.16).** With the simulator on a saved site, send a site more than 50 km
  away from a planetarium or imaging program. The mount's page says at once "Site changed by ASCOM client …; now Site
  (date time)" and the mount turns amber. About 5 seconds later the notice also says how many km it is from the site
  before. Press **Go back**: Setup shows the saved site again, the notice is gone and stays gone, and this no longer
  makes the mount amber.
  *Passed on the Simulator (Mount 1), 2026-12-30, with a script as the program and a site 141 km away. The amber shows
  on the Overview page, and went about 30 seconds after **Go back**.*
- [x] **A pushed site that is a saved one (new in 0.1.16).** Send the values of another saved site, its elevation too,
  or use two saved sites of the same elevation. About 5 seconds later the notice says that the mount uses that site,
  Setup shows it chosen, and the mount is no longer amber because of it.
  *Passed on the Simulator (Mount 1), 2026-12-30: from a pushed site, a script sent the values of Launch Complex 39.*
- [x] **The notice comes back with a warning (new in 0.1.16).** Send a site more than 50 km away and close the notice
  at once: it comes back with the distance. Close it again: it stays closed.
  *Passed on the Simulator (Mount 1), 2026-12-30.*
- [x] **Save as new site, a taken name (new in 0.1.16).** First save a pushed site as a new site. Then in a mount's
  Setup choose Custom, type the name of a saved site of the form "Site (12-29 16-42-05)" and press **Save as new
  site**: the new site has " (2)" after its name.
  *Passed on the Simulator (Mount 1), 2026-12-30.*
- [x] **The notice in a low window and in each language (new in 0.1.16).** Send 0, 0, so that there are several
  warnings, and make the window low: the button is last and can be reached and pressed. In German, French, Italian and
  Chinese it fits, and the setting is named as Setup names it.
  *Passed on the Simulator (Mount 1), 2026-12-30, in a window 300 pixels high in English and 400 in French, and in all
  five languages at full height. Noticed on the way: in Chinese, when a new notice arrives, the menu's word for Notices
  turns into the English "Notices" until the page is loaded again. It did so both times.
  See `bug-menu-notices-language.md`.*
- [ ] **The help on a changed site (new in 0.1.16).** In a mount's Setup press the "?" beside **Let applications change
  the site**, then **More in the help**: the help opens at "Observing sites". Its list under that setting says what
  you saw in the tests above. The list of six stands indented under the setting's bullet, and reads well in each
  theme.
  *Run in part on the Simulator (Mount 1), 2026-12-30: it opens at the right place, the six are indented and agree with
  the tests above. It reads well in Dusk and Night, but not in **Day**: the same fault as under "The help section on
  the screen". It reads well in Dark and in dark colours of your own; light ones have the same fault as Day. Still to do:
  Day and light colours of your own once it is fixed.*
- [ ] **Messages at the foot close by themselves (new after 0.1.16).** On a simulator mount's **Setup** page press
  **Save**: "Saved" goes from the foot by itself after 15 seconds. Press **Save**, and again 10 seconds later: it then
  has its whole 15 seconds. Under **Notices**, set **Close messages after (seconds)** to 0 and save: it stays until you
  close it. Set 5 and save: it goes after 5 seconds. Set 5 on the Notices card of **Settings** too, and save the
  settings. With 5 set, press **Create support package** on the Overview page, and on **Sites** delete a site that a
  mount uses: the file's place and the question both stay until you close them.
- [ ] **The badge counts what you are looking at (new after 0.1.16).** With two simulator mounts, cause a critical
  notice or an error on each, for example by setting a limit close to where the mount stands and nudging past it. On
  mount 1's page the badge at the top counts mount 1's unread notices only, the same number as on its tab of the
  Notices page; press it: the Notices page opens on that tab. Choose mount 2's tab: the badge follows. On the Overview
  page it counts both, as the menu does. Open mount 2's **Hand control** in its own window: its badge counts mount 2
  only, and pressing it opens mount 2's tab in the main window. Stay on mount 1's page and cause a new critical notice
  on mount 2: it pops up in the corner there, and mount 1's badge does not count it. Mount 1's **Setup** has no tick
  for Information.
- [ ] **The support skill in Claude (new after 0.1.17).** Add `gs-mounts-support.zip` to Claude as the help under
  **Support skill for Claude** says. Until a release has it, make the zip by compressing the folder
  `skills\gs-mounts-support`. Each in a new chat: ask how to connect a mount, naming neither the model nor the cable (it
  asks for both before giving steps). Ask the same for an EQ6 Pro on USB (a short list with the names as they are on
  screen, none from EQMOD or SynScan). Paste the lines of a session log where a limit stopped a mount (it quotes them
  and gives the fix). Attach a screenshot of a mount's **Setup** page (it names the cards and settings rightly). Ask how
  to set a dew heater (it says that is not covered and what to send the forum, without asking for logs). Claude should
  use the skill without being told to.
- [ ] **The help on the support skill (new after 0.1.17).** Open **Help**: **Support skill for Claude** is the last line
  of the contents, and pressing it goes to the section, which has four numbered steps. In a browser, **releases page**
  opens the releases on GitHub in a new tab; in the desktop window it opens in your web browser and the window stays on
  the help. Change the language: the section is there in each. Look at it in **Day** and **Night**.

## 2. At the desk, with PHD2 and the simulator

The tests below use one setup. PHD2's simulator has no polar error setting, so its Dec drift stands in for one. In
PHD2 choose the camera Simulator, the mount On-camera and the GS Mount as aux mount; fill in the focal length and the
pixel size; turn on the server (Tools, Enable Server). In the camera simulator's settings set Stars 1 and Dec drift
2.62. In PHD2's settings set Minimum star HFD 1.0. Calibrate near Dec 0. If PHD2 will not let you change Dec drift
while it guides, press Stop in PHD2 first. Put Dec drift back to 2.62 after each test that changes it.

- [x] **The message bar says what to do next, and names the knob (new in 0.1.16).** With no stage run, the bar under
  **Azimuth** and **Altitude** is yellow with an arrow and says "Press Start azimuth to begin", and **Start azimuth**
  has a heavy edge and a small arrow head. Press it: "Press Slew if nothing is in the way", and **Slew** is marked.
  Press that: the bar is blue with an hourglass, no button is marked, and it says in turn "Slewing to the star", "PHD2
  is taking a new picture and finding a star", "PHD2 is settling on the star" and "Measuring the drift". With the
  result it is yellow, **Measure again** is marked, and it says "Turn the azimuth knob a little, either way, then
  measure again". Set Dec drift to 1.3, which stands in for turning the knob, and press **Measure again**: about 5′,
  and "keep turning the azimuth knob this way". Set it to 3.5 and measure again: about 13′, and "turn the azimuth knob
  the other way". In the altitude stage it is the altitude knob. Look once in the Night theme: all is red, and the
  icon and the words still tell the kinds apart.
  *Passed on the Simulator (Mount 1) with PHD2 2.6.14, 2026-12-30: every message, colour and marked button as
  described. Dec drift 2.62 gave 10.1′, 1.12 gave 4.3′ and "keep turning the azimuth knob this way", 3.62 gave 13.8′ and
  "turn the azimuth knob the other way". (PHD2 was worked from another program, which moves Dec drift in steps of 0.5.)
  The altitude stage names the altitude knob. In Night all is red and the icons still differ. Above about 10′ the bar
  also says "Large error: use the pole-star clock first."*
- [x] **Guiding stopped in PHD2 (new in 0.1.16).** Start azimuth and slew, and while the bar says "PHD2 is settling on
  the star" press Stop in PHD2: the bar is red with a cross and says "Azimuth: the stage has stopped" and "Guiding was
  stopped in PHD2. Press Start azimuth to try again." No other star is tried. In the altitude stage it names **Start
  altitude**. Run azimuth again and press Stop in PHD2 during the measurement: now the bar is orange, with "Paused:
  nothing will move" and "Guiding was stopped in PHD2. Start it again to carry on." Start guiding in PHD2: the
  measurement starts again from the beginning.
  *Passed on the Simulator (Mount 1) with PHD2 2.6.14, 2026-12-30: red in both stages, each naming its own button, and
  no other star tried; orange during the measurement, which started again from 0 of 180 s.*
- [x] **A star that will not settle is given three tries (new in 0.1.16).** On the back of the card set **Settle:
  within (px)** to 0.1 and **Settle: timeout (s)** to 15, and save. Start azimuth and slew. When the time is up the
  bar says "Finding a star again" and "PHD2 has not settled on a star yet. This is try 2 of 3.", and then the same
  with try 3 of 3. After that it is red: "PHD2 tried 3 times and could not hold a star steady. Focus the guide camera
  or lengthen the exposure in PHD2, then press Start azimuth to try again." Under it, in small print, is PHD2's own
  reason. Start once more and press **Stop** during the second try: the stage ends at once. Put both settings back
  (1.5 and 60).
  *Passed on the Simulator (Mount 1) with PHD2 2.6.14, 2026-12-30: tries 2 and 3 about 20 s apart, then red, with
  "PHD2 did not settle: timed-out waiting for guider to settle; Star lost - low HFD" in small print. **Stop** in the
  second try ended the stage in half a second.*
- [x] **The star is found in a picture from after the slew (new in 0.1.16).** Set PHD2's exposure to 10 s and leave it
  looping. Start azimuth and slew: the bar says "PHD2 is taking a new picture and finding a star" for about two
  exposures before PHD2 settles. In the mount's session log, "the picture came after" stands between the end of the
  slew and "to PHD2: find_star". Press **Stop**, start again, and press Stop in PHD2 as soon as the bar says that it
  is taking a new picture: within a minute the bar is red and says "PHD2 took no new picture. Check that its camera is
  connected, and do not press Stop in PHD2 while a star is being looked for. Then press Start azimuth to try again."
  If the stage goes on instead, look in the mount's session log for "PHD2 refused to loop": PHD2 was then still ending
  its own stop, and the stage asked it once more after the wait, as it is meant to; press Stop in PHD2 again during
  the second wait to see the red message.
  Put the exposure back.
  *Passed on the Simulator (Mount 1) with PHD2 2.6.14, 2026-12-30: 20 s for the two exposures, and the log's lines are
  in that order. With Stop pressed in PHD2 the red message came after 45 s. "PHD2 refused to loop" was not met.*
- [x] **As near as can be measured (new in 0.1.16).** Set Dec drift to 0 and run azimuth: "Azimuth is done", and "Press
  Start altitude next." If it is not done at once the figure is noisy: press **Measure again**. Run altitude, with
  **Altitude target height (°)** at 20 and no horizon profile: the bar says "As near as this can measure: press Stop
  or Measure again", with neither button marked and no way to turn (if the refraction figure is under 2′ the stage
  says Done instead). Press **Stop**: the box says "As near as can be measured", and the bar is green with "Azimuth
  and altitude are done" and "Turning the altitude knob can move azimuth a little. Press Start azimuth once more to
  check it." Run altitude to the same place again, and this time slew the mount away instead of pressing **Stop**: the
  box says the same, with no red message.
  *Passed on the Simulator (Mount 1) with PHD2 2.6.14, 2026-12-30, with Dec drift 0.12 in place of 0: azimuth 0.5′, done
  at once; altitude 0.6′ and 0.4′, with refraction given as 3.3′. **Stop**, and slewing away with **Find home**,
  both ended green.*
  *Its altitude half again, on the Simulator (Mount 1) with PHD2 2.6.14, 2026-12-30: with azimuth done and an altitude
  error of 3.0′, under the 3.3′ for refraction, the bar, the box after **Stop** and the request for one more azimuth run
  were as described. Still to be seen on a mount.*
- [x] **A stage leaves PHD2's calibration alone (new in 0.1.16).** Make PHD2 calibrate again (if it is guiding, press
  Stop in PHD2, loop and choose a star first; then hold Shift and click Guide), and while it does press **Start
  azimuth**: the bar is red and says "PHD2 is not calibrated yet, and GS.Mounts never asks it to calibrate. Calibrate
  it in PHD2, or let it finish, then press Start azimuth to try again." PHD2 finishes. Calibrate again the same way at
  three more moments: when the card asks about the slew, then press **Slew** (the same words, and the mount does not
  move); with a result showing, then press **Measure again** (the same words); with a result showing, then press
  **Stop** (the stage ends). Each time PHD2 finishes its calibration. Calibrate once more at the end, with no stage
  running: PHD2's Dec guiding was off for the last two.
  *Passed on the Simulator (Mount 1) with PHD2 2.6.14, 2026-12-30: at all four moments the words are right, the mount
  stayed where it was and PHD2 finished its calibration. Calibrated once more at the end. PHD2 was told to calibrate
  through its server, not with Shift and Guide.*
- [x] **PHD2 back without a calibration (new in 0.1.16).** First untick **Auto restore calibration** in PHD2's
  Advanced Settings: with it on, PHD2 loads its last calibration again when its equipment connects, even one that was
  cleared, and the stage goes on without the message below. Run azimuth to a result. In PHD2 press Stop, clear its
  calibration (Tools, Modify Calibration, Clear Calibration Data), close it, start it and connect its equipment. The
  bar is orange, "Paused: nothing will move", and once PHD2 is back it says "PHD2 is back, but it is not calibrated
  yet. Calibrate it in PHD2 with the mount left where it points: slewing it ends the stage. The stage goes on by
  itself when PHD2 is calibrated." PHD2 does not loop or guide by itself, and its Dec guide mode is your own, not Off.
  Calibrate it: when PHD2 is guiding, **Measure again** can be pressed. Put **Auto restore calibration** back.
  *Passed on the Simulator (Mount 1) with PHD2 2.6.14, 2026-12-30: the orange text, PHD2 left still, its Dec guide mode
  Auto, and the stage went on by itself once PHD2 was calibrated. Run before the step
  about **Auto restore calibration** was added: instead, the calibration was cleared again right after connecting. With
  that setting unticked the test has not been run.*
- [x] **Park during a stage's slew (new in 0.1.16).** Have **Park** at hand on the mount's page in a second window, and
  the mount well away from the star, so that the slew takes a while. Press **Start azimuth**, then **Slew**, and while
  the bar says "Slewing to the star" press **Park**: the mount goes on to its park position and is parked. The bar is
  red and says "Azimuth: the stage has stopped" and "The mount slewed, flipped, moved or stopped tracking, so the
  measurement was ended. Check that it is tracking and that nothing else moves it, then press Start azimuth to try
  again." Before, the mount stopped, was not parked and went on tracking.
  *Passed on the Simulator (Mount 1) with PHD2 2.6.14, 2026-12-30: parked at Park Home, tracking off, and the red text.*
- [x] **PHD2 already looping at Measure again (new in 0.1.16).** Run azimuth to a result. In PHD2 press Stop and then
  Loop, and press **Measure again**: the bar says "PHD2 is taking a new picture and finding a star", "PHD2 is settling
  on the star" and "Measuring the drift", and a new result comes. It has gone wrong if the bar is red and says
  "Azimuth: the stage has stopped" with either "PHD2 could not do what it was asked: …", where PHD2's own words may
  be that it could not start looping, or "PHD2 took no new picture. …". Do it once more with only Stop pressed in
  PHD2, not Loop: it measures again too.
  *Passed on the Simulator (Mount 1) with PHD2 2.6.14, 2026-12-30: a new measurement began both times, after Stop and
  Loop and after Stop alone. The second ran to its result; the first was used for the test of stopping PHD2.*
- [x] **The session log tells a stage's story (new in 0.1.16).** After the tests above open the mount's session log for
  the day. Each stage has its settings, each phase, the slew with where the mount was before and after, what PHD2 was
  asked and answered ("to PHD2:", "PHD2 answered"), a line about every 10 seconds of a measurement, and why the stage
  ended. It does not name the computer PHD2 is on.
  *Passed on the Simulator (Mount 1) with PHD2 2.6.14, 2026-12-30: all of it is there, and the computer's name is not in
  any of the drift lines ("on this computer").*
- [x] **A drift stage with too little time before the limit (new in 0.1.16).** This is seldom met. Set **Coordinates**
  on the Setup page to **J2000**, both **Flip Angle West of meridian (°)** and **Meridian tracking limit** to 0, and
  save. J2000 counts only from the next time the mount connects: disconnect PHD2's equipment, then the mount, and
  connect both again. The mount must start on pier side **West**: turn tracking on, press **Start altitude** and
  **Slew**, and press **Stop** when it has arrived in the east. With PHD2 guiding press **Start azimuth**, and **Slew**
  if it asks. If the star comes out just short of the
  meridian, the bar is red and says "The star reaches the meridian limit in … min, before the measurement would end",
  with what to do; the mount does not move and PHD2 goes on guiding. If the stage goes on to measure instead, its star
  had time enough: nothing is wrong. Put the three settings back, and
  disconnect and connect once more.
  *Passed on the Simulator (Mount 1) with PHD2 2.6.14, 2026-12-30: "The star reaches the meridian limit in 1 min, before
  the measurement would end: the stage can take 4 min", the mount still and PHD2 guiding on. From pier side East, and
  before J2000 counted, it went on to measure.*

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
- [x] **ConformU with every GoTo side option (new in 0.1.16).** This one is not the load test, and it registers the
  server: use a computer where GS Mounts is not installed and `C:\ProgramData\GreenSwampMounts` does not exist, with
  ASCOM Platform 7 and Conform Universal on it. From the top of the repository run `pwsh tools\verify.ps1
  -ConformSides`. It builds and runs the whole test suite first, the slow tests too, and then ConformU eight times:
  each option at latitude 44 and at -44. That takes over three hours. It passes if all eight runs say OK in the table
  at the end. The reports are in `out\conform\GermanPolar-<option>-<N or S>`: copy any you want to keep, as the next
  run empties the folder. ConformU's default tests do not track through the meridian: this shows that nothing is
  broken, not that flips are right.
  *Passed on the simulator, 2026-12-30: the eight runs, each with no errors and no issues, against a copy of the server
  on throwaway settings. They were not run through `verify.ps1`, so the test suite was not part of them.*

## 4. With a phone

A simulator slot will do, unless the test names the mount.

*The notes of 2026-12-30 are from the phone's own pages (`/hc/1`) in a browser on the server's computer, at the size of
a phone, with touches made by a program. No phone was used, so no PIN was asked for. What needs a real finger, keyboard
or Wi-Fi is left open.*

*Seen there: the direction buttons turn the axes, whatever way that is on the sky. North of the equator all four are
right with pier side East; with pier side West, N goes south and S goes north. At a site south of the equator, with
pier side East, W goes east, E goes west, N goes south and S goes north. **Reverse N/S** and **Reverse E/W** were off.
See `bug-phone-directions.md`.*

**Stop and the limits**

- [ ] On the Actions, Gauges and Settings pages, touch **Stop**: the mount stops as the finger goes down, not as it
  lifts.
  *Run in part on the Simulator (Mount 1), 2026-12-30: in a slew at 4°/s the stop was ordered as the
  touch went down, on each of the three pages and on the hand control, and the mount was at rest about 2 seconds later
  with the touch still down. Still to do: a finger on a phone.*
- [x] **The View menu from every page (fixed in 0.1.13).** From each of the hand control, Actions, Gauges and
  Settings pages, open the View menu and choose each of the other pages, the 3D model and the pole-star clock: each
  opens. *In 0.1.12, Gauges and Settings chosen from the Actions page went to the hand control: found by the owner
  on a phone, 2026-12-25.*
  *Passed on the Simulator (Mount 1), 2026-12-30: all 20 ways, each to the right page.*
- [x] On the main page, open the park position list, then a question, then the offer to turn tracking on: a Stop
  button stays on top of each.
  *Passed on the Simulator (Mount 1), 2026-12-30: Stop is on top of the list, of "Park the mount at
  Default?" and of "Turn tracking on?".*
- [x] With the site south of the equator, hold a direction into an hour angle limit: the button that would go further
  is the one greyed, and the way back still works.
  *Passed on the Simulator (Mount 1), 2026-12-30, at latitude -34.2°: W was greyed at one limit and E
  at the other, more presses on it moved nothing, and the way back worked. W led to the east limit and E to the west
  one: see the note at the head of this section.*
- [x] **The notice names the side, and the log tells of it (new in 0.1.16).** Hold a direction into the east limit and
  read the notice on the Notices page, then do the same into the west. They say “The east hour angle limit was passed;
  the mount was stopped” and “The west hour angle limit was passed; the mount was stopped”: the side whose Flip Angle
  on the Setup page was passed. Read each as it comes: while the first is unread, the second takes its place, with a
  count of 2. After that, the session log has two `Limit:` lines for each stop, with Asked `Phone` in the first of the
  two.
  *On the Simulator (Mount 1), 2026-12-30, from the hand control on the mount's page at 4°/s. It stopped at
  195.09° in the west and -15.22° in the east, each side was named rightly, and the second notice took the first one's
  place and went on counting. But the page does not grey the arrow, and each new press outward moved the mount further:
  one more in the west added 0.8°, and five more in the east took it from 0.2° to 2.1° past the limit. Slower rates, the
  horizon limit and a program's `MoveAxis` do the same. See `bug-arrows-creep-past-limit.md`.*
  *Passed on the phone's page, 2026-12-30: stopped at 195.14° and -15.19°, both sides named rightly, count 2. The phone
  greys the button, and three more presses on it moved nothing.*
  *On the Simulator (Mount 1), 2026-12-30, from the hand control on the mount's page: two lines for each stop,
  "LimitStop" and "LimitRest", with Asked `Page` in the first.*
  *Passed from the phone's page, 2026-12-30: the same two lines, with Asked `Phone` in the first.*
- [ ] **The warning that no flip has come, on the screen and the phone (new in 0.1.16).** With phone alerts on and
  **Limit hit** among them, use a German simulator slot, connected and unparked: **Flip Angle West of meridian (°)** 3,
  **Meridian tracking limit** 0°, **Limits On** ticked, **Keep clear of the meridian limit by (min)** 10, **GoTo side
  near the meridian** at **Keep current side**. Set up **Meridian test** with the west park and the target 2 minutes
  east, and press **Slew**. About four minutes later the Notices page, on the mount's tab, has one warning, "Meridian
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

**Park positions**

- [x] **Default on the phone** (new in 0.1.16). First set up phone access: network access and the PIN in Server Settings,
  a restart, and the mount's **Phone access** box. Use a simulator with one saved park position, chosen and well away
  from Default, and connect it on the phone. Move the mount well away first: a German simulator starts at Default's
  angles. On the phone's hand control, tap **Park**: "Default" is first in the list, with its degrees, and the saved
  position is marked. Pick Default: under **Park** the button says "Default · Hold to park". Hold **Park** for a second:
  it asks "Park the mount at Default?". Answer **Park**: the button says "Parking to Default…" and the mount parks
  there. **Unpark**, delete the saved position on the Setup page at the desk (set a limit that parks at it to another
  action first) and tap **Park** again: the list has only Default, and says "More park positions can be added on the
  full pages."
  *Passed on the Simulator, 2026-12-30, in a browser the size of a phone. Mount 1, with three saved positions: list, button,
  question, "Parking to Default…" and the park are as described. Mount 2, its one saved position deleted: only Default and
  the sentence on more positions, also in a list that was open at the time; it parked at 90° / 90°.*
- [x] **Set park here while only the phone has the mount** (new in 0.1.16). With phone access set up as in the test
  above. On a simulator mount's Setup page at the desk, save a position called Roof (or use the one there) with angles
  unlike where the mount stands, choose it and press **Save settings**. Then disconnect at the desk and connect the
  mount from the phone only. On the Setup page at the desk choose Default without pressing **Save settings**, and
  press **Set park here**: the page refuses with "The mount is not connected", no new position appears, and Roof has
  the angles it had.
  *Passed on the Simulator (Mount 1), 2026-12-30: "The mount is not connected", no new position, and Roof
  as it was. The phone's Settings page went on saying "Desktop: Connected" with the desk disconnected; it says "not
  connected" only once the phone has disconnected too.*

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
  had passed (2 minutes in this run). See `bug-phone-alert-still-happening.md`. Still to do: a real phone.*
- [x] With only the phone's hand control open, leave the mount tracking: a countdown and **Keep going** appear on the
  phone before it parks.
  *Passed on the Simulator (Mount 1), 2026-12-30, gone time 5 minutes and warning 4: "Parking in" with
  the time left and **Keep going** came one minute after the last call, and at 5 minutes it parked. The watchdog arms only once
  a program has connected and called, so a program must first connect and disconnect. **Keep going** was not pressed.*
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
