# Tests to run by hand

Saved 2026-12-22. Made into one checklist on 2026-12-25, for release 0.1.9, from this file and from the list "To see
on screen or on a mount" that was in `OPEN-ITEMS.md`. Kept up to date as changes are made. The automatic tests cannot
cover any of these.

- `[x]` is passed, with the date and the mount. `[ ]` is not run, or run only in part: the note under it says which.
- The sections are in the order of what you need to hand: a browser, PHD2, the N100, a phone, the mount by day, the
  mount under the sky.
- If one goes wrong, send the mount's session log for that day, and say which test.

On 2026-12-30: 134 tests, 26 passed, 2 run in part, 106 not run. Test with release 0.1.15 or later; those marked
"after 0.1.15" need the release that follows it.

## What to do next (2026-12-30)

All the work since 0.1.15 is built and reviewed on the local branch `goto-side`. Nothing is pushed or released.

1. **Rebuild in Visual Studio.** The folder is already on `goto-side`, so a rebuild picks everything up. Until the
   next release exists, the tests marked "after 0.1.15" are run from that build.
2. **Work through the entries marked "after 0.1.15".** On 2026-12-30, 70 of them are not run: 41 in section 1 (the
   browser and the desktop window), 11 in section 2 (PHD2 and the simulator), 1 in section 3 (the N100), 6 in
   section 4 (a phone), 6 in section 5 (the mount by day) and 5 in section 6 (the mount under the sky).
3. **Start at the desk, in section 1,** with "The help and the tours, read as a new user", and then "Meridian test:
   which side each option takes".
4. **Report what you see as you go.** Each result is ticked here with its date, and anything that fails is fixed.
5. **Say when testing is finished, or when a release is wanted.** The branch is then pushed, CI runs with the Slow
   tests, and it is merged to `main`, tagged and released as 0.1.16. The tests at the mount and under the sky can
   follow the release.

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

**GoTo side near the meridian (after 0.1.15)**

Use a simulator slot set to German equatorial, connected and unparked. Unless a test says otherwise, on its Setup page
under **Limits**: both flip angles 15°, **Limits On** ticked, **Meridian tracking limit** 0°, **Keep clear of the
meridian limit by (min)** 10 and **At the meridian limit** at **Stop tracking**. After a test with **Meridian test**
press **Find home**: the test moves the mount without slewing it.

- [ ] **The help and the tours, read as a new user (after 0.1.15).** Do this one first, before you try the setting.
  Read the help's section "GoTo side near the meridian" from its start, then take the tours "How the Setup page works"
  and "How meridian flips work" from the **Tour** button. For each of these users, say which option they should pick:
  one who only observes by eye; one whose program flips the mount; one whose program sends the same GoTo again; one
  who does not know. You should be able to answer after each of the three on its own, with the same answers. Note
  every word or sentence you had to read twice.
- [ ] **The help section on the screen (after 0.1.15).** In a mount's Setup press the "?" beside **GoTo side near the
  meridian**, then **More in the help**: the help opens at that section. Look at it in each theme, and in a window as
  narrow as a phone: both pictures are whole and their numbers can be read and match the lists under them, and no list
  or note runs over the edge.
- [ ] **The Setup fields (after 0.1.15).** Under **Limits** choose each option of **GoTo side near the meridian** in
  turn: the sentence under the list changes with it. **Keep the side for moves under (°)** shows only with **Normal
  side, keep for small moves**. Set it to 3: the sentence names 3°. Set both flip angles to 0: the list and that box
  are greyed, and a line says the setting has no effect. Put 15 back, save and load the page again: what you chose is
  there. Change the mount type to a fork: the setting and **Keep clear of the meridian limit by (min)** are gone. Do
  not save that. Look at the card in one other language too.
- [ ] **Meridian test: which side each option takes (after 0.1.15).** If your site is nearer the equator than about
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
- [ ] **Meridian test: crossing the meridian (after 0.1.15).** With **Keep current side**, choose the park on the west
  side and **Target 2 minutes east: it crosses while you watch**, and press **Slew**. The mount ends with the
  counterweight down. Watch for about three minutes: the counterweight passes level and goes up, and **Pier side**
  stays West. The session log has a `MeridianTest` line and a `GotoSideDecision` line.
