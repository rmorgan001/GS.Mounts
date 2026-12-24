# Spec review priority

Reviews of each spec and the code built from it, by a higher model. Ordered by how much a fault could harm a real
mount or the data taken with it. The order was set from each spec's title and opening lines, so change it freely.

Status: **Not started**, **In progress**, **Reviewed** (findings open), **Done** (findings dealt with).

| # | Spec (`docs/specs/`) | Why it sits here | Status |
| --- | --- | --- | --- |
| – | `pec.md` | Changes the tracking rate | Reviewed 2026-12-22. Fixed but for English-only engine errors; see below |
| 1 | `client-watchdog.md` | Parks or stops the mount by itself | Reviewed 2026-12-22. Dealt with; a hung program and a server crash not covered |
| 2 | `pointing-model.md` | New code, about to be used on a real mount | Reviewed again 2026-12-24; findings fixed, see below |
| 3 | `hand-control-mobile.md` | Moves the mount from a phone | Reviewed 2026-12-23. Fixed 2026-12-23; see below |
| 4 | `mount-health.md` | Alerts on, and may act on, a failing mount | Reviewed 2026-12-23. Findings dealt with; see below |
| 5 | `polar-tab.md` | Tells the owner which way to turn the adjusters | Reviewed 2026-12-23. Findings fixed; see below |
| 6 | `skywatcher-rate-fault-test.md` | A fault test run against a real mount | Reviewed 2026-12-23. Findings fixed, not yet run on a mount; see below |
| 7 | `settings.md` | Every other feature reads them | Reviewed and findings fixed 2026-12-23 |
| 8 | `mount-import.md` | Can overwrite a mount's settings | Reviewed and findings fixed 2026-12-23 |
| 9 | `gsserver-import.md` | Brings in settings from another program | Reviewed and findings fixed 2026-12-23 |
| 10 | `update-check.md` | Fetches from outside | Reviewed and findings fixed 2026-12-23 |
| 11 | `phone-alerts.md` | Sends alerts off the machine | Reviewed and findings fixed 2026-12-23 |
| 12 | `setup-wizard.md` | Changes a mount's setup; built since it was listed | Reviewed and findings fixed 2026-12-23 |
| 13 | `notices.md` | Display | Reviewed 2026-12-24. Findings dealt with 2026-12-24; see below |
| 14 | `popout-notices.md` | Display | Reviewed 2026-12-24. Findings dealt with 2026-12-24; see below |
| 15 | `sites.md` | Saved places | Reviewed 2026-12-23. Findings dealt with 2026-12-24; see below |
| 16 | `mount-gauges.md` | Display | Reviewed 2026-12-24. Findings dealt with 2026-12-24; see below |
| 17 | `new-install-defaults.md` | First-run values | Reviewed 2026-12-23. Findings dealt with 2026-12-24; see below |
| 18 | `panel-switches.md` | Display | Reviewed 2026-12-24. No fault found |

## Notices findings

From the review of 2026-12-24, by a higher model, of `notices.md` and `popout-notices.md`, on a scratch copy.
No high findings. The medium ones are fixed, with tests (the pop-out one not tried in the desktop window). "Run" means a probe test showed it; "read" means from the code.

Medium, fixed 2026-12-24:

1. In the desktop window, a pop-out's notice badge and "more" button do nothing: the pop-out drops the request for a
   server page. Read; not tried in the desktop window.
2. "Session log at that time" can open another mount's log: the link carries no mount. Run.
3. **Mark all read** also marks notices hidden by the search box or severity filter, or beyond the first 50. Run.
   Now it leaves the hidden ones; those past the first 50 it still takes, as the page says how many there are.

Low, dealt with 2026-12-24 (5 was already closed by the one count a tab now shows):

4. A notice raised again as Warning keeps the Error level it had while unread. **Decided: no change**, and `notices.md`
   now says why. Lowering it would hide a failure nobody had seen, and listing it anew would send a phone a false
   "cleared".
5. The page can open on "No notices" while the menu counts unread Info.
6. The tooltips of **Remove read** and **Mark all read** say the wrong thing, in all five languages. Fixed, with tests.
7. `/notices?slot=7` selects no tab. Fixed, with tests.

