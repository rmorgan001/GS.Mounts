# Changelog

What changed in each release of GreenSwamp Mounts. Downloads are on the [Releases page](https://github.com/rmorgan001/GS.Mounts/releases).

**Making a release:** in one pull request, move what's under **Unreleased** into a new `## [x.y.z] - yyyy-mm-dd` section and set the version (`<Version>` in `Directory.Build.props` and `MyAppVersion` in `installer/GreenSwampMountsSetup.iss`). The patch goes up by one each release, written without a leading zero (0.1.4, then 0.1.5): version 0.1.3 cannot read a number like 0.1.04, so would never offer it. Merge it, then push the tag `vx.y.z` on that merge. The release workflow uses that section as the release's notes, and stops if the tag and the version in the files disagree.

Keep **Unreleased** up to date as you go: one entry per change, each saying what it means for the user.

## [Unreleased]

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
- **PEC:** renaming the curve that is playing no longer shifts the correction along the worm. This affected curves imported from EQMOD or PEMPro.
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