- [ ] **Meridian test: when it is not offered (after 0.1.15).** The button is greyed while the mount is parked or
  slewing. It is not there on a fork or altazimuth simulator, nor on a real mount's page. With **Lowest altitude (°)**
  at 0 and a site nearer the equator than about 40°, the park on the east side is refused with a message that says to
  start at the west one or lower that limit, and the mount has not moved.
- [ ] **The line in the GoTo dialog (after 0.1.15).** With the mount tracking, open **GoTo** and type a target a
  little west of the meridian: the line says whether the counterweight will be down or up, and why. With the mount
  pointing half an hour east of the meridian, type a target two hours west: the line says the mount will turn over.
  Type a right ascension as 12:30:00 and a declination as -23:30:00: they are taken. Do that quickly in a browser on
  another computer too: no character is lost. Type a target below the lowest altitude: the line says why it would be
  refused; press **Slew**, and the reason stands there once, not twice. Change the option in a second window: the line
  follows. Turn tracking off there: the line says that tracking must be on. In German or French, in the Actions window
  of its own too, the line fits and the buttons do not jump as you type. On a fork or altazimuth simulator no
  counterweight is spoken of.
- [ ] **A GoTo keeps clear of the limit (after 0.1.15).** Set **Flip Angle West of meridian (°)** to 1 and the option
  **Keep current side**, and save. Set up **Meridian test** with the west park and the target 2 minutes east: the line
  in the dialog says the GoTo will end with the counterweight up, and that the mount will turn over, because the other
  side would reach the meridian limit too soon. Press **Cancel**, set **Keep clear of the meridian limit by (min)** to
  0, save and set the test up again: now it says the counterweight will be down.
- [ ] **A flip just past the west limit (after 0.1.15).** Set **Flip Angle West of meridian (°)** to 0, **Meridian
  tracking limit** to 1°, **Keep clear of the meridian limit by (min)** to 0 and the option **Keep current side**, and
  save. Set up **Meridian test** with the west park and the target 2 minutes east, and press **Slew**. About three
  minutes later, when the counterweight is just above level, **Flip SoP** has its thumbs-up: press it and confirm, and
  the mount turns over onto the same target, counterweight down. Do it again without flipping: about six minutes after
  the target was set the limit stops the mount, and **Flip SoP** is then refused in words.
- [ ] **The warning that no flip has come (after 0.1.15).** Set **Flip Angle West of meridian (°)** to 3 and the
  option **Keep current side**, and save. Set up **Meridian test** with the west park and the target 2 minutes east,
  and press **Slew**. About four minutes later the Notices page, on the mount's tab, has one warning, "Meridian limit
  in 10 min — no flip requested". With the usual settings no pop-up comes for it. Nudge the mount with ▲ or ▼ of the
  hand control: there is no second warning. (◀ and ▶ move it along its way to the limit: one that takes it back by
  more than half a minute of tracking ends the warning, and a new one comes when it gets there again.) Press **Flip
  SoP**: the warning ends as the flip begins. The session log has one `FlipOverdue` line. Do it again and stop the
  flip in mid-swing with **Abort**: no new warning comes, because the counterweight is already below level. The
  warning also ends when you park, disconnect, untick **Limits On** or set **Keep clear of the meridian limit by
  (min)** to 0: try two of these.
- [ ] **PEC: too little time before the limit (after 0.1.15).** On the Setup page, under **Visible tabs**, tick
  **PEC** and save: the tab is off to start with. Set the mount up as in the test above. When the counterweight is up,
  open the PEC tab, choose **Simulator's own error** with **Worm turns** at 3 (set on the back of the card), and press
  **Start capture**: the question gives the minutes to the meridian limit and the minutes needed, and has three
  buttons. Look at it in a narrow window too. Press **Counterweight down first**: the mount turns over onto the same
  target and no capture starts. Press **Start capture** again: the meridian is not spoken of. Do it once more with
  **Limits On** unticked: no word of the meridian and no third button. Last, tick it again, set **Worm turns to
  capture** to 1 and set the mount up once more. As soon as the counterweight is above level press **Start capture**:
  the meridian is not spoken of. Leave the question open for five minutes: nothing in it moves or appears. Press
  **Cancel** and **Start capture** again: the warning and the third button are there.