`popout-notices.md` is brought up to date.

## Mount gauges and panel switches findings

From the review of 2026-12-24, by a higher model, on the simulator and fakes. No high findings, and no fault
in the panel switches. No browser, no mount.

Medium, fixed 2026-12-24, with tests:

1. One lost poll resets the axis-speed dial, so on a link losing 1 poll in 8 a creeping axis is never flagged. A failed
   poll republishes the last sample time, and the meter clears on a time that is not later. Run.
2. The PEC worm ring is not grey while a curve marked out of sync plays after "Use anyway". Run at the engine.

Low, dealt with 2026-12-24, with tests:

3. Limit headroom reads wrong during a hand move with tracking on; the mount is still stopped correctly. Fixed.
4. The supply voltage keeps its last figure when a read fails. No figure is shown until it is read again; a low
   voltage warning already raised stays.
5. The speed dials judge speed, not direction. **Decided: no change**, and `mount-gauges.md` now says so. Which way is
   right depends on the hemisphere, the pier side and the rate offsets, and a wrong guess would raise false alarms.
6. A dial with no measurement still shows a state word. Fixed.

`mount-gauges.md` now greys the ring as `pec.md` says, which the code already did.

## Sites findings

From the review of 2026-12-23, by a higher model, on a scratch copy. The three medium ones are fixed, with tests; none
tried in a browser or on a mount. "Run" means a probe test showed it; "read" means from the code.

Medium, fixed 2026-12-23:

1. Park and home positions did not follow a site moved across the equator, except in the wizard and the imports. They
   are now turned when the mount next connects, with an alert.
2. Two open Sites pages: the later Save put back what the other had changed. Only what was changed on a page is written.
3. The pole-star clock could link a site deleted meanwhile, and showed the first site as a mount's when its own was
   gone.

Low, fixed 2026-12-24, with tests:

4. An elevation from -500 to -300 m was accepted and the ASCOM transform refused it. It is converted as -300 m.
5. A mount detached from its site lost the horizon profile. It keeps it while it stays on the spot. The old behaviour
   was a choice recorded in the Polar plan and Help, both now changed.
6. A client writing the same place rounded detached the mount from its site. Within about 30 m nothing changes.

Low, fixed 2026-12-24, with tests:

7. Deleting a site ignores pointing models that name it. A deleted site is no longer a model's default.
8. A read-only sites file saves only in memory and the Sites page does not say; a dropped entry is only logged. The
   page shows what is wrong with the file, and counts the entries it cannot use.
9. The GS Server import also matches temperature; the longitude "did you mean" check is only in the wizard. The
   temperature match is meant, and `sites.md` now says so. The longitude check is on the Sites and Setup pages too.

## New install defaults findings

From the review of 2026-12-23, by a higher model. No high findings; first-start values match the spec.

Medium, fixed 2026-12-23:

1. Mount 1 changed from the simulator to a real mount kept the example site in Florida. The wizard and Setup now take it
   away, and say so.
2. A mount set up on the Setup page had no horizon limit; the wizard gives 0°. Setup now offers 0° for a mount being set
   up. Mounts already set up are left as they are.

Low, dealt with 2026-12-24:

3. A first start that fails half way is never completed. It is finished at the next start, with tests.
4. The installer's language is not carried to the pages. **Decided: no change** (setup never writes settings), and
   the spec now says so.
5. The spec does not say the first-run state of newer features. It does now.

Low, fixed 2026-12-24:

6. On Setup the first start's "Park Home" position survived a change of mount type (part of finding 1). A real mount
   put in the simulator's place now takes none of its positions, and changing the type of any mount set up there drops
   them too, with a note before Save.

## Phone alerts findings, fixed 2026-12-23

From the review of 2026-12-23, by a higher model. Tested with fakes and local listeners; nothing sent to a real
service, and no phone tried.

High, all fixed: an alert still open is tried until it gets through; the card saves only what was changed on it; a
redirect is not followed and is not a delivery.

Medium, all fixed: **Send test** lifts a rate limit; support packages and staged runs send nothing; the topic is not
logged; a token does not follow a changed server; answers are limited; "cleared" cannot overtake its alert and late
messages say when; `park.notsaved` is in Faults; a clock set back holds nothing; a missing secret is said at once.

