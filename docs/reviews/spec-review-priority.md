# Spec review priority

Reviews of each spec and the code built from it, by a higher model. Ordered by how much a fault could harm a real
mount or the data taken with it. The order was set from each spec's title and opening lines, so change it freely.

Status: **Not started**, **In progress**, **Reviewed** (findings open), **Done** (findings dealt with).

| # | Spec (`docs/specs/`) | Why it sits here | Status |
| --- | --- | --- | --- |
| – | `pec.md` | Changes the tracking rate | Reviewed 2026-12-22. Fixed but for English-only engine errors; see below |
| 1 | `client-watchdog.md` | Parks or stops the mount by itself | Reviewed 2026-12-22. Dealt with; a hung program and a server crash not covered |
| 2 | `pointing-model.md` | New code, about to be used on a real mount | Reviewed 2026-12-22. Dealt with 2026-12-23; see below |
| 3 | `hand-control-mobile.md` | Moves the mount from a phone | Reviewed 2026-12-23. Fixed 2026-12-23; see below |
| 4 | `mount-health.md` | Alerts on, and may act on, a failing mount | Reviewed 2026-12-23. Findings dealt with; see below |
| 5 | `polar-tab.md` | Tells the owner which way to turn the adjusters | Reviewed 2026-12-23. Findings fixed; see below |
| 6 | `skywatcher-rate-fault-test.md` | A fault test run against a real mount | Reviewed 2026-12-23. Findings fixed, not yet run on a mount; see below |
| 7 | `settings.md` | Every other feature reads them | Reviewed and findings fixed 2026-12-23 |
| 8 | `mount-import.md` | Can overwrite a mount's settings | Reviewed and findings fixed 2026-12-23 |
| 9 | `gsserver-import.md` | Brings in settings from another program | Reviewed and findings fixed 2026-12-23 |
| 10 | `update-check.md` | Fetches from outside | Reviewed 2026-12-23. Findings open; see below |
| 11 | `phone-alerts.md` | Sends alerts off the machine | Reviewed 2026-12-23. Findings open; see below |
| 12 | `setup-wizard.md` | Changes a mount's setup; built since it was listed | Reviewed and findings fixed 2026-12-23 |
| 13 | `notices.md` | Display | Not started |
| 14 | `popout-notices.md` | Display | Not started |
| 15 | `sites.md` | Saved places | Not started |
| 16 | `mount-gauges.md` | Display | Not started |
| 17 | `new-install-defaults.md` | First-run values | Not started |
| 18 | `panel-switches.md` | Display | Not started |

## Phone alerts findings, open

From the review of 2026-12-23, by a higher model, with fakes and a local listener; nothing sent to a real service.

High:

1. After an outage an alert still open is never sent: it is dropped (Warning after about 2.5 min, others after 1 h)
   but counted as sent, and the next good send clears the failure notice. The spec says to drop it, so it changes too.
2. Saving Server Settings from a tab left open turns phone alerts back to what that tab loaded, and deletes header
   secrets added since.
3. A redirect counts as delivered: a 301 turns the POST into a GET with no message.

Medium:

- A rate limit outlives its fix (a new token), for up to weeks, while **Send test** succeeds.
- A support snapshot keeps the topic and "on", so running it sends to that user's phone. Simulate-all sends too.
- The ntfy topic, which works as a password, is logged and exported in clear.
- The ntfy token follows a changed server address; a redirect forwards the webhook header and message.
- The size of a response is not limited.
- "Cleared" can arrive before the alert it clears, and ntfy, Discord and Slack messages carry no time.
- `park.notsaved` is in no alert group, so it is never sent.
- Setting the PC clock back holds alerts for as long as it was set back.
- A channel on with its secret missing says nothing until an alert is lost.

Low: queued alerts are still sent after alerts are turned off; an emergency cancel is tried once; an alert raised while
closing is not sent; a fourth Critical in a cooldown is held (not in the spec); the ntfy test goes at low priority; the
quota notice never clears; a crash message can carry a file path.

## Update check findings, open

From the review of 2026-12-23, by a higher model, with a fake server and clock.

High:

1. Releases numbered as the release rule says (patch of two digits, 0.1.04) are not versions to the check: 0.1.3 says
   "Up to date", and a 0.1.04 build calls itself a developer build and never checks.

Medium:

- A cache file with wrong content, or `"updates": null` in the settings, stops the server starting.
- Only the newest 10 releases are read, so a full release behind 10 pre-releases is not seen.
- Changing the update settings does nothing until the next check, and turned off, the button stays.
- The size of a response is not limited.

Low: a clock once ahead stops the daily check; a check can be 48 h late; failed checks repeat at every start; one odd
release discards the answer; skipping a beta hides older full releases; long release text is not shortened; an
unexpected fault ends the daily check without a log line.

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