- [ ] **A flip stopped half way (after 0.1.15).** For each option: set up **Meridian test** with the west park (the
  east one for **Shortest move**) and the target 2 minutes east, press **Slew**, wait until the counterweight is above
  level, press **Flip SoP** and confirm, and in mid-swing press **Abort**, the middle button of the hand control. Then
  **Find home**, turn tracking on, and send the GoTo to the same target again: the mount ends with the counterweight
  down under every option.
- [ ] **The pier check, on the simulator (after 0.1.15).** Follow "Does my telescope clear the pier?" in the help on
  the simulator, up to step 3. Then swing it back with the other arrow, as step 3 says, and press **Find home**: the
  mount goes home, and in the 3D view the telescope does not come near the pier on the way. The steps say what you
  see.
- [ ] **The Setup tour with every card folded (after 0.1.15).** Fold every card of the Setup page and start "How the
  Setup page works": at the step on the GoTo side the card **Limits** opens and the field is lit. Load the page again:
  the card is still open. With **Normal side, keep for small moves** saved there is a step on the small move; with
  another option it is passed over.
- [ ] **The tour "How meridian flips work" (after 0.1.15).** Fold every card of the Setup page, and **Gauges** on the
  mount's page, and start the tour with the mount connected: it has ten cards, on the Setup page, the mount's page and
  the Notices page. **Limits** opens with the first flip angle lit, and **Gauges** opens at the dial. Look at the
  picture on the first card in each theme and in a window as narrow as a phone, and listen to it once with **Read
  aloud**. Then take it with **Gauges** switched off: the dials are passed over. With the mount not connected there
  are seven cards, after a wait of about three seconds at the missing ones. On a connected fork or altazimuth
  simulator there are four: the picture, the headroom dial, the notice, and where to read more; not connected, three,
  without the dial.
- [ ] **A long tour card in a small window (after 0.1.15).** Make the window as narrow as a phone, and once low and
  wide, and take both tours again: does a long card cover the field it speaks of? If it does, say which card.
- [ ] **The wizard's question on meridian flips (after 0.1.15).** Disconnect the simulator and run the setup wizard on
  it, with the option at **Keep current side**. On the Limits step **No** is marked, with a sentence under it. Press
  **Yes**: the sentence changes and names 5°. The "?" leads to the help's section. The summary says "Normal side, keep
  for small moves"; press **Finish**, and the Setup page says the same. There choose **Normal side** and save, and run
  the wizard again without touching the question: neither answer is marked, a sentence says that “Normal side” is set
  and stays unless you press Yes or No, and it is still set after **Finish**. With the alignment set to a fork the
  question and the summary's line are gone. Look at the step in Italian, in Chinese and in a window as narrow as a
  phone. In a low window the guide card scrolls and its buttons can be reached.
- [ ] **The tracking limit imported from GSServer (after 0.1.15).** In GSServer's **Limit Options** set **Tracking
  Limit (deg)** to 15, the highest its list offers, and tick **Turn off tracking** or **Park** for the same limit;
  with both off GSServer does nothing there and no tracking limit is imported. On a simulator's Setup page press
  **Import settings**, then **Import from GSServer**. Under **Limits** the preview has a line "Tracking past the
  limit" that ends in 15, and a line "At the meridian limit" that ends in "Stop tracking" or in "Park at" and the
  position's name. No note says that the tracking limit is more than GS.Mounts allows. With only **Park** and
  **Limits** ticked press **Apply selected**: **Meridian tracking limit** is 15°, and **At the meridian limit** and its
  park position are those of GSServer (a position called Default there is Default1 here, or the next free number). A
  value over 15 cannot be chosen on GSServer's page; a settings file that holds one is imported as 15°, with a note, and
  an automatic test covers that.