Low, all fixed or written into the spec.

Not fixed: emergency receipts are lost at a restart; the topic is still in exported settings, which must restore it.
That an alert raised while the server closes is now sent is from reading the code, not tested.

## Update check findings, fixed 2026-12-23

From the review of 2026-12-23, by a higher model. Tested with a fake server and clock; the real GitHub was not asked.

All fixed, one high, four medium and seven low. Releases are numbered without leading zeros from 0.1.4: version 0.1.3
reads versions strictly, so it would never be told of a 0.1.04.

## Settings findings, fixed 2026-12-23

From the review of 2026-12-23, by a higher model, on the simulator. Tested with files and the simulator; nothing on a
mount.

High, all fixed: a stale "parked" flag (now dropped for a recovered or newer file and for another driver, mount type or
connection; a held file is waited for; an unsaved park raises an alert); a missing settings.json is recovered from its
backup; a second tab's Save writes only what that tab changed.

Medium, all fixed: park and home angles are checked; one bad driver value is reset alone; server settings change in one
step; a file held at start is waited for, and pages say when nothing is written; Setup names what waits for the next
connection.

Low: a negative driver version, baud, a pending Documents snapshot and the PEC step count at shutdown are fixed (the
last has no test of its own). Settings saved during a slew still apply when it ends, which is intended and now in the
spec.

A trade-off to know: the flag is kept when the same serial adapter moves to another port, but dropped when a port with no
adapter identity changes, even if Windows only renumbered it.

## Setup wizard findings, fixed 2026-12-23

From the review of 2026-12-23, by a higher model, at the view model and by reading. Fixed and tested at the view model;
not seen in a browser or tried on a mount.

High, all fixed: an equatorial-only model sets the alignment and a dual-use one asks for it to be checked; custom
gearing is shown and can be dropped; the home tick is asked for again when it may no longer be true; the guide card no
longer gives the German home position to every mount; carrying on past a limit needs the tick.

Medium, all fixed: a new driver drops the old mount's offsets; park positions follow the site; what was set or imported
for an alignment comes back with it; an imported park choice is one that is saved; a watchdog park position that has
gone is cleared; draft file errors are caught.

Low, all fixed: unreadable boxes say so; a saved site is linked; an import replaces typed text; Finish saves a new site
step 2 was skipped for; "not written to disk" is said; the temperature is kept; a true minus sign and º are read.

Limits of the fixes: gearing of another mount with the same driver cannot be told apart, only shown; a mount moved by
hand within 10 minutes of the tick is not noticed.

## Mount import findings, fixed 2026-12-23

From the review of 2026-12-23, by a higher model, at the service level. Tested with files and the simulator; nothing
imported onto a real mount since.

High, all fixed: park positions are turned for the target's hemisphere and driver; the limits preview and log show
everything they change; importing park positions keeps the mount's others; the driver and mount type are checked again
at Apply.

Medium, all fixed: a file naming a saved site offers it; what a file does not hold is not offered; mount type is read
whatever its capitals; what the source leaves unset is named; a change of USB adapter is shown; another open Setup tab
no longer undoes an import.

Low, all fixed: the spec now allows a shared port and the preview names the other mount; newer driver options are not
offered; Apply needs something ticked; duplicate park names are not imported; an import can be undone.

## GS Server import findings, fixed 2026-12-23

From the review of 2026-12-23, by a higher model, on a scratch copy. All fixes are in GS.Mounts. Tested with fixture
files and fakes; nothing imported onto a real mount since.

High:

1. Park positions were mirrored if the driver was chosen or changed after the import or its preview. Now park positions
   and limits need a saved driver, and Apply refuses if the driver or mount type changed since the preview.
2. "Park at horizon" (`HzLimitPark`) came in as no horizon limit. Now it parks there; a limit GS Server has off leaves
   the mount's own.
3. Custom gearing was dropped. Now it goes to the driver's custom steps, or a note says so.
4. A fork in "Left" polar mode imported with no warning. Now its positions and limits are not imported.
5. The automatic search looked only for `GS.Server.exe_Url_*`; `_StrongName_*` is now searched too.

