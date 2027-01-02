# Changelog

What changed in each release of GreenSwamp Mounts. Downloads are on the [Releases page](https://github.com/rmorgan001/GS.Mounts/releases).

**Making a release:** in one pull request, move what's under **Unreleased** into a new `## [x.y.z] - yyyy-mm-dd` section and set the version (`<Version>` in `Directory.Build.props` and `MyAppVersion` in `installer/GreenSwampMountsSetup.iss`), and bring `skills/gs-mounts-support/reference.md` up to date with that section, its **Applies to** line included. The patch goes up by one each release, written without a leading zero (0.1.4, then 0.1.5): version 0.1.3 cannot read a number like 0.1.04, so would never offer it. Merge it, then push the tag `vx.y.z` on that merge. The release workflow uses that section as the release's notes, and stops if the tag and the version in the files disagree.

Keep **Unreleased** up to date as you go: one entry per change, each saying what it means for the user.

## [Unreleased]

### Added

- **A Watchdog button on the Actions card:** it turns the client watchdog on and off without going to Setup. It is the
  same setting as **Watch the clients of this mount**, and the rest of the watchdog's settings stay as they are.
- **A setting the mount does not support says so:** some Sky-Watcher mounts refuse **Full current at low speed**, and the
  setting then did nothing without a word. While such a mount is connected, **Setup** now says so below it.

### Fixed

- **PEC playback just after a sync:** now and then, on a busy computer, the position read during a sync was taken for a
  very fast movement. Playback could then correct for the wrong part of the worm for a moment, and a program that reads
  the axis speeds could be given a wrong one.

## [0.1.21] - 2027-01-01

### Fixed

- **A wrong value on the Phone alerts card:** **Save settings** refused it without a word, for example letters in “Minutes
  before a repeat”. The card now says what is wrong each time.
- **The Sites page on a phone:** the table was wider than the window, with **Edit** and **Delete** off the edge. In a narrow
  window each site is now a block with its buttons below.
- **Pier side of a sync in the pointing model:** on a Sky-Watcher mount in the north, a sync taken below declination 0°
  on the normal side was recorded on the other side of the pier (in the south, above 0°). The fit was right, but the model
  could count both sides of the pier as covered from one.
- **A gamepad button that was cleared came back:** after a restart the button was bound again, and a button moved to
  another action could lose every learned button at the next start. What is cleared now stays cleared.
- **A new phone PIN took effect though the save was refused:** with another value on the page refused, the page said
  nothing was saved, yet the new PIN was in force and every phone was sent away. The PIN now changes only when the save
  is made.
- **A phone that is no longer allowed:** after the PIN was changed or the mount's phone access switched off, a phone's page
  could keep an axis it already held moving. It now lets go.
- **A lost connection and the pointing model:** when the connection was given up after a serial fault, the model's setup
  was saved as if the mount had been left in order. It is now saved as lost.
- **A pointing model file that stopped the model:** an imported file with a measurement whose uncertainty was 0 stopped
  the pointing model at every connection. Such a file is now refused. Importing the file of a deleted model, then undoing
  the delete, no longer leaves two models that act as one.
- **The health check of how soon guide pulses go** read too low, or nothing: it now keeps the longest wait.
- **A PEC curve file with nothing in it** no longer hides the curves after it until a restart, and a refused gain or
  phase shift on the PEC card no longer stays in its box.
- **The secure pages after the computer's clock was put back:** the server could fail to start; it now starts and says
  that the secure pages could not be set up.
- **Smaller ones:** two gamepad actions on one button no longer stop the pad; a damaged access key lets no phone in, in
  place of an error on every request; a GPS sentence with a value that is not a number is refused; a second program asking
  for the setup window is not left waiting when the window cannot be opened.

## [0.1.20] - 2026-12-31

### Added

- **A recovered connection says so:** when the server gets the connection back after a serial fault, a message says that
  it is open again and that the mount was stopped, so that you know to check it and switch tracking on.
- **Parking after the site crossed the equator:** the saved park positions are turned to suit a mount set up on the other
  side. Until the mount has been parked, the question before parking now says how far each axis will move, so that a site
  chosen by mistake is noticed in time.

### Fixed

- **"COM5 is not there" after the cable is back:** when the mount confirmed its stop only later, the log gave the first
  failure as if it were still so. It now says how long ago that was, and that the mount has answered since.
- **Zooming the 3D model in a narrow window:** the mouse wheel over the model scrolled the page as well. It now only zooms.
- **Deleting a park position:** a limit or the watchdog that no longer parks there forgets it too. Before, a limit kept
  the name and took up a later position of the same name unasked. If one does park there, the message now says to choose
  another position there first.

## [0.1.19] - 2026-12-31

### Changed

- **The support skill comes with the program:** `gs-mounts-support.zip` is in the program's folder, and
  **Support skill for Claude** in the help shows its path. It is no longer a separate download.
- **Telescope profiles:** the help speaks of six telescope profiles where it spoke of six mounts.
- **Each level of message has its own closing time:** **Close messages after (seconds)**, under **Settings**, now has a
  time each for critical, error, warning and information. They are the same on every page, for the messages in the corner
  and those at the foot; a mount's **Setup** page has no time of its own any more. To start with,
  critical messages stay until you close them (0) and the rest go after 15 seconds; for warnings and information, a time
  you had set under **Settings** is kept.
  Questions, the place of a file, a change of version and anything still wrong used to stay whatever was set; now they
  go by their level too. Every notice is still on the **Notices** page.
- **A mount's health is red only while a safety stop lasts:** it turned green only once the critical notice was read, even
  hours after the problem was over. Now it does so once the mount is tracking again or parked. The
  notice stays unread until you read it.
- **The question before connecting** says when the mount has to be in its home position, and when you can connect it where
  it is.

### Fixed

- **Serial fault message:** it said "the mount was stopped and the connection reopened" before either had happened. It now
  says that the connection failed, and that the mount is being stopped and the connection reopened.
- **Messages on Setup and Settings:** a message at the foot of the page no longer covers **Save settings** and the
  buttons beside it. They stand above it.
- **Sync on a Sky-Watcher mount:** on a busy computer a sync could now and then be refused with "The mount did not report
  its position", though the mount had answered. It no longer is.
- **False alert after a fast stop:** letting go of an arrow at a fast rate no longer raises "axis is moving although the
  mount reports it should be still" while the axis slows down. One that goes on moving still raises it.
- **Guided tours in a low, wide window:** the tour's card no longer hangs off the left edge.
- **Setup wizard:** the mount model chosen is saved, so that AZ-EQ6, AZ-GTi and Star Adventurer GTi no longer show as
  EQ6-R when the wizard is run again. For a mount set up before this, choose the model once more.

## [0.1.18] - 2026-12-31

### Added

- **Support skill for Claude:** each release has `gs-mounts-support.zip` beside the installer. Added to Claude as a
  skill, it answers questions about GS Mounts, log files and screenshots from a reference for that version. See
  **Support skill for Claude** in the help.

## [0.1.17] - 2026-12-31

### Added

- **Messages at the bottom of a page close by themselves:** one that says something was done, or why it was not, now goes after 15 seconds, or the time set under **Close messages after (seconds)**, on a mount's **Setup** page under Notices for that mount's pages, and under **Settings** for the other pages; 0 keeps them until closed. A message that goes by itself leaves its notice unread. Messages about something still wrong, questions, and messages naming a file you need stay until closed.

### Changed

- **Phone:** **N**, **S**, **E** and **W** now go that way on the sky, on either side of the pier and in either
  hemisphere. Before, each turned its axis one fixed way. **If you turned on Reverse N/S or Reverse E/W to make up for
  that, turn it off.** An altazimuth mount's buttons, and the arrows on the mount's page, turn the axes as before.
  With tracking on, the slowest rate is slower than the sky turns, so at that rate **W** still drifts slightly east.
- **Meridian test is a developer tool:** the button on a simulated mount's **Actions** card now shows only with
  **Show developer options** ticked under **Settings**. Open the mount's page again after ticking it.
- **Phone:** the line that read **Desktop** now reads **Mount link**. It shows the server's link to the mount, which the
  phone's own connection keeps up, not whether a page at the desk is connected.
- **The notice badge counts what you are looking at:** on a mount's pages and pop-out windows it counts that mount's unread notices, at every level, and opens that mount's tab of the **Notices** page; on the Notices page it follows the tab you choose; on the other pages it counts them all, as before. The ticks under **Notices** on a mount's **Setup** page now choose only which messages pop up in the corner of that mount's pages, and the tick for Information, which never pops up, is gone. So another mount's notices are no longer counted on a mount's pages; a critical one still pops up there while Critical is ticked.
- **The Park button says when the mount is parked:** on the Actions card it reads **Parked** while the mount is parked, and **Park** when it is not.

### Fixed

- **Phone alerts that repeat:** a one-off warning sent again said "still happening" though nothing was, and gave the
  time of the first without its day. It now says how many times and since when, with the date if that was another day.
  The warning that a program has ended and left the mount going is also no longer held for the minutes before a repeat,
  which kept a second program's warning from the phone: it is sent at once, up to three times within those minutes.
- **Help and tab names:** the start of the help said that the Simulator was the only mount driver; it now names
  SkyWatcher too. Some texts called the **Polar**, **Points** and **Snap** tabs by another name than the page does,
  mostly in German.
- **Changing the driver removed saved park positions without asking:** as with the simulator changed for a real
  mount. The **Setup** page now asks first, as for the mount type, names the positions that will go, and says when
  the mount will no longer be marked parked.
- **Undo import after the mount has parked:** it was refused with "settings have been changed since this import",
  though only the mount had parked. Parking and unparking no longer count as a change, nor does a park made by a limit
  or the watchdog, and an undo leaves the mount parked or not as it is (a parked mark that the import itself removed
  comes back). If the undo would change a parked mount's park position, it asks you to unpark first.
- **A question is in front of the setup wizard's guide card:** in a small window the card lay over **Discard** and
  **Cancel** after the wizard's own **Cancel**. The offer of a tour keeps under questions the same way.
- **A mount could be moved past its limits step by step:** a limit stopped a move, but the next press of the same arrow, or the next `MoveAxis` from a program, was accepted and took the mount a little further. Once a limit is passed, a move that would go further is now refused: the arrow is greyed on the mount's page, in the hand control window and on the phone, and a program gets an error that names the limit. Moving back stays free.
- **A program that was ended by force stayed counted:** Windows gives up such a program only after several minutes, and until then **Disconnect** left the mount connected and the setup wizard would not open. A program that has ended now leaves the count within about a second, with the watchdog card on or off, and the mount's log has a "was lost" line for each. Where it was the last one connected, a park, GoTo or find home that is under way is let finish first. A mount that was tracking for it is still parked by the watchdog after its time. With the card on and **Notice a client program that has exited** unticked, it stays counted as before.
- **A page that was no longer connected looked like a working one:** after a page failed or lost the server, its readings stood still and **Stop** did nothing, with nothing to say so. A bar now covers such a page and says so, with a button to load it again. A page joins again by itself where it can.
- **A Stop as a limit park begins:** if Stop came just as a limit was about to park the mount, the mount did not park, as it should not, but a critical notice and the voice still said it was parking, and the limit's park position stayed chosen, so that the next **Park** went there. Now nothing says that it parks, and the park position you had chosen is put back.
- **Lowest altitude, the help and the tooltip:** they said that motion going below it is stopped. A GoTo or a park that is under way is not watched, and its path can pass below the lowest altitude on the way; they now say so. The mount behaves as before.
- **Day theme:** the page behind the cards stayed nearly black on every page, so in **Day** dark text, such as the help's, could not be read, and a page colour of your own was not used. The phone hand control stays dark, as before.
- **Tour cards in a small window:** in a window as narrow as a phone's, or low and wide, a tour's card could sit right on top of the field it was speaking of. It now finds room beside, above or below the field, and where there is none it covers as little as it can.
- **A notice arriving, with the pages in another language:** the menu's word for **Notices**, and other words about notices, could turn into English when a new notice arrived. They now stay in the page's language.
- **GoTo dialog:** a right ascension or declination out of range, or not a number, gave a programmer's message in English. The dialog now says in your language which box is wrong and what it takes, as you type, and **Slew**, **Sync** and **Cancel** stay put while the line above them changes. A notice of a refused command no longer begins with the program's own name for the fault.
- **A pop-up opening at an unlucky moment:** if **GoTo** was pressed just after something on the page had changed, the page's buttons could stop working until it was loaded again. The same could happen as an auto home ended.
- **Setup wizard, run again on a mount already set up:** **Finish** set both guide rates to 0.5×, whatever they were; it now keeps them, and a rate of 0.5× shows as 50 %, not 49.9991 %. The first step showed **Another model** although one had been chosen; it now names the model of the mount's 3D drawing, as the summary does.
- **The mount API from PowerShell:** `GS.Mount1.MountApi` to `GS.Mount6.MountApi` could be created, but every call failed with **Type library is not registered**. Properties and methods now work from PowerShell, as they already did from VBScript, and so does the telescope's **SupportedActions**. Nothing new is registered: a file, `GS.Mounts.Api.tlb`, is installed beside the program.

## [0.1.16] - 2026-12-30

### Added

- **Server Settings, Menu Items:** a new card with a tick for each item of the left menu except Settings, which always shows; all are ticked to start with. Untick an item and save, and it goes from the menu in every open window. Its page still opens by its address, and a mount that is not ticked shows while it is connected.
- **GoTo side near the meridian:** a German equatorial mount can reach a target near the meridian from either side of the pier, and you can now choose which one a GoTo takes: on a mount's **Setup** page, under **Limits**. **Keep current side** is the default and chooses as earlier versions did: leave it there if you only observe by eye, if no program does meridian flips for you, or if you do not know whether one does. If an imaging program does your flips, choose **Normal side, keep for small moves**: a GoTo of 5° or more, which you can change, ends with the counterweight down, and a shorter one, such as centring a target, normally keeps the side. If your program flips by sending the same GoTo again, choose **Normal side**. **Shortest move** takes the shorter way, for observing by eye. The choice matters only between your two flip angles.
- **GoTo dialog, the side before you slew:** for a German equatorial mount the dialog now says whether the GoTo will end with the counterweight down or up and why, and whether the mount will turn over (a meridian flip). If the GoTo would be refused, it says the reason. For programs, the mount API has a new call, `GetGotoSide`, that answers the same question and moves nothing.
- **A warning when no flip has come:** when a German equatorial mount tracks past the meridian with the counterweight up, and its meridian limit is less than 10 minutes away, a notice such as "Meridian limit in 10 min — no flip requested" gives you time to flip or to stop. It is a warning: it is on the Notices page, and pops up only if you have warnings set to. With phone alerts on it comes to the phone with the **Limit hit** alerts, and the phone is not told that it has cleared when the limit has stopped the mount. The minutes are those of **Keep clear of the meridian limit by (min)**; 0 turns the warning off.
- **PEC capture, time before the meridian limit:** when a capture or a resync would take longer than the mount can go on tracking, the question before it starts now says so, with the minutes. If the counterweight is up it also offers **Counterweight down first**, which turns the mount over onto the same target. Start the capture again when it has stopped.
- **Drift alignment, time before the meridian limit:** a stage whose star would reach the meridian limit before the measurement could end now says so and does not slew to it. This is seldom met.
- **Simulator, Meridian test:** a simulated German equatorial mount has a new button, **Meridian test**, on the Actions card. It sets the mount at a park beside the pier and fills in a GoTo to a target just east of the meridian, so that you can see what each choice of side does before you use it on your own mount.
- **Setup wizard, meridian flips:** the Limits step asks, for a German equatorial mount, whether an imaging program does meridian flips for you, and sets the GoTo side from your answer. The summary shows it. If another option is set, it stays unless you press **Yes** or **No**.
- **Help and tours on meridian flips:** the help has a new section, "GoTo side near the meridian". It starts with which option to choose, and has pictures, a check that the telescope clears the pier, how to find out how your program flips, and what to do when something goes wrong. There is a new tour, "How meridian flips work", and the tour of the Setup page shows the new settings.
- **Session log and support package, the side of the pier:** the session log now says for each GoTo which side was taken, why and who asked, and records every flip that is asked for and how it ended. A support package also has the settings and the latest choices of side in a file of their own, `GotoSide.txt`.

### Changed

- **Developer tools in one place:** Server Settings has a **Developer** card with **Show developer options**, **Make test notices**, a box for a folder of support data, the recent folders, **Simulate all mounts** and **Use my own data**. A change of data takes effect when you restart the server. The tray's **Support** menu keeps only **Use my own data**, shown while support data or simulation is chosen or in use.
- **Drift alignment, session log:** a stage now writes enough to tell afterwards what went wrong: each step, each slew, what PHD2 was asked and answered, the star it picked, PHD2's own reason when the star is lost, when guiding stopped and what PHD2 had last been asked, each try at reconnecting, and a line about every 10 seconds while it measures.
- **Drift alignment, a star that will not settle:** when PHD2 cannot settle on the star it picked, such as a faint one it keeps losing, the stage now has PHD2 find a star again and tries up to two more times before it gives up. Before, it gave up at once. If guiding had begun and was stopped in PHD2 while it settled, the stage ends with no further try, and **Stop** works at any moment.
- **Drift alignment, what to do next:** the card has a message bar under **Azimuth** and **Altitude**, in place of the small text in its corner and the line of red text. It says what is happening or what to do, with an icon and a colour: blue while it works, yellow when it is your turn, orange when paused, red when the stage has ended, green when done. The button to press next is marked. When a stage ends, the bar says why and what to do about it, such as **Guiding was stopped in PHD2. Press Start azimuth to try again.** While a star is being found again, it says which try it is. When PHD2 cannot settle on a star, the bar also gives PHD2's own last reason for losing it, such as "low HFD". While PHD2 is being put back as it was, the bar says to wait.
- **Drift alignment, which knob to turn:** the card now names the azimuth or the altitude knob, for the stage running, in the message bar, in the advice on which way to turn and in the tip on **Measure again**. After a stage's first result it says to turn the knob a little, either way. When the figure is as near as can be measured, it says to press **Stop** or **Measure again** and to turn nothing. The card, its tips, **Getting started** and the help all say "knob"; some said "adjuster".
- **Drift alignment, the figure:** it is no longer green while the message bar says **done, but check it**. While PHD2 is being put back after **Stop**, it is shown as the last measured one, with no way to turn.
- **Drift alignment, as near as can be measured:** a stage you stop when the card says that this is as near as it can measure now shows **As near as can be measured** and counts as finished, also when you slew the mount away without pressing **Stop**. Before, it went back to **Not started**, and the card asked you to run it again.
- **Limit notices:** a notice now says which limit stopped the mount: the east or the west hour angle limit, or axis 1 or axis 2 of a fork or altazimuth mount. The notice of a park at a limit, and a slew, move, flip or guide pulse refused because of one, say it too.
- **Limits, session log:** two new lines that start with `Limit:` tell where the mount was when a limit stopped it, who asked, what was moving it and, unless it was moved again first, where it came to rest. The log also tells the phone and the gamepad from the web page.
- **Default park position:** Default is now first in every list of park positions, with its angles, and can be chosen for Park, the limits, the watchdog, ReSync, the setup wizard and on the phone. It is built in, worked out from the mount type and latitude, and cannot be edited, renamed or deleted. **Set park here**, or a program's own set park, with Default chosen saves a new position, Default1, then Default2 and so on, and chooses it. A position you had saved as Default is now called Default1, or the next free number, at the same angles, and whatever used it follows. The pages and the phone call it Default in every language.
- **Default on the phone:** the phone's hand control could not go back to Default once another park position was chosen. Now it can.
- **Watchdog and Default:** the watchdog can park at Default when no position is saved, if you choose Default in its list. Left at **The selected park position**, it stops tracking while no position is saved, as before. The setup wizard's **Finish** saves a Home position, so after it such a watchdog parks.
- **Setup wizard:** it offers Default, and no longer changes a mount that parks there to a saved position.
- **Imports:** a park position called Default in GSServer or in an exported file is imported as Default1, or the next free number. An import of park positions or limits is refused if the mount's park positions have changed since its preview: read the settings again.
- **Voice:** parking says where: "parked at Default". Setting the park position gives its name too: "park position Default1 set".
- **A site changed by a program:** the mount's own copy is now named after the date and time, such as Site (12-29 16-42-05), instead of keeping the saved site's name. Five seconds after the program's last value it is checked. If it is the same place as a saved site, the mount is linked to that site, once any slew or drift alignment has ended. If it matches none and moved over 50 km, is at 0, 0 or has a longitude that looks reversed, the notice asks you to check it. The notice now also shows on a mount that already had its own values, has a **Go back** button to the saved site used before, if there was one, and names the setting that stops programs from changing the site. The mount is no longer amber once its site has matched a saved one, or you have gone back or changed the site on a page. **Save as new site** adds a number if a name made from the date and time is taken.
- **A GoTo keeps clear of the meridian limit:** whichever side option is set, a GoTo on a German equatorial mount no longer ends on a side that has less than 10 minutes of tracking left before the meridian limit, if the other side has more. So with the default too, a GoTo can now turn the mount over where it did not before. Change the time with **Keep clear of the meridian limit by (min)** on the Setup page, or set 0 to turn this off. It does nothing while **Limits On** is unticked or **At the meridian limit** is **Do nothing**.
- **A flip just past the west limit:** a flip asked for by a program, or with **Flip SoP**, is now made when the mount has tracked past **Flip Angle West of meridian**, as long as it is within **Meridian tracking limit**. Before, it was refused. It is still refused with that limit at 0°, as it is to start with, with **Limits On** unticked, and with **At the meridian limit** at **Do nothing**.
- **Drift alignment and spiral search, the side of the pier:** the slew to a drift alignment star always ends with the counterweight down, and a spiral search always keeps the side it is on, whichever option is set.
- **Import from GSServer, the tracking limit:** a limit of more than 15°, the most allowed here, is now imported as 15°, and the preview says so. Before, what to do at the meridian limit was not imported at all, its park position included.
- **Tours open a folded card:** when a tour comes to something inside a folded card it opens the card, which stays open. Before, it passed over the step.

### Fixed

- **Drift alignment, the guide star:** PHD2 could pick its star in a picture taken before the slew, and then had no star there to guide on. A stage now waits for a new picture before it has PHD2 find a star: after a slew, on each further try, on **Measure again** and after reconnecting to PHD2. If PHD2 takes no new picture in time, the stage ends and says so.
- **Drift alignment, PHD2 back without a calibration:** when PHD2 came back from a lost connection with no calibration, the stage told it to guide, which made it calibrate, and the stage could then stop that calibration and start it again. The stage now stays paused and asks you to calibrate in PHD2, with PHD2's declination guide mode set back to your own setting while you calibrate. It goes on by itself when PHD2 is calibrated. A stage that connects to PHD2 again before a slew, and finds it calibrating, ends and leaves the calibration alone.
- **Drift alignment, an unexpected error while reconnecting to PHD2:** the stage stayed paused until you stopped it, with nothing to say that it had given up. It now ends and gives the reason.
- **Drift alignment, after a pause while you turn a knob:** when the connection to PHD2 was lost and came back, the card forgot what it had said of the last figure, and could tell you to turn a knob by a figure it had said not to act on. It now repeats that warning.
- **Drift alignment, a noisy figure under the target:** the card said to turn the knob, and showed the figure in green. It now says to press **Measure again** without turning the knob, or **Stop** or **Measure again** when the figure is as near as can be measured, and the figure is green only once the stage is done.
- **Drift alignment, while PHD2 calibrates:** a stage started then ended with the message that PHD2 has no calibration. It now says to calibrate PHD2 or let it finish.
- **Drift alignment, a calibration under way in PHD2:** a stage is not started while PHD2 is calibrating. If you start a calibration in PHD2 while a stage waits for you, and then press **Slew** or **Measure again**, the stage ends without moving the mount, and **Stop** ends it as always. The calibration is left to finish. Before, each of these could stop it.
- **Drift alignment, session log:** when PHD2 could not be reached, the log could name the computer PHD2 is on. It no longer does.
- **Drift alignment, Park during a stage's slew:** pressing **Park** while a stage was slewing to its star, or a park or GoTo from another program or the watchdog, was stopped by the stage: the mount stopped, not parked, and went on tracking. The park or GoTo now goes on, and the stage ends and says that the mount moved.
- **Drift alignment, a PHD2 that is already looping:** when PHD2 answers that it cannot start looping while it is looping already, a stage now goes on with the pictures PHD2 is taking. Before, the stage ended.
- **Drift alignment, PHD2's version:** the mount's session log now names the version of PHD2 that a stage connected to.
- **Notices tour:** a step still said that a notice you click stays listed, dimmed. It now says that it moves from **Unread** to **Read**.
- **Limits, when the telling fails:** an error while showing a notice or writing the log can no longer keep a mount from being stopped or parked at a limit, or from finishing a park. If telling of a park fails, the mount's log says so.
- **Limits, a fork or altazimuth mount past the limit of one axis:** the other axis could then be moved, or pulsed, past its own limit by as much before the mount was stopped or the pulse refused. Each axis is now held to its own limit, and the notice names the right one. A program that sends one axis to an angle within its limit is no longer refused because the other axis stands past its own.
- **Moving one axis to an angle while the other is turning:** when a program did this, the other axis was stopped and then driven back to the angle it had when the command came. It now stays where it stops, unless it ran on past a limit: then it is still driven back.
- **Park, the place recorded:** when a park ends, the place recorded is now the one where the mount stands, whatever park position was chosen while it was on its way. If no park position is where it stands, the mount is not recorded as parked, and a notice says so. Before, a mount that a limit or the watchdog parked where it already stood could be recorded as parked at the place chosen before, and the next connection would have taken it to be there.
- **Park, a fork whose site is changed while it parks:** with no park position chosen, a fork mount whose site's latitude was changed while it was parking was taken at the next connection to stand at the new latitude's park position, wrong by the change of latitude. It is now taken to stand where it parked.
- **PEC tab, switched off while a curve is playing:** if one of the curve's settings was being changed and the mount parked or unparked at that same moment, the mount could be left taking only stop commands until the server was restarted. This can no longer happen.
- **Notice after a park:** with Default chosen it said "Parked at" with no name. It now says "Parked at Default".
- **GoTo boxes:** the GoTo dialog and the phone's GoTo now take 12:30:00 and -23:30:00, as the dialog's tip says. Before, only a plain number such as 12.5 was taken. The phone's two boxes now open the full keyboard, so that a colon and a minus sign can be typed.
- **A flip very near the pole:** on a German equatorial mount, a slew to altitude and azimuth that turned the mount over and ended within about half a degree of the pole could turn it back again, and was still reported as done. It now stays on the side it went to.
- **Setup page left open:** saving a mount's Setup page could put back flip angles and a lowest altitude that had been changed in another window since it was opened. Now only the limits you changed on that page are saved.
- **Setup wizard in a low window:** the guide card could reach below the edge of the window, with its buttons out of reach. It now scrolls.
- **Help in German, French, Italian and Chinese:** some buttons and settings had other names in the help than on the screen. They now have the same.

## [0.1.15] - 2026-12-28

### Added

- **Server Settings, Mark notices as Read:** a new tick in the Notices section, on to start with. Notices are marked as read when closed on the tab pages. Unticked, closing a notice only takes it off the page, and it stays unread on the Notices page.
- **Server Settings, Make test notices:** with **Show developer options** ticked, a button that makes a critical notice, an error, a warning and a message on the page, for trying how notices show and close. Each press adds one more message at the foot of the page.

### Changed

- **Notices:** closing a pop-up message in the corner of a page, or a message at the foot of a page, now marks its notice read. Before, only the notice of a change of version was marked read by closing it. A notice marked read is on the Notices page under **Read** until you press **Remove read**. An error you closed that happens again shows as a new message.
- **Notices, a colour for each level:** in the Day and Dark themes critical notices are red, errors orange, warnings yellow and information blue, wherever a notice shows; other messages are green. Before, errors and critical notices shared one red. The top of a page counts critical notices and errors separately, and the tray icon's mark is red, orange or gold for the worst. A narrow window, such as the hand control's, counts only critical notices and errors when there are any. Dusk, Night and Custom keep their own colours.
- **Notices page, Unread and Read:** the two buttons are now **Unread (N)** and **Read (N)**, in place of Unread and All. Unread lists only the notices not yet read, and Read only those read. A notice you mark read moves from Unread to Read at once; before, it stayed on the Unread list, dimmed, so that the button could say Unread (0) over a full list. The search, the severity list and the order work on both lists, and each number is what its list shows. **Export CSV** saves both lists.

### Fixed

- **Messages at the foot of a page:** with several messages, the page behind showed through the gaps between them, and between them and the pop-up messages in the corner. The strip that holds them now has a background of its own and ends beside the pop-up messages, with its scroll bar at its own edge.
- **Park:** for a moment at the end of a park the mount said it was parked while it still refused commands, so a program that unparked or moved it at once could be told it was parking. It now says parked only once the park is over.
- **Messages at the foot of a page, colour:** a message could be red at the foot of a page and amber on the Notices page. It now has the colour of its notice.
- **A mount's fault, closed:** closing the message of a mount's fault at the foot of a page now marks its notice read, as closing other messages does.

## [0.1.14] - 2026-12-27

### Changed

- **Settings copies:** the copies that can be put back are now in `C:\ProgramData\GreenSwampMounts\BackupSettings`, with one folder for each version of GS.Mounts, such as `GSMounts-0.1.14`, holding that version's settings, sites, PEC curves and pointing models, and the five sets before. The old dated folders in `Documents\GS.Mounts\BackupSettings` are removed. `LatestSettings` and the support package are as before.
- **Changing versions:** a version of GS.Mounts that has run on this computer before now starts again from its own settings, sites, PEC curves and pointing models, and says so in a notice that shows on every page on the computer until you close it or mark it read. The phone's hand control shows no notices, as before.
- **Changing versions, when something is in the way:** if a version's own settings cannot be restored, they are kept until you delete them, and a notice says where they are.
- **Starting a version again from another's settings:** stop the server, delete that version's folder in `BackupSettings` and start it. It takes the settings of the nearest other version, and the ones it had are kept. If that cannot be done, a notice says so and it is tried again at the next start.
- **Installer:** the uninstaller no longer offers to remove your settings. Uninstalling always keeps them.

### Fixed

- **PEC:** a PEC resync no longer writes copy after copy of the curve while another program has its file open. It waits a moment for the file, and if it still cannot save the curve it ends and says why. A capture does the same.
- **Pointing model:** syncs made while another program had a model's points file open could be lost with nothing said. They are now written when the file is free, or a notice says how many were lost.
- **Pointing model:** syncs that were still waiting behind a long calculation, or for the pointing model to start, when the mount connected again were lost with only a general line in the log. A notice now says how many were lost.
- **Pointing model:** a change to a model's notes or telescope is no longer lost when another program has its file open. It stays in use and is saved when the file is free, or a notice says that it was lost.
- **Pointing model:** a rename, delete, undo, copy, export or choice of a model that cannot be done now says why on the page. Before, the page said nothing.
- **Pointing model:** the computer going off in the middle of a rename, delete or undo no longer parts a model from its syncs.
- **Pointing model:** if another program has a model's file open as the mount connects, a notice now says which file could not be read, and which model is in use instead or that none is. Before, the points file of any one model, held so, stopped the pointing model.
- **Settings file:** a settings or sites file with a value that cannot be read, such as a number far too large, no longer stops the server starting.
- **Settings file:** if it has two entries for one mount, or one with an impossible number, the file is now kept as it was before the entry is left out, and the warning says under what name.
- **Settings file:** when the settings in use come from a backup that a newer version wrote, the warning now says that changes won't be saved, and how to save them again.
- **Newer files:** a pointing model written by a newer version of GS.Mounts is no longer put aside as damaged, and a PEC curve written by one is left as it is. A notice says so.
- **Files that cannot be read:** a pointing model that another program has open is no longer moved aside as damaged, and a new PEC curve no longer writes over a curve file that could not be read.
- **Notices:** a page that opens with a message already on it no longer logs an error and leaves a long error notice on the Server tab of the Notices page. It happened when a program opened the setup page of a mount that was connected, and when such a page was reloaded.

## [0.1.13] - 2026-12-25

### Changed

- **Phone access:** ticking Phone access on a mount's Setup page when no phone could yet reach it now raises a pop-up that says why: network access is off, network access is on but the server has not been restarted since, or this computer has no network address. Before, nothing was said and the place where the code belongs was simply empty.
- **Help:** a new section, "Phones and tablets", says how a phone is let in: network access and a PIN in the server settings, a restart of the server, then Phone access on each mount, after which the mount's code shows on its Setup page. It also covers the secure pages, a phone shut out for wrong PINs, and why no code may show. Before, the help said only that network access was needed.
- **Tour, "How to use the phone":** the steps are in the order they must be done. It starts at network access, the PIN and the restart, and says that nothing for the phone shows until the server has been restarted; it used to start at a mount's code, which is not there before the restart.
- **Messages at the foot of the page:** one closed with its ✕ now stays closed when you go to another page and come back. It shows again when it has something new to say, or when its reason has gone and come back, and in a window opened afresh.
- **Installer:** "Create a desktop shortcut" is now ticked to begin with. If you are upgrading, the installer keeps what you chose last time, so tick it once to get the shortcut.
- **Icon:** the GreenSwamp icon has a little telescope beside the tree. It shows on the shortcuts, the window, the taskbar, the tray and the browser tab.
- **Settings copies:** only the last 20 copies in BackupSettings are kept, and they were used up in an evening: the server took one each time the mount was parked, unparked, synced or connected, and one for every Save, changed or not. A copy is now taken only after a save that changes a setting. The newest copy, in LatestSettings, is still kept up to date.
- **ASCOM:** the driver's DriverInfo now gives the release in full, such as "GreenSwamp Mounts 0.1.13, GPL v3", so a ConformU report or a program's driver details say which release was running. DriverVersion is still the two numbers ASCOM asks for.

### Fixed

- **Notices:** a program that changed the right ascension rate several times a second apart, or took a rate offset off the mount, switched tracking off and switched it on again, all within a couple of seconds, raised the error "the right ascension axis is not turning at the tracking speed", though the mount was doing as it was told. ConformU does this in its tests. The speed is now judged afresh after each such change, and a speed that really is wrong is still reported after two seconds.
- **Shortcuts:** the GreenSwamp Mounts shortcuts in the Start menu and on the desktop showed the blank picture Windows gives a program without one. They now show the GreenSwamp icon, as the window and the tray do.
- **Phone:** on the phone's Actions page, choosing Gauges or Settings from the View menu went to the hand control instead. Both now open.
- **Mount health:** the poll rate could show a warning for a second as a slew ended, though no poll was late: the first wait after the slew, which is the longer idle one, was judged against the short interval used while moving.
- **Support package:** the logs in a support package gave the name of your Windows account, of the computer and of your user folder in full, though the description of the computer beside them has those names masked. They are now masked in the packaged logs too, in logs written by earlier versions as well, and at the start of each new log.

## [0.1.12] - 2026-12-25

### Fixed

- **PEC:** a saved curve that is out of step with the worm is still told why at later connections: the mount connected unparked, the step count jumped, or a ReSync or an Auto Home set it afresh, each now "during an earlier connection". Before, the reason was forgotten at the next connection. The note under each curve, the PEC tour and the help now name every cause, where they named only an unparked start.
- **Drift alignment:** pressing Measure again at the moment the connection to PHD2 dropped, or after a measurement that ended with the connection gone, ended the stage with "PHD2 refused a request". The card now shows the connection as lost, waits for PHD2, and measures when it is back. A guide star lost again straight after a reconnection now gets the full 30 seconds before the measurement pauses.
- **Pointing model:** a mount that reconnected while its pointing model was still finishing a long fit from the last connection could have two copies of the model writing the same files, and the old one could save over the new. The old one now stops, and the session log has a warning.
- **Shutdown:** if the server closed before the log writer had finished, the last lines of the logs were lost without a word. The closing now writes them itself, or says how many were not written. The notices are saved at shutdown even if another program has the file open for a moment.
- **Mount link:** on a very busy computer a reply that had already arrived from the mount could be thrown away and counted as a timeout. It is now taken.

## [0.1.11] - 2026-12-25

### Fixed

- **Fork mount near the equator:** a fork set up between the equator and about 10° north with a version before 0.1.10 could have its "Home" park position saved through the pole, outside the mount's travel. It is now put right the next time the mount connects, and the session log says so once. A fork parked at that position is taken to stand where it was parked, with a warning, and the position is put right when it is unparked. The same position now follows a change of the site's latitude, where before it was left behind.
- **PEC:** when a saved curve is out of step with the worm, the PEC tab, the Actions card and the phone's Actions page now say why: the mount connected unparked, the step count jumped, a ReSync or an Auto Home set it afresh, or the curve was imported. Before, every case was put down to the mount not being parked when it connected.
- **Drift alignment:** if the connection to PHD2 dropped just as Measure again was pressed and the mount then slewed to a fresh star, PHD2 could be set guiding during the slew. The reconnection is now ended before the slew.
- **Mount health:** a command that lost both its tries and then had both replies arrive late was counted as two link errors. It is now one.

## [0.1.10] - 2026-12-25

### Fixed

- **Importing across the equator onto a connected mount:** importing a site and park positions from a mount on the other side of the equator, while this mount was connected, made it park at the mirror image of its own park position, and then say the wrong thing about which side of the equator the site was on. An import now leaves the mount's own park and home positions as they are; they are turned, together with the imported ones, when the mount next connects.
- **Importing park positions onto a parked fork mount:** with no park position chosen and the site moved since it was parked, the next connection took the mount to stand at the usual park position of the new latitude. It is still taken to stand where it was parked.
- **PEC:** renaming a curve so that only the capitals in its name changed deleted its file. The curve went on working until the server was next started, and was then gone. The file is now kept, under the new name.
- **PEC:** if the mount's controller lost its power and the connection got over it by itself, the server went on taking its PEC curves as in step with the worm, and a curve that was playing kept playing at a meaningless place. Such a jump of the position, on either axis, now stops the curve playing, ends a capture, and marks the earlier curves as out of step, as a ReSync does. A fast slew made from the mount's own hand control, behind the server, is such a jump too.
- **PEC:** with play on connect and no page open, the session log gave the wrong reason for not playing a curve that was out of step at the first connection after the server started. It now gives the right one, and says when play on connect is passed over because the PEC tab is off.
- **Setup wizard:** importing a site on the other side of the equator now also turns the park and home positions of a mount type or alignment you had switched away from, so they are right if you switch back.
- **Fork mount near the equator:** between the equator and about 10° north, the usual park and home positions were the right direction reached through the pole, outside a fork's travel. They are now the ones facing the equator.
- **Settings file:** a mount parked at a position that a damaged settings file has altered is no longer taken to be parked, so the altered angles are not written into the mount. A mount whose settings had to be changed when they were loaded keeps its warning in the health check after the server starts, until that mount's settings are saved.
- **Importing a mount's settings file** made by an older version now records at once which hemisphere its park and home positions are for, so a site moved across the equator straight afterwards still turns them.
- **Pointing model:** disconnecting a mount, or switching the pointing model off, could now and then show a red "Error disconnecting" notice or skip the rest of a settings change. Choosing another model at the moment the pointing model was switched off could make the server stand still for 10 seconds. A settings change made at the moment a mount was disconnected could make the pointing model start a new series at the next connection.
- **Client watchdog:** a program with two connections to the mount that crashes while the gone time is off, or after the watchdog has already acted, is now warned of as "exited and still tracking" while the mount tracks on. Before, nothing was said until its second connection was released.
- **Client watchdog, with "Using the web pages counts" unticked:** after the watchdog has parked the mount and it is unparked from the pages, tracking turned on from the pages later, or a GoTo or a move, now starts the whole wait again. Before, the wait ran from the unpark, so the warning could come at once and the park 5 minutes later.
- **Client watchdog:** its stop of a program's move no longer turns tracking off on a mount that is tracking fast (a comet or satellite rate, or an altazimuth mount near the zenith) when the computer is busy at that moment.
- **Drift alignment:** a stage started in the moment after the last one finished or failed could lose its slew question, or slew with the card showing Idle. The Start buttons now wait until PHD2 has been put back.
- **Drift alignment:** if PHD2's connection dropped just as a stage ended by itself, PHD2 could be left guiding with declination guiding off and nothing said on the card. It is now always put back.
- **Drift alignment:** the mount's site no longer changes under a running stage. An ASCOM program that writes another site then is refused, and a saved site edited on the Sites page reaches that mount when the stage ends; other mounts get it at once.
- **Drift alignment:** an altitude star that would show less than half of the error by the middle of its measurement is now refused at once with the advice to lower the height. Before, with the height in a narrow band, every measurement ended with "the star shows too little" and no advice.
- **Drift alignment:** if PHD2 is closed and started again while a slew question waits, it is checked again before the mount moves, and the drift is read with the new profile's pixel scale.
- **Phone alerts:** a "cleared" message no longer arrives joined to another alert ahead of its own alert, or for an alert that never reached the phone, and none is sent for an alert whose message was dropped while phone alerts or the channel were switched off.
- **Phone alerts:** when an outage or a rate limit ends, everything that waited goes as one message if there are more than three, with each "cleared" on the line after its alert and each alert on a line with its own time.
- **Phone alerts:** an alert that becomes more severe while its message is still waiting is sent at once.
- **Mount health:** a serial fault on a mount that was not tracking no longer leaves health amber until tracking is turned on or the mount is parked. It ends once the link is back and the fault is cleared.
- **Phone hand control:** a Stop touched just after confirming Park, Unpark, Tracking or an action is no longer followed by that command: it is dropped, or stopped again if it had already gone.
- **Phone hand control:** the Reverse N/S and E/W buttons and the rate list no longer take a tap in the moment after the offer to turn tracking off goes by itself.
- **Phone hand control:** a PIN is taken only at the server's address or the computer's own name, so a web page elsewhere that points its own name at the server cannot have PIN guesses taken and counted against a phone. A phone that reaches the server by a name the router gives it (such as `pc.lan`) is now told to use the server's address.
- **Phone hand control:** a PIN whose saving failed half way no longer leaves phones able to get in without it, or phones let in by the old PIN still in.
- **Phone hand control:** a phone's page can no longer make the server computer speak, or cut off what it is saying. The guided tours on the computer's own pages speak as before.

## [0.1.9] - 2026-12-25

### Fixed

- **Pointing model:** disconnecting the mount, or switching the pointing model off, while it was at a calculation that had run for more than 10 seconds could end the whole server. The calculation is now left to finish, and what it was working on is saved.
- **Logs:** on a very busy computer the last lines of the logs, which say how the server closed, could be missing. Closing now lets the log writer run ahead of other work and waits up to 30 seconds for it, where it waited 5.
- **Notices:** if something else had `notices.json` open at the moment the notices were saved, they were not saved again until the next notice or until the server closed, and were lost if it did not close in order. The save is now tried again every 10 seconds until it is made.

## [0.1.8] - 2026-12-24

### Fixed

- **A site moved across the equator, with the mount parked:** the mount was told it stood in the mirror image of where it was parked, and was said to have had its park and home positions turned when they had not been saved. It is now taken to stand where it was parked, and the positions are turned when it is unparked.
- **Client watchdog, with "Using the web pages counts" unticked:** after it had stopped or warned once, it never watched again when the mount was set going from the pages, and its bar went on saying it had stopped tracking. Turning tracking on, a GoTo, a move or an unpark from the pages now arms it again, with the whole wait and the warning first.
- **Drift alignment:** the advice after **Measure again** compared how fast the star drifted, which changes with where the star is, so an unchanged error could read as "turn the other way". It now compares the errors themselves.
- **PEC:** with the PEC tab off, a connection that was not parked, an auto home or a ReSync did not mark older curves as out of step, so one could later play at the wrong place on the worm with no warning. They are marked whether the tab is on or off.
- **Rate fault test script:** when its trace file could no longer be written, the stop at the end was not sent. It is sent without the trace.
- **Importing park positions** from GS Server, another mount or a file now leaves every saved park and home position right for the mount's hemisphere, the mount's own included, and a site changed across the equator afterwards is followed at the next connection.
- **Setup wizard:** run on a mount whose site had moved across the equator since it last connected, it now turns the park and home positions. Before, it marked them as already turned.
- **Parked flag:** a mount whose settings file loses the park position it was parked at is no longer taken to be parked, so connecting cannot write a default park position into it. The same when an upgrade of the settings file fails and a backup is used.
- **Client watchdog:** its stop of a silent program's move no longer cuts short a move of an axis to an angle that another program starts just afterwards.
- **Client watchdog:** while it is parking the mount the bar says so, not "armed". **Keep going** pressed during the park does not call the park off, and afterwards the bar still says the watchdog parked the mount.
- **Phone hand control:** at an hour angle limit south of the equator, the button that would go further is the one greyed, so the way back is always there.
- **Phone hand control:** the "Disconnected" banner clears by itself when the connection returns after a short Wi-Fi drop, without the page being loaded again.
- **Phone hand control:** on the main page a Stop button stays on top while the park position list or a question is open.
- **PEC:** renaming the curve that is playing no longer shifts the correction along the worm. This affected curves that hold no worm steps of their own.
- **PEC:** playback and capture are refused while the mount is training its own PPEC, and a program can no longer switch the mount's PPEC or its training on while the server's PEC is playing or capturing.
- **PEC:** importing a mount's settings file no longer brings back an old step count, which could make a curve play at the wrong place on the worm.
- **Drift alignment:** while the card measures again, and after a stage fails or is stopped, it says "last measured" with no advice, where it used to show the old error and "keep turning" as if current.
- **Drift alignment:** if PHD2 is closed or restarted while a measurement is paused, the card says the connection was lost, reconnects and measures again. Before, it stayed on "start it again".
- **Drift alignment:** an error too small to tell from zero is said to be as near as the measurement can tell. Before, the card could say to keep turning.
- **Supply voltage:** a low supply warning no longer keeps a mount's health amber for the rest of the connection. It clears once the supply reads 11 V or more again, and the notice stays in the list.
- **Phone alerts:** after a network outage the alerts that were waiting arrive as one summary, not dozens of separate messages, and a "still happening" reminder no longer queues beside an alert that has not yet arrived.
- **Phone alerts:** a push service that keeps answering "too many requests" is left alone for at least a minute, and longer each time up to an hour. A nonsense "try again at" time can no longer block a channel for more than an hour or make **Send test** fail the page.
- **Updates:** skipping an update hides only that version. If an older release is still newer than yours it is offered, and a skipped pre-release no longer hides a full release. Several skipped versions are remembered.
- **Updates:** release tags that are not version numbers are no longer offered, a damaged saved list is fetched afresh, and **Open release page** is shown only for pages of the GS.Mounts repository.
- **Setup:** changing a mount's type also removes the axis travel made for the old type, and the dialog says so. A real mount chosen in the simulator's place is offered the 0° horizon limit even when the simulator had other limits saved.
- **Fork mounts:** a park position at home stays at home when the site moves to another latitude, on either side of the equator, and a parked fork is taken to stand where it was parked.
- **Settings:** stopping a manual move or sending a guide pulse from a client program is no longer held up for up to a second while another program holds the settings file.
- **Client watchdog:** if a program such as NINA crashes while another stays connected, you are always told that it exited and that the mount is still tracking. A program closed in the normal way is no longer sometimes reported as having exited unexpectedly.
- **Client watchdog:** its stop of a manual move no longer turns tracking off on a mount that is tracking fast (large rate offsets, or an alt-az mount near the zenith).
- **Client watchdog:** a phone hand control page left open no longer counts as someone being there when it restores its move rate by itself.
- **Phone hand control:** a phone on the network without the PIN can no longer download a PEC curve whose name ends like a script or data file, and such requests no longer count as someone being at the pages.
- **Phone hand control:** after the PIN is changed, a phone's open page can no longer open the park picker, choose a park position or list the mounts.
- **Phone hand control:** Stop on the Actions page stops as it is touched, not when the finger lifts. The Gauges and Settings pages now have a Stop and the "Disconnected" banner, and the banner is no longer hidden behind a full-screen sheet.
- **Phone hand control:** while "tracking off too?" is offered after a Stop, a plain Stop stays on top, and the direction pad ignores a touch for a moment after the offer closes by itself.
- **Phone hand control:** Park, Unpark and Tracking no longer delay Stop while they wait for the mount.
- **Phone PIN:** one device entering wrong PINs is shut out for a day after twenty, long before it can shut out every phone, and a web page of another site can no longer use up the wrong-PIN count. The Overview and Server Settings say when new phones are shut out, and that typing the PIN again lets them in.
- **PEC:** "play on connect" no longer starts a curve that explains less than half of the errors it was made from, or any curve while the PEC tab is switched off. The button still plays it.
- **PEC:** a sync during a capture always ends the capture, and playback keeps the worm's phase through a sync. After a half-turn resync the "without this correction" figure is a whole worm turn's; it used to read low.
- **Drift alignment:** the card says when the sky has carried the altitude star too near the meridian to trust its figure, gives no advice from it, and takes a fresh star on **Measure again**.
- **Drift alignment:** stopping or cancelling a stage at the slew question, or a "not calibrated" refusal, no longer ends PHD2's guiding. If PHD2's connection drops while the slew question waits, it is reconnected before the mount moves.
- **Drift alignment:** a stage ended because the mount moved always says so, and a stage cannot start while PHD2's Dec guide mode is being put back.
- **Drift alignment:** with a sloping horizon profile the altitude star really stands the set height above the horizon, and Auto takes the other side when the first has no usable star.
- **Drift alignment:** the mount's site cannot be changed from any page while a drift alignment is running. The card's help and tour explain "last measured" and "as near as this measurement can tell".
- **Mount health:** after a serial fault a mount stays Amber until it is tracking again or parked; a nudge from the hand control no longer turns it Green.
- **Mount health:** at a limit set to "Do nothing", health says "limit reached, tracking is not stopped there", and only when no limit the mount has passed will stop it.
- **Mount health:** a command that is retried and lost counts as one link error, not one for each try, and a reply that comes late because a Stop was put first counts as none.
- **Supply voltage:** an old figure is no longer shown as current while the link to the mount is poor.
- **Notices:** a notice of something still going on is no longer dropped from the list when 99 later notices arrive, so the mount's health keeps its colour.
- **Notices:** a Notices or Logs address with a mistyped mount number opens the page, not an error. **Mark all read** no longer marks a notice that arrived in the instant before the click.
- **Notices:** the notice button in a pop-out window takes the main window to Notices even when the main window shows no badge of its own. Setup cautions, while Critical is unticked for a mount, that safety stops will not show on that mount's pages.
- **Phone alerts:** a "cleared" message is no longer sent for an alert your phone never received, and at shutdown it can no longer arrive before its alert.
- **Phone alerts:** a serious alert that ended during a long network outage is still delivered if the network returns within an hour of it ending. The summary sent after an outage gives the right number of alerts and says when each one happened.
- **Phone alerts:** saving the card from a tab left open no longer deletes a webhook header added in another tab. A saved ntfy access token can no longer be sent, even for an instant, to a server it was not made for.
- **Phone alerts:** a Pushover account over its monthly allowance is not retried every hour; the server waits for the reset, or for a successful **Send test**.
- **Support packages** no longer carry the ntfy topic in logs or settings copies written by an earlier version.
- **Updates:** a full release is found even when more than a hundred pre-releases have been published since, a redirect is followed only to GitHub itself, and a build with an unusual version number no longer asks about updates.
- **Rate fault test script:** the final stop counts an axis as stopped only when it says so and its position reads the same twice running. It keeps stopping the mount when the PowerShell session turns warnings into errors, still closes its trace and the serial port when the summary cannot be written, and refuses to run when the mount refuses the pPEC question with anything but "unknown command".

## [0.1.7] - 2026-12-24

### Fixed

- The trash can that undoes the current sync series could not be seen on the Points tab.
- The **Use** button in Top models no longer stretches across its column.
- A question asked on a long card, such as **New sync series** on the Points tab, appears in the middle of the window rather than of the card.
- **Model scores** are harder to win: syncs the model had to set aside, what the fit leaves over, and syncs in fewer than 12 places now all take the score down, and syncing one star again no longer raises it.
- **Model scores:** syncs sent in the wrong coordinates stay unusable after you move on; a reset or a change of tube assembly starts the score again; a few syncs on one patch no longer take a good score away; and a model waiting for its position to be confirmed stays in Top models, marked so.
- **Copy to New** needs its 3 new syncs at least 15° apart, notices a polar axis that has moved, and no longer lets a series from another tube assembly affect the copy.
- **Sync series:** one started from another model can be taken back, the trash can no longer skips a series, and undoing a copy whose source was deleted keeps the copied syncs.
- **Pointing model:** switching models no longer clears a Suspect warning, and a sync after a crash is no longer lost with the line the crash cut short.
- **Notices page:** an address that names no mount now opens a tab, and **Remove read** says what it removes.
- **Limit headroom** no longer counts the tracking allowance while you move the mount by hand.
- **Supply voltage:** a figure that can no longer be read is not shown. A low-voltage warning already raised stays.
- **Axis-speed dials:** one that has measured nothing yet no longer says what the axis is doing.
- **Deleting a site** also takes it off the pointing models that had it as their default site.
- **Sites page:** it now says when something is wrong with the sites file, and how many saved sites cannot be used.
- **Longitude:** the wizard’s “did you mean” question is now asked on the Sites and Setup pages too.
- **First start:** one that was cut short is finished at the next start.

## [0.1.6] - 2026-12-24

### Added

- A **Notices** card on each mount’s Setup tab: tick which levels show in the badge and the corner
  messages there. Critical and Error are ticked to start with, so warnings and information no longer show on mount pages
  until you tick them. The Notices page keeps everything.

### Changed

- Each tab of the Notices page shows one count of its unread notices, in the colour of the most serious, in place of a
  red and an amber count.

### Removed

- **Delete all points** in Server Settings. Remove a model or a sync series on the Points tab instead.

### Fixed

- An axis-speed dial no longer starts over when a poll is lost, so a creeping axis is flagged on a poor link too.
- The PEC worm ring stays grey while a curve that is likely out of step plays.
- In the desktop window, a pop-out's notice button shows the Notices page in the main window; its other links open too.
- A notice's "Session log at that time" opens the log of its own mount, or of the server.
- **Mark all read** leaves the notices the search box or the severity list hides.
- **Low sites:** a site between 300 and 500 m below sea level no longer makes coordinate conversions fail.
- **Programs that write the site:** one that writes the same place back with fewer figures no longer cuts the mount loose from its saved site.
- **Horizon profile:** a mount that stops using a saved site but stays where it was now keeps the site’s horizon, so drift alignment still passes over blocked stars.
- **Park positions from the simulator:** choosing a real mount in place of the simulator on the Setup page now removes the simulator’s park and home positions, as the wizard does.
- **Changing the mount type on Setup:** park and home positions made for the old type are now removed, as in the wizard. A dialog asks first and says what else changes with the type.

## [0.1.5] - 2026-12-24

### Fixed

- **Sites across the equator:** park and home positions now follow a site that moves to the other hemisphere, however it was changed. If they are turned when a mount connects, an alert asks you to check them before parking.
- **Two open Sites pages:** saving one no longer puts back what the other had changed. Only the boxes changed on a page are written.
- **Pole-star clock site:** a site deleted in another window can no longer be linked to a mount, and a mount whose site is gone no longer shows the first saved site as its own.
- **Example site:** choosing a real mount in place of the simulator now removes the example site, in the wizard and on Setup, so you choose your own before connecting.
- **Horizon limit on Setup:** a mount being set up on the Setup page now starts with the same 0° horizon limit as in the wizard. Mounts already set up are not changed.

## [0.1.4] - 2026-12-23

### New

- **Points tab (pointing model):** records each sync and measures your mount’s pointing errors, including polar alignment. This version measures only; it does not correct pointing. Turn it on with **Pointing model** in Server Settings.
- **Watchdog at a glance:** an amber shield shows when the client watchdog is armed, and the time it will act, on the mount’s page, the phone’s hand control and the Overview.
- **Polar tab:** a pole-star clock (also on the phone) and a drift alignment run through PHD2.
- **Guided tours:** a **Tour** button on the pages and tabs, which can read aloud. Turn them off in Server Settings.
- **Phone hand control:** new Actions, Settings and Gauges pages, a View menu and a status bar.
- **Health history:** **Last Captured** on the Overview lists each time a mount’s health went amber or red since you last looked.
- **Several mounts on one port:** you can now set them up; only one of them can connect at a time.
- **Reconnect attempts:** a setting on Setup, with help for when the connection drops.
- **Desktop window:** if it cannot reach the server, it says so and lets you change the address.
- **Support** link in the menu.

### Changed

- The Overview table uses the whole width of the window.
- The **Charts** tab is now **Plots**, and the **3D Model** tab is now **3D**.
- **Notices** has a tab for each mount, search and ordering. A click marks a notice read; read notices stay until you remove them.
- **Logs** page: tick-box filters, and a **Live view to file** separate from the Monitor log.
- **Setup wizard:** asks which mount first, and warns before starting over on one that is already set up.
- **Phone:** Unpark, tracking, connect, disconnect and switching mounts ask first. **Stop** still acts on touch, then offers to turn tracking off.
- **Watchdog:** always warns before acting, shows what it is waiting for, and a phone page left open no longer holds it off for ever.
- **Phone alerts:** an alert that is still open is tried until it gets through, and a late one says when it happened.
- **Phone alerts:** if you change the ntfy server, type the access token again. Support packages hold no ntfy topic.
- Connected mounts stand out on the Overview and in the menu, and the number of connected programs is shown on the Connect button.
- Closing the server closes its desktop window, and the server now closes properly when another program asks it to.

### Fixed

- Pulling a mount’s cable raises fewer notices, in plain words: the tries at reopening the port are only logged.
- **Settings:** an out-of-date “parked” flag is no longer trusted; a missing settings file is recovered from its backup; saving from one browser tab no longer undoes changes made in another.
- **GS Server import:** park positions could be mirrored; **Park at horizon** and custom gearing were lost; installs in some folders were not found.
- **Mount import:** park positions are turned to suit the mount they are imported to, the preview shows everything that changes, and an import can be undone.
- **Setup wizard:** alignment, custom gearing, guide rates, park positions and the home position are now handled correctly for more mounts.
- **PEC:** a sync no longer moves the curve, PHD2’s data is read the right way round, and the mount’s PPEC can no longer correct at the same time.
- **Sync:** the position is written once the axes have come to rest.
- **Watchdog:** **Keep going** always works, and stopping a watchdog park is no longer reported as a failed park.
- **Mount health:** a moving axis that should be still, low voltage and the aftermath of a serial fault now show amber.
- **Phone:** **Park** works again after **Unpark**, and several faults in the direction buttons are fixed.
- **Phone access security:** changing the PIN now signs out open phones, repeated wrong PINs stop PIN entry for a day, and another web page on the server computer can no longer get in without the PIN.
- **Phone alerts:** a redirect is no longer counted as delivered, “cleared” can no longer arrive before its alert, and a server with every mount simulated, or running on a support package, sends nothing.
- **Update check:** release numbers are read more reliably, one bad release no longer hides the others, and a change to its settings applies at once.