- [ ] **A program's flip, and the log (after 0.1.15).** Connect your imaging program to the simulator and choose
  **Normal side, keep for small moves**. Set up **Meridian test** with the west park and the target 2 minutes east,
  and press **Slew**. After the crossing have the program do its flip, and note what happens. If it tells the mount to
  change side, the mount turns over once, and in the session log `SideOfPierRequest`, `SideOfPierChanged` and
  `SideOfPierResult` follow each other with the same number, the last saying that the flip was completed. If nothing
  turns and there is no `SideOfPierRequest`, though the program says that it did its flip, it sends the GoTo again:
  that is not a fault. Choose **Normal side** and try again: the mount turns over at the GoTo. Make a support package:
  it holds `GotoSide.txt`, with the settings line and the latest choices of side.
- [ ] **GetGotoSide from a script (after 0.1.15).** With GS Mounts installed and the simulator connected and tracking,
  run in PowerShell `$m = New-Object -ComObject GS.Mount1.MountApi` (with the simulator's number), `$m.Connect()` and
  `$m.GetGotoSide(5.5, 20)`. The script has to connect for itself, though the page has the mount connected: the number
  at the corner of the page's **Disconnect** button goes up by one. The answer shows `Side`, `Reason`, `Guarded` and
  `Problem`, they agree with the GoTo dialog for the same target, and nothing moves. End with `$m.Disconnect()`: the
  number goes down again and the mount stays connected. If you have a program of your own that uses the mount API and
  was built before this release, run it: it works as before.

**A site changed by a program (after 0.1.15)**

- [ ] **A site pushed by a program (after 0.1.15).** With the simulator on a saved site, send a site more than 50 km
  away from a planetarium or imaging program. The mount's page says at once "Site changed by ASCOM client …; now Site
  (date time)" and the mount turns amber. About 5 seconds later the notice also says how many km it is from the site
  before. Press **Go back**: Setup shows the saved site again, the notice is gone and stays gone, and this no longer
  makes the mount amber.
- [ ] **A pushed site that is a saved one (after 0.1.15).** Send the values of another saved site, its elevation too,
  or use two saved sites of the same elevation. About 5 seconds later the notice says that the mount uses that site,
  Setup shows it chosen, and the mount is no longer amber because of it.
- [ ] **The notice comes back with a warning (after 0.1.15).** Send a site more than 50 km away and close the notice
  at once: it comes back with the distance. Close it again: it stays closed.
- [ ] **Go back is off while it should be (after 0.1.15).** With a pushed site, look at **Go back** while the
  simulator slews, and while it is parked: it is grey and its tip says why. After the slew, or after unparking, it
  works.
- [ ] **Save as new site, a taken name (after 0.1.15).** First save a pushed site as a new site. Then in a mount's
  Setup choose Custom, type the name of a saved site of the form "Site (12-29 16-42-05)" and press **Save as new
  site**: the new site has " (2)" after its name.
- [ ] **The notice in a low window and in each language (after 0.1.15).** Send 0, 0, so that there are several
  warnings, and make the window low: the button is last and can be reached and pressed. In German, French, Italian and
  Chinese it fits, and the setting is named as Setup names it.
- [ ] **The help on a changed site (after 0.1.15).** In a mount's Setup press the "?" beside **Let applications change
  the site**, then **More in the help**: the help opens at "Observing sites". Its list under that setting says what
  you saw in the tests above. The list of six stands indented under the setting's bullet, and reads well in each
  theme.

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
- [ ] **A drift stage with too little time before the limit (after 0.1.15).** This is seldom met. Set **Coordinates**
  on the Setup page to **J2000**, both **Flip Angle West of meridian (°)** and **Meridian tracking limit** to 0, and
  save. With PHD2 guiding press **Start azimuth**, and **Slew** if it asks. If the star comes out just short of the
  meridian, the bar is red and says "The star reaches the meridian limit in … min, before the measurement would end",
  with what to do; the mount does not move and PHD2 goes on guiding. If the stage goes on to measure instead, its star
  had time enough: nothing is wrong. Put the three settings back.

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
- [ ] **ConformU with every GoTo side option (after 0.1.15).** This one is not the load test, and it registers the
  server: use a computer where GS Mounts is not installed and `C:\ProgramData\GreenSwampMounts` does not exist, with
  ASCOM Platform 7 and Conform Universal on it. From the top of the repository run `pwsh tools\verify.ps1
  -ConformSides`. It builds and runs the whole test suite first, the slow tests too, and then ConformU eight times:
  each option at latitude 44 and at -44. That takes over three hours. It passes if all eight runs say OK in the table
  at the end. The reports are in `out\conform\GermanPolar-<option>-<N or S>`: copy any you want to keep, as the next
  run empties the folder. ConformU's default tests do not track through the meridian: this shows that nothing is
  broken, not that flips are right.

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
- [ ] **The warning that no flip has come, on the phone (after 0.1.15).** With phone alerts on and **Limit hit** among
  them, use a German simulator slot: **Flip Angle West of meridian (°)** 3, **Meridian tracking limit** 0°, **Limits
  On** ticked, **Keep clear of the meridian limit by (min)** 10, **GoTo side near the meridian** at **Keep current
  side**. Press **Meridian test**, choose the west park and the target 2 minutes east, and press **Slew**. About four
  minutes later one message comes, "Meridian limit in 10 min — no flip requested". Leave the mount alone: at the limit
  the limit's own message comes, and none that says the warning has cleared. Wait until the time before a repeat has
  passed (10 minutes unless you changed it), do it again, and flip in time: now a message says that it has cleared, if
  the phone is set to tell you so.
- [ ] **GoTo on the phone (after 0.1.15).** On the phone's Actions page press **GoTo** and type 12:30:00 as the right
  ascension and -23:30:00 as the declination: the phone's full keyboard comes up, with a colon and a minus sign. The
  question that follows **Slew** shows both as typed, and the slew is not refused because of how they are written.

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
- [ ] **Go back on a real mount left parked (after 0.1.15).** Let a program change the mount's site, park, and
  disconnect: **Go back** is off until the mount is connected and unparked.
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

**The meridian**

- [ ] **Does my telescope clear the pier? (after 0.1.15).** With a hand on the power switch, and the telescope and
  camera you use, follow "Does my telescope clear the pier?" in the help, under "GoTo side near the meridian". Does
  the mount stop in step 2 with the counterweight bar about 15° above level, and does everything clear the pier and
  the tripod? Are the steps easy to follow at the mount? Note any that is not.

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

**Meridian flips, with an imaging program**

- [ ] **How does my program flip? (after 0.1.15).** Do this after the pier check in section 5. Follow "How do I know
  how my program flips?" in the help with your imaging program. Does one of its three outcomes fit what you saw, and
  does the option it names then work?
- [ ] **A NINA flip under Keep current side (after 0.1.15).** With **GoTo side near the meridian** at **Keep current
  side** and a hand on the power switch, let NINA image a target through the meridian and do its meridian flip. Note
  whether the mount turns over once, ends with the counterweight down and NINA goes on with the target, or whether
  NINA says that no flip is needed. Send the session log: it shows how NINA asked for the flip, which has not been
  seen yet.
- [ ] **A NINA flip under Normal side, keep for small moves (after 0.1.15).** The same with that option. When NINA
  centres the target, before and after the flip, the mount does not turn over for a small correction. Send the session
  log.

**After any night with guiding**

- [ ] Send the session log. Its `Summary` lines should have the pulse figures and it should have `Health|` lines:
  neither has been seen in a log from a connected mount.

## Not in this list

`OPEN-ITEMS.md` names other things that have never been seen on a screen or a mount, each under its own heading: the
Overview and menu connection marks, the phone's Actions, Settings and Gauges pages against a real mount, the table
headed "Not verified", and the Sky-Watcher driver under the night sky (`SKYWATCHER-REAL-MOUNT-TESTS.md`).