Medium, all fixed: the wizard's Finish kept settings changed elsewhere, saves imported guide rates and shows rejected
values and notes; the USB adapter is kept while the port is the same and shown when it would go; park positions are
merged; damaged ones are rejected; values that are GS Server's defaults are said to be.

Low, all fixed: pulse minimums, Dec backlash and PPEC are mapped; the two sync settings are separate; a missing speed
is 9600; a newest version with no mount settings no longer hides an older one.

Left as they were: GS Server's RA backlash, Dec pulse as GoTo and custom worm teeth have no setting here and are listed
as not imported.

## Rate fault test findings, fixed 2026-12-23

From the review of 2026-12-23, by a higher model, of `Tools/skywatcher-rate-test/` as committed. The wire commands,
units and byte order match the driver, and Ctrl+C stops both axes. "Stand-in" means the reviewer made it happen there;
nothing was run on a mount. All ten points below are fixed in the script, against the stand-in only. The 20 degree
bound is still from where a run starts; the script now shows where that is and asks first. `stash@{1}` is left as it is.

Can leave an axis turning; fix before anyone else runs it:

1. The final stop takes any `=` to `:K` as stopped and never reads the status, so `:L` is not sent and no warning is
   given if the axis goes on. (Stand-in.)
2. After a silence, each axis is told to stop once and then given up on, even when the link comes back. (Stand-in.)
3. Reply lengths are not checked, so a clipped status reads as stopped; counts per revolution is unchecked too.
   (Stand-in for the status.)

Lesser safety points: the 20 degree bound is from wherever the run starts, so runs can add up (as the spec says; your
call); `Reset-Travel` has no time limit; `-MeasureSeconds` up to 600 lets a wrong 8x trial reach the bound.

Weakens the evidence; fix before results go to Sky-Watcher:

6. "Wrong before the action: 0" is also printed when it was never measured. At 0.5x a good axis is mostly unmeasured,
   and sometimes falsely wrong. (Stand-in.)
7. Any backward step of the controller clock is taken as a wrap: one bad value gives a confident false WRONG.
   (Stand-in.)
8. Low voltage is not reported, and a failed capability read silently skips the pPEC refusal.
9. The trace has no trial markers, and reusing `-OutDir` leaves the CSV, summary and trace disagreeing.
10. In the GoTo group, a GoTo can be judged finished before it starts. (Stand-in.)

The changes set aside in `stash@{1}` (2026-12-05) deal with part of 6 only. Their `seen` group repeats 10 and moves both
axes 10 degrees, which is more than the spec's "short GoTo" and needs your approval.

## Polar tab findings, fixed 2026-12-23

From the review of 2026-12-23, by a higher model, reading the code. All twelve are fixed, with tests. Nothing has been
tried with PHD2 or on a mount.

- Altitude refraction (finding 2) is reported, not removed: the camera's Dec sign is not known. To remove it, take the
  sign from a small known Dec move or from PHD2's calibration.
- The altitude cut-off is |sin H| of 0.5, not the review's 0.7, which would have refused UK sites with a modest tree
  line.

Small points left as they are: the altitude side tie always goes east; "neither side reachable" gives one general
sentence; the provisional Sky-Watcher dial is warned of only in the settings tip and Help.

## Mount health findings

From the review of 2026-12-23, by a higher model; the ones marked fixed were checked against the code. Health sends no
commands to the mount. Not tried on a mount.

1. *Fixed 2026-12-23* (Amber). An axis moving when it should be still left health Green.
2. *Fixed 2026-12-23* (Amber). After a serial fault recovered, health went Green while the mount stood stopped.
3. *Decided 2026-12-23: no change.* Disconnecting with "the mount may still be moving" open turns the dot Grey. It
   does not stay Red; the notice is what remains.
4. *Fixed 2026-12-23.* "Last Captured" took the colour of the last episode, so a later Amber hid a Red.
5. *Fixed 2026-12-23.* Red "limit reached" while tracking within the allowance. Decided: a limit whose action is
   Nothing still goes Red, and says nothing will stop the mount.
6. *Fixed 2026-12-23* (Amber). Low supply voltage never coloured health.
7. *Fixed 2026-12-23.* One lost reply counted two to four times, and could be Red just after connecting.
8. *Fixed 2026-12-23.* A link slow from the start became its own baseline; it can no longer be learned as slower than
   the 50 ms expected. That figure is still the same for every kind of link.

