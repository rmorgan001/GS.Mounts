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
| 4 | `mount-health.md` | Alerts on, and may act on, a failing mount | Reviewed 2026-12-23. Findings 3, 5 and 8 open; see below |
| 5 | `polar-tab.md` | Tells the owner which way to turn the adjusters | Reviewed 2026-12-23. Findings open; see below |
| 6 | `skywatcher-rate-fault-test.md` | A fault test run against a real mount | Not started |
| 7 | `settings.md` | Every other feature reads them | Not started |
| 8 | `mount-import.md` | Can overwrite a mount's settings | Not started |
| 9 | `gsserver-import.md` | Brings in settings from another program | Not started |
| 10 | `update-check.md` | Fetches from outside | Not started |
| 11 | `phone-alerts.md` | Sends alerts off the machine | Not started |
| 12 | `setup-wizard.md` | Marked "not yet built": spec only | Not started |
| 13 | `notices.md` | Display | Not started |
| 14 | `popout-notices.md` | Display | Not started |
| 15 | `sites.md` | Saved places | Not started |
| 16 | `mount-gauges.md` | Display | Not started |
| 17 | `new-install-defaults.md` | First-run values | Not started |
| 18 | `panel-switches.md` | Display | Not started |

## Polar tab findings, open

From the review of 2026-12-23, by a higher model, reading the code. 1 to 5 were checked against the code; the rest
not yet. No build, PHD2 or mount was used.

1. After an overshoot the card says to keep turning: it compares the size of the drift, not its sign.
2. The altitude stage takes no refraction out: a perfect mount at the default star height reads about 3 to 4′, over the
   2′ target.
3. The altitude figure is not corrected for the star's hour angle (3.81 holds only 6 h from the meridian), so it can
   read low and be marked Done, with the azimuth error mixed in.
4. Turning a knob can lose the guide star, and **Measure again** never picks a new one.
5. PHD2 can be left with Dec guiding Off, unsaid: the mode is kept only in memory and shares one time limit.
6. The mount is not checked again after the slew (park, slew, flip, tracking off, disconnect).
7. The target goes stale: fixed before the confirm question, and never slewed back.
8. Pole clock: "Direct sky view" ignores the image orientation that the screen says is in use.
9. The clock card's "turn RA home" and "tracking is on" advice would end a drift run beside it.
10. The refraction switch moves nothing and tells the owner to aim higher, which would add it twice.
11. Failed PHD2 reconnects can leave listeners behind, counting each frame several times.
12. An alt-az mount on the phone is told the site is not known.

Also: the spec divides by cos(Dec), which is wrong; the azimuth figure needs dividing by cos(latitude) at the base;
PHD2 is not stopped before the slew; a PHD2 paused by hand leaves the stage waiting for ever.

## Mount health findings

From the review of 2026-12-23, by a higher model; the ones marked fixed were checked against the code. Health sends no
commands to the mount. Not tried on a mount.

1. *Fixed 2026-12-23* (Amber). An axis moving when it should be still left health Green.
2. *Fixed 2026-12-23* (Amber). After a serial fault recovered, health went Green while the mount stood stopped.
3. **Your call.** Disconnecting with "the mount may still be moving" open turns the dot Grey. Should Grey give way to
   Red then?
4. *Fixed 2026-12-23.* "Last Captured" took the colour of the last episode, so a later Amber hid a Red.
5. *Partly fixed 2026-12-23.* Red "limit reached" while tracking within the allowance. **Your call:** with a limit's
   action set to Nothing health still goes Red, and it may be the only warning there is.
6. *Fixed 2026-12-23* (Amber). Low supply voltage never coloured health.
7. *Fixed 2026-12-23.* One lost reply counted two to four times, and could be Red just after connecting.
8. Open. The first ten minutes assume a 50 ms round trip for every link, and a link bad from the start becomes its
   own baseline.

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