Also: the spec says the clock is unknown when the Windows Time service is stopped, and the code ignores a stopped
service on purpose; a fault turning Red after **Clear** in the same run is not counted; pulse latency has no limit in
milliseconds.

## PEC findings

From the review of 2026-12-22. All ten confirmed by reading the code; fixed 2026-12-23 except as said. None tried on a
mount.

- *Fixed.* **Reset to defaults** also reset gain and phase shift on screen while a playing curve kept its old ones, with
  no confirmation.
- *Fixed.* Choosing another curve during playback skipped the out-of-step and worm-size checks.
- *Fixed.* Tonight's PEC played a capture with no quality check. It now keeps, but does not play, one that explains
  less than half of the errors.
- *Fixed.* Turning the PEC tab off did not end a capture.
- *Fixed.* The mount's own PPEC could run at the same time and correct twice.
- *Fixed.* Nothing said a typed worm period must be very accurate.
- *Fixed.* Resync overwrote the curve with no undo. The curve as it was is now kept beside it.
- *Fixed.* A refused capture stopped playback.
- *Fixed.* The tab could not show whether PEC helps: drift is now out of the live figure, and the figure from the last
  capture is shown beside it.
- *Partly fixed.* Misleading messages: the three wrong ones are put right. Engine errors are still English only.

## Client watchdog findings

From the review of 2026-12-22, by reading the code. Not yet confirmed one by one.

1. *Told, 2026-12-22.* One program that keeps calling hides another that has crashed, so the mount is never parked. The owner chose a phone warning, not a park: a crashed program now raises one while the mount is left going. A program that hangs without exiting is still not caught.
2. *Fixed 2026-12-22.* It could park with no warning, after a long PEC capture or when the time was shortened in Setup.
3. *Fixed 2026-12-22.* **Keep going** did nothing when "Using the web pages counts" was unticked.
4. *Fixed 2026-12-22.* A hand control page left open held off the park. It now shows the warning with **Keep going** instead.
5. *Fixed 2026-12-22.* Stopping a watchdog park was reported as a failed park, with tracking turned off.
6. *Decided 2026-12-23: no park.* Closing NINA normally stops the mount without parking it. The spec now says so.
7. *Fixed 2026-12-23.* A lost last client could close the mount during a PEC capture or auto home.
8. *Fixed 2026-12-23.* Nothing showed whether the watchdog was armed, held off or had acted. The state bar says, and the session log records each change.
9. *Fixed 2026-12-23.* Its alerts, including "could not park", did not colour the mount's health.
10. *Fixed 2026-12-23.* Park was offered, and was the default, with no saved park position. Tracking is now stopped instead.
11. *Fixed 2026-12-23.* A repeated stop could halt a slew, park or move started just after the first. Confirmed by test.
12. *Fixed 2026-12-23.* A running drift alignment now holds it off. A spiral search is stepped by hand and needs no guard; shutdown stops the mount itself. **Still open:** a server that crashes is not covered.

## Pointing model findings

From the review of 2026-12-22, by reading the code and fitting made-up syncs. Not yet confirmed one by one.

1. *Fixed 2026-12-23* for syncs spread over time: the model goes Suspect and hides the polar figure. Syncs taken close together still cannot be told apart, so the card and guide state the requirement.
2. *Fixed 2026-12-23.* South of the equator, east/west and high/low were both reversed. MA and ME are now turned to the raised pole wherever they are shown or reported, and checked against the geometry with the simulator. Not tried on a southern mount.
3. *Fixed 2026-12-22.* The hour-angle span counted both pier sides as 12 hours apart, so the 3 h and 4 h conditions passed by themselves.
4. *Fixed 2026-12-23.* The ± was one standard error and averaged the 15″ floor away. The polar figure’s ± is now twice the root of the standard error squared plus the floor squared; the terms table still gives standard errors. The floor’s size and the factor of 2 are a judgement, not measured on a mount.
5. *Fixed 2026-12-23.* The polar figure still showed while Suspect or the reference was unconfirmed: card, phone, drift card and 3D view now hold it back and the card says so.
6. *Said on the card 2026-12-23.* The drift check compares sizes only, and can pass on one axis. The check itself is as the spec (6.5) has it; making it need both stars would be a change of spec.
7. *Fixed 2026-12-23.* "Turn a screw": an azimuth turn shows as turn × cos(latitude). Now in the guide and the polar figure’s help.
8. *Fixed 2026-12-22* on the Points card and 2026-12-23 on the phone. The card said where the pole is, not which way to turn.
9. It measures from the true pole; tools aiming at the refracted pole differ by about 1′. *Said in the guide, the card’s help and “Is it working?” 2026-12-23.*
10. *Fixed 2026-12-22.* **Pole adjusted** acted on one click. It now asks first, and since 2026-12-23 the series it starts can be undone.
11. *Fixed 2026-12-23.* The 30′ "figures are approximate" limit (spec 5.3) is now built: Polar Trusted is withheld.
12. *Fixed 2026-12-23.* A refraction failure reached only the log. The card now says how many syncs were used without it.

The review judged that the raw frame does stay true through a sync write. That is from the code, not from a mount.

## Pointing model findings, second review

From a review of 2026-12-24 by a higher model, of the code at 0ef9358, mostly of what was built after the first review.
Run with probe tests on the simulated mount unless marked "read". **All fixed 2026-12-24**, and the probe scenarios run again against the fixes. The raw frame, equations, signs and storage
held up, as did an ordinary undo and copy, and the southern polar error.

High:

1. The score rates bad models highly. It uses only the last 10 misses of syncs still in the fit, times coverage, so
   syncs set aside, the fit's residual and the number of syncs do not count; re-syncing one target raises it.
2. Syncs sent in the wrong coordinates count as good once their series is not the current one: the model scores again,
   appears in Top models and can be copied.
3. Copying tube A's series back after a series with tube B fits A's syncs with B's cone error, and can score 100.
4. **New sync series** in one model ends the running series of the others, with no undo there; in one case the trash
   can goes back past a series to an older one.

Medium:

5. **Copy to New** accepts a pole that has moved by much more than a small bump when the 3 new syncs are close together.
6. Copy a series, delete the original, then undo the copy: the copied syncs are gone.
7. Switching to another model and back clears Suspect with no new sync.
8. Top models can steer away from the right model: the one in use drops off after a reconnect, a reset model keeps its
   score, and a narrow new series hides a good older one.

Low:

9. Undoing a series begun by "Moved" sets the position to Valid over a later doubt.
10. After a crash cuts the points log's last line short, the next good sync is lost with it.
11. The undo dialog's count leaves out syncs waiting to be confirmed.

Not looked at: a browser or two open pages, a real mount, a full restart, import from another computer, permanent-pier
sessions.

## Hand control findings

From the review of 2026-12-23, by reading the code, some with a test against the simulator. Not tried on a phone.

1. *Fixed 2026-12-23.* **Stop** asked before stopping, and the question cancelled itself after 10 s. It stops on touch again, then offers tracking off.
2. *Fixed 2026-12-23.* A direction pressed just as another program started a GoTo could lose the 300 ms cut-off.
3. *Fixed 2026-12-23.* A direction button that greyed out under the finger could miss the lift. Not yet tried on a phone.
4. *Fixed 2026-12-23.* The banner said "mount stopped" while the mount could be slewing or tracking; the Actions page never showed it.
5. *Fixed 2026-12-23.* Confirming "tracking off" could turn tracking on if it had changed meanwhile. PEC and PPEC the same.
6. *Fixed 2026-12-23.* **Stop** was greyed until the phone had pressed Connect, and the Actions page’s sheets covered it.
7. *Fixed 2026-12-23.* With network access on, a hostile web page open on the server computer might reach the full interface without a PIN.
8. *Fixed 2026-12-23.* Changing the PIN did not disconnect a phone that already had the page open.
9. *Slowed 2026-12-23.* 100 wrong PINs in a day now stop PIN entry for a day. Three digits are still only three digits.
10. *Fixed 2026-12-23.* Just after opening, the first press could move at about 1°/s instead of the speed shown.
11. *Fixed 2026-12-23.* At an east or west limit with Reverse E/W on, the wrong button was greyed.
