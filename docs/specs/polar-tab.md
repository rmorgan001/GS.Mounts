# GS.Mounts Polar tab spec
Dec 19, 2026 · from @rob's spec, as pasted
Purpose and scope
Each mount slot gets a Polar tab, beside its PEC tab, holding two flip cards: a Pole-star clock for polar-scope alignment and a Drift alignment helper that uses PHD2. Each card shows its tool on the front and all of its settings on the back.
• Pole-star clock: works offline, never moves the mount except on an explicit “Rotate RA to polar-scope home” button. Equatorial mounts only.
• Drift alignment: measures declination drift through PHD2 and reports azimuth and altitude error in arcminutes, with live feedback while the user turns the knobs. Slews only after the user confirms each one.
• Out of scope: plate-solving polar alignment (SharpCap, NINA TPPA do this already), automatic knob motors, and alt-az mounts. On an alt-az slot the tab shows “Polar alignment applies to equatorial mounts only”.
Layout
The two cards sit side by side; each turns over on its gear icon to show its settings.
[widget]
Top row: the fronts as the user works with them. Bottom row: the same cards turned over. Values shown are examples.
Flip card behaviour
Both cards share one component, FlipCard, so they behave the same way.
• Front = the tool. Back = every setting that tool uses; there are no settings anywhere else on the Polar tab or in Server Settings for these tools.
• A gear icon in the front’s top-right corner flips to the back. The back has Save and Cancel at the bottom; both flip back to the front. Cancel discards unsaved changes.
• The flip is a 3D turn about the vertical axis, 400 ms. With the OS “reduce motion” setting on, it becomes a 150 ms crossfade.
• Only one side is in the tab order and the accessibility tree at a time; focus moves to the first field on the back after flipping, and to the gear icon on return.
• A card can’t flip while its tool is running a step that moves the mount or talks to PHD2; the gear icon is disabled with the tooltip “Stop the measurement first”.
• The two cards flip independently. Layout: side by side at 1024 px wide and up, stacked below that; both sides of a card keep the same height so the page doesn’t jump.
• Settings are saved per mount slot in that slot’s settings JSON, under a polar section.
Pole-star clock card
The card shows where the pole star should sit on the polar-scope reticle right now, for this mount’s site, updating once a second.
Front
• A drawing of the reticle: the pole at the centre, the star’s circle, clock numerals 12 / 3 / 6 / 9, and a dot where the star should be.
• Below it, large: “Polaris at 10:28” (or Sigma Octantis in the south), plus hour angle HA 15h04m12s and local sidereal time in smaller text.
• Site line: site name, latitude, longitude, and UTC, so the user can see what it is computed from.
• RA home check: on most polar scopes the reticle turns with the RA axis, so the clock is only right with the RA axis at its home position. When the mount reports RA away from home by more than 1°, an amber note shows “Turn RA to home first” and a Rotate RA to polar-scope home button (confirm dialog, then a normal slew through the FIFO; Stop works as everywhere else).
• Unparked mount with tracking on: a note suggests turning tracking off while using the polar scope.
• While a drift alignment runs on the slot, neither note is shown and the server refuses to turn RA home.
• With the direct sky view the image orientation does not apply (greyed out), and the card says it is drawn as seen by eye.
Calculation
1.  Star position: Polaris J2000 RA 02h31m49.09s, Dec +89°15′50.8″; Sigma Octantis J2000 RA 21h08m46.9s, Dec −88°57′23″. Precess and nutate to the current date (apparent place) with the ASCOM Platform 7 Transform / SOFA routines already in the project.
2.  Local apparent sidereal time from the PC clock and the site longitude.
3.  Hour angle HA = LAST − RA (apparent), 0–24 h.
4.  Optional refraction: the card says how far refraction lifts the pole. The dot does not move, since placing the star on it already aims at the refracted pole; the note says to add nothing.
5.  Clock position from HA using the reticle convention chosen on the back. The Sky-Watcher mapping is confirmed against a SynScan hand controller before release (see the release gate in Acceptance tests).
Back (settings)
Setting    Default    Notes
Target star    Auto by hemisphere    Auto / Polaris / Sigma Octantis
Reticle convention    Sky-Watcher    Sky-Watcher / Direct sky view / Custom
Image orientation    Inverted (rotated 180°)    Inverted / Erect / Mirrored, for polar scopes and finders that differ
Custom rotation    0°    Extra rotation of the dial, for reticles with a different zero
Display    Clock (h:mm)    Clock / Degrees / Both
Refraction    Off    On uses site temperature and pressure if set, else standard atmosphere
Site    This mount’s site    Read-only, with a link to the sites manager
RA home tolerance    1°    Above this the “Turn RA to home first” note shows
On the phone page
The pole-star clock is also on the /hc phone hand-control page, since it is used at the scope.
• A Polar button in the status strip (equatorial mounts only) opens the clock full screen over the hand control; a Close button returns to it.
• Same reticle drawing, “Polaris at 7:32” readout and RA home note as the card front, sized for a phone: the dial fills the width in portrait, the left half in landscape.
• No back side on the phone: it uses the settings saved on the Polar tab’s card. A small line shows the reticle convention and orientation in use, so a mismatch is easy to spot.
• Rotate RA to polar-scope home works here too, with the same confirm dialog; the overlay keeps a full-width Stop at the bottom, as on every hand-control layout.
• Dark and red mode follow the hand-control page’s setting; the screen-wake lock stays on while the overlay is open.
• The direction pad is hidden while the overlay is open, so a thumb on the dial can’t move the mount.
Drift alignment card
The card runs a two-stage drift alignment: azimuth from a star near the meridian, then altitude from a star low in the east or west. GS.Mounts does the slews and the arithmetic; PHD2 measures the drift.
Front
• Two stage panels, Azimuth and Altitude, each with a status (Not started / Measuring / Adjusting / Done) and the last error in arcminutes.
• A live drift plot: Dec offset (arcsec) against time for the current measurement, with the fitted line and its slope in arcsec/min.
• A large error readout, e.g. “Azimuth error 6.4′ — keep turning this way”, coloured green under the target accuracy. The error and the way to turn are shown only while they stand: from the press of Measure again until the next report, and after the stage is stopped or fails, the readout says “Azimuth: last measured 6.4′” with no way to turn and no green. The last reading is still what the next measurement of the same run is compared with; a stage that failed or was stopped starts afresh, with nothing to compare with.
• Buttons: Start azimuth, Start altitude, Measure again, Stop. PHD2 link state (connected / guiding / star lost) in the card header.
Workflow, per stage
1.  Slew: pick a target (azimuth: hour angle 0, Dec 0 ± the back’s tolerance; altitude: near Dec 0, low in the east or west, at the target height above that side’s local horizon). The horizon is read where the star really stands, and the star placed again until the two agree, so that it stands the set height above a horizon that slopes; where the horizon climbs towards the meridian faster than the star can there is no star on that side, and with the side on Auto the other side is then taken (changed 2026-12-24: until then the horizon was read once more only, and the star could stand lower than set). Show it and ask the user to confirm the slew.
2.  Acquire: ask PHD2 to loop, auto-select a star and start guiding with Dec guiding off, so Dec drift builds up unchecked while RA is still guided. PHD2 finds a star in the last picture it took, so find_star is never sent until PHD2 has reported a picture it began after it was asked to loop: the second LoopingExposures after its answer, since the first may have been under way. It is waited for up to three of PHD2’s exposures and 15 s more (the exposure is read before each wait, since PHD2’s automatic one goes up when the star is lost; one PHD2 does not give is taken as its last answer, or as 15 s); each further look for a star waits for the next picture in the same way; with none by then the stage ends, and a try at reconnecting counts as failed (added 2026-12-29: until then the star could be found in a picture from before the slew). When PHD2 reports that it could not settle, as with a faint star it keeps losing, it is asked to loop, find a star and guide again, up to two more times; a further try on which it finds no star counts as one that failed, and after the last the stage ends with PHD2’s last reason. The stage ends with no further try when no star is found on the first try, when PHD2 refuses a request, when the connection is lost, and when guiding is found to have been stopped in PHD2 while it settled (added 2026-12-29: until then the first settle that failed ended the stage). A stop counts as made in PHD2 only when GuidingStopped comes after PHD2 has reported the guiding or the settling begun (StartGuiding, SettleBegin) for the guide that waits, since the stage’s own loop makes PHD2 report one too; the English words “Guiding stopped” in SettleDone are a second sign. After any other settle that failed, the last included, PHD2’s state is read (get_app_state): Stopped, Looping, Selected or Paused means that guiding was stopped there, while with any other state, or none to be read, the failure stands as a settle that failed. Stop or Loop clicked in PHD2 before its guiding has begun, while a star is still being found, is not told apart from a star not found. The time the star was chosen to allow for (see Report) counts one settle time limit, not three.
3.  Measure: after PHD2 settles, record each guide step’s Dec offset for the measurement time (default 3 min) and fit a straight line. Slope = drift rate in arcsec/min.
4.  Report: error ≈ 3.81 × drift (arcsec/min) ÷ |sin H| (altitude) or |cos H| (azimuth), in arcminutes, H being the star’s hour angle in the middle of the run. The declination does not come into it. An altitude star with |sin H| under 0.5 is refused when it is chosen, and so is one that would be under 0.5 by the middle of its measurement: a star in the east shows less of the error as it climbs, so the limit is also taken at the hour angle the star will have after the 2° of sky a slew question may let by before it is asked again (allowed for the slew too, and so also when no question is asked), PHD2’s settle time limit and half the measurement time. With the usual settings that is about ten minutes, and an east star must show 0.54 as it is chosen (changed 2026-12-25: until then the limit was taken only as the star stood when chosen, and one just over it showed too little at the report, as did every fresh star after it, placed at the same hour angle). The sky carries the star on while knobs are turned, and the cut-off is held to at the report too: a star that showed less than 0.5 of the error in the middle of its measurement has what is left of the other error magnified into its figure, so the card says so, gives no way to turn, does not offer the figure to the pointing model as a reference, does not compare the next figure with it, and Measure again slews to a fresh star first (added 2026-12-24). When the stage is Done is not changed by this: a figure under the target still ends it, with the note. Refraction also drifts the altitude star, and which way depends on the camera: the card gives what it reads as, and altitude is Done only if even that much against it leaves it under the target. The azimuth figure is also given as the turn at the base (÷ cos latitude). Below 10′ it is accurate enough to act on; above that, the card says “large error: use the pole-star clock first”.
5.  Direction (nudge test): the user turns the relevant knob a little; a star is found again, and the error compared with the one before. It is the errors that are compared, not the slopes: each measurement’s slope and its standard error are divided by what its own star showed (sin H or cos H, with its sign) at the hour angle it had in the middle of that measurement, so that the same error reads the same from a star the sky has carried on, or from a fresh one, though their slopes differ. The figure the card shows is the size of the error the advice is drawn from. An error that changed sign means “you have gone past: turn back a little”; else smaller means “keep turning this way” and larger “turn the other way”; a change inside twice the two errors’ combined standard error is “no clear change”. Before any of these, a new error inside twice its own standard error cannot be told from none, on whichever side it reads, and the card then says “as near as this measurement can tell: measure again, or stop here” and never “keep turning” (this matters while the stage is not Done: a target accuracy of 1′ or less, or poor seeing). Only a change between two measurements is used, which avoids depending on camera orientation, pier side and hemisphere signs.
6.  Adjust loop: re-measure and update the readout until the stage is Done. A star the sky has carried more than 10° is left for a fresh one first, and a slew question left so long that the target moved 2° is asked again.
7.  Finish: restore PHD2’s original Dec guide mode (first, with its own time limit), stop guiding, and leave the mount tracking where it is. The mode owed is written to disk before it is changed, and shown on the card with a button if it could not be put back. Only what the stage did is undone: one that ends before it had PHD2 loop (stopped or cancelled at the slew question, PHD2 not connected or not calibrated, a target refused) sends no stop and sets no guide mode, so a PHD2 that was guiding for its owner goes on guiding; a mode owed from an earlier run and found still Off is put back all the same, and a note of one is dropped when PHD2 has been given a mode since (changed 2026-12-24). No stage starts while the card’s button is putting a mode back, which takes a few seconds at most: the press is refused with the reason. Nor does one start while a stage that is done or has failed is still putting PHD2 back, which it says it is before it has: the Start buttons are greyed until then, and a press that arrives all the same is refused with the same reason (added 2026-12-25: until then such a stage was started, and the end of the last one cleared it, so that its question vanished or the mount slewed for a stage shown as idle). The card’s “still Off” line is drawn from the note on disk; PHD2 is not asked until the button is pressed or a stage starts.
Back (settings)
Setting    Default    Notes
PHD2 host    localhost    Name or IP of the PC running PHD2
PHD2 instance    1    Port = 4400 + instance − 1
Measurement time    3 min    1–10 min; longer is more accurate
Target accuracy    2′    Stage is Done below this
Azimuth star Dec tolerance    ±10°    How far from Dec 0 the meridian target may be
Altitude side    Auto    Auto / East / West. Auto uses the site’s horizon profile (below)
Altitude target height    20°    Above the horizon limit
Confirm each slew    On    Off is allowed but warns once
Settle    1.5 px for 10 s, timeout 60 s    Passed to PHD2’s guide call
Plot window    Whole measurement    Or last N minutes
Horizon profile (for Altitude side Auto)
Auto picks the side whose local horizon is lower, so the altitude star clears trees and buildings with the most margin.
• New site data: each observing site in the sites manager gets an optional horizon profile: a list of (azimuth °, altitude °) points, joined by straight lines, wrapping at 360°. No profile = a flat horizon at 0°.
• Editing: a table of points plus a small polar plot in the sites manager; import and export as a plain text file with one azimuth altitude pair per line, the format NINA uses for its horizon files.
• Choosing a side: for each side, find where the Dec 0 path is closest to azimuth 90° (east) or 270° (west), read the profile’s altitude there, and add the target height. Pick the side with the lower result. Ties go to the side further from the meridian limit.
• Neither side reachable (target above 60°, or past a limit): the card says why and asks the user to pick a side or lower the target height.
• The chosen side and the horizon altitude used are shown in the confirm dialog before the slew, e.g. “West: horizon 14°, target 34°”.
PHD2 integration
GS.Mounts talks to PHD2’s event server: a TCP socket (port 4400 for instance 1) carrying newline-terminated JSON. Events arrive unprompted; methods are JSON-RPC 2.0 requests on the same socket.
Call    Used for
get_app_state    Check PHD2 is connected to camera and mount before starting
get_pixel_scale    Convert Dec offsets from pixels to arcseconds
get_dec_guide_mode / set_dec_guide_mode    Save the user’s mode, set Off for a measurement, restore it afterwards
loop, find_star    Start exposures and auto-select a guide star after each slew
guide (with settle, recalibrate: false)    Start guiding; RA stays guided, Dec does not
stop_capture    End the stage
Event    Used for
GuideStep    DECDistanceRaw (pixels) and Timestamp per frame: the drift samples
SettleDone    Start the measurement clock, or find a star again if it did not settle
LoopingExposures    A picture taken while looping: the star is found in one begun after loop was asked
StartGuiding, SettleBegin    Tell guiding stopped in PHD2 from the stop the stage’s own loop causes
StarLost, LockPositionLost    Pause the measurement and show the reason
GuidingStopped, AppState    Detect the user stopping PHD2 by hand
Alert    Show PHD2’s own message in the card
• PHD2 must be calibrated before starting; if get_app_state shows no calibration, the card says so and stops. GS.Mounts never asks PHD2 to recalibrate.
• PHD2 talks to the mount through its own connection (ASCOM to the same GS Mount slot, or ST-4). Pulse guides from PHD2 keep their priority in the FIFO during measurements.
• PHD2 settings (exposure, camera, algorithms) are never changed apart from Dec guide mode, which is restored at the end, on Stop, and on disconnect.
Safety
• Every slew is confirmed (unless the back’s “Confirm each slew” is off) and goes through the mount’s FIFO, so limits, Stop, the phone hand control’s emergency stop and the client watchdog all apply.
• Targets respect limits: a target below the horizon limit, past a meridian limit or inside a slot’s flip zone is rejected before the confirm dialog, with the reason shown.
• Stop on the card ends the measurement, restores PHD2’s Dec guide mode and stops any slew it started. It does not park or stop tracking.
• PHD2 lost: while measuring, a dropped socket, a star lost for more than 30 s, no frames for 30 s or the user stopping guiding pauses the stage; nothing is slewed while paused. A dropped socket is reconnected to with back-off, also when the stage was already paused for one of the others (PHD2 closed by its owner says it has stopped guiding before its socket goes): the card then says the connection was lost and not “start it again”, guiding is started afresh on reconnection, and the Dec guide mode owed is put back when the stage ends or by the card’s button. The 30 s of a star lost before the socket dropped end with the reconnection, and a star lost again after it has the whole 30 s (changed 2026-12-25: until then they ran on until the next frame, and a star lost again before a frame came paused the stage when the first 30 s were up). A star lost while a knob is turned does not matter. Measure again on the star the stage has, pressed with the socket gone, waits for the reconnection as a paused measurement does, and finds the star when PHD2 is back; it is met when the socket drops in the instant the button is pressed or as a measurement ends, since a socket that drops while the knob is turned pauses the stage, and the button is not taken until PHD2 is back (added 2026-12-25, later still: until then the stage went on to ask the connection that had gone, and ended with “PHD2 refused a request”). A socket that dropped before the slew (while the question waited) is connected to again before the mount moves, and the stage ends there, with nothing slewed, if PHD2 cannot be reached, or is found with no camera connected or no calibration, as it may be when it was closed and started again; the pixel scale is read again from every new connection, this one and one made during a measurement, since another profile may have another (the checks and the scale added 2026-12-25); one that drops while the star is found or PHD2 settles ends the stage with “PHD2 refused a request”, and the guide mode is put back through a fresh connection (the first added 2026-12-24).
• PHD2 is stopped before every slew. The mount is watched while a stage runs: a disconnect, slew, flip, move of over 1° or tracking off ends it. The watch starts when the slew ends, and where the mount stands then is what a move is measured from, so a move while the star is found or PHD2 settles counts too. A stage the watch has ended stays ended, with its reason: a step already on its way does not write over it, and a reconnection to PHD2 that completes afterwards is closed. A reconnection still under way when a stage ends, by itself or stopped, is ended and waited for (for a few seconds at most) before PHD2 is put back, so that it cannot turn the Dec guide mode off or start guiding again afterwards (added 2026-12-25: until then only Stop and the watch on the mount ended it, and one that outlived a stage that was done or had failed left PHD2 guiding with Dec off and nothing shown as owed). One still under way when a stage goes on to slew to a fresh star (the socket dropped in the instant Measure again was pressed, or a measurement ended) is ended and waited for before PHD2 is stopped for the slew, and the stage then connects again itself, as it does for a socket that dropped while the question waited; one that gets through while the question still waits is taken up, since nothing has moved, and PHD2 is stopped for the slew like any other (added 2026-12-25, later: until then it went on, and when it got through during the slew it set PHD2 looping and guiding on a moving mount). The plot and fitted line of the last measurement stay on the card after a stop or a failure, under the “last measured” figure, until the next stage starts.
• Leaving the tab or closing the browser doesn’t stop a measurement already running on the server; returning shows it in progress. Closing the GS.Mounts server restores Dec guide mode if PHD2 is still reachable.
• The front has a ? beside each button and a Getting started window: what drift alignment is, how it works, why it is needed, the steps and how to know it is working.
• The mount’s site is not changed while a stage runs: the pole-star clock’s site list is locked, and a save that would change the site is refused by the server whichever page asks (Polar tab or Setup). An ASCOM program that writes another SiteLatitude, SiteLongitude or SiteElevation while a stage runs is refused with an invalid operation error, as it is on a mount that does not let clients change its site; writing the site the mount has changes nothing and is not refused. A saved site the mount is linked to can still be edited on the Sites page, because other mounts share it: they get it at once, and this mount keeps the site it has until the stage has ended, whatever else is saved meanwhile (both added 2026-12-25: until then either reached the mount under the stage, the sidereal time jumped and the advice was of the wrong place). Meanwhile the drift alignment reads the horizon profile of the edited site with the latitude of the old. A saved site reaches a connected mount at once, except one in the other hemisphere, which waits for the next connection with an alert; until then the clock shows the new site’s name over the old site’s latitude and longitude, and the drift alignment reads the horizon profile of the new site with the latitude of the old.
• Pole-star clock never moves the mount except the confirmed “Rotate RA to polar-scope home” slew.
Implementation notes
• Components: PolarTab.razor (per slot), FlipCard.razor (generic, with Front and Back RenderFragments and a CanFlip parameter), PoleStarClockCard.razor, DriftAlignCard.razor.
• Settings: PolarSettings record with PoleClock and Drift sub-records, stored in the slot’s settings JSON. The back edits a copy; Save writes it, Cancel drops it.
• Pole-star clock: PoleStarService computes apparent place, LAST and HA once a second on a timer and raises Changed; the reticle is an SVG drawn by the component. Unit-test the HA and clock mapping against fixed dates and sites.
• Drift alignment: DriftAlignService per slot owns the state machine (Idle → Slewing → Acquiring → Settling → Measuring → Reporting → Adjusting → Done) so a measurement survives the browser closing. The card subscribes for state and samples.
• PHD2 client: Phd2Client with one TcpClient, a reader loop that splits lines, routes events to a channel, and matches method replies by id. Reconnect with back-off; time out method calls after 10 s.
• Fit: ordinary least squares on (time, Dec offset in arcsec); show slope and R², and flag a poor fit (R² < 0.5) as “noisy: measure longer”.
• Logging: each stage’s target, samples count, slope, error and the user’s adjust steps go to the session log with the usual high-resolution timestamps. So do the settings it runs with, each phase as it is entered, each slew with its time and where the mount is, each request to PHD2 and its answer, what PHD2 reports by itself in its own words (a star lost, guiding stopped, settling, alerts), each try at settling that failed with PHD2’s reason, each try at reconnecting, and a line about every 10 seconds of a measurement with the star’s quality. No line added for this names the computer PHD2 is on (added 2026-12-29).
• Simulator: test indoors with the GS.Mounts Simulator slot as PHD2’s mount and PHD2’s own camera simulator, which has a settable polar-alignment error that produces Dec drift.
Acceptance tests
[ ] Polar tab appears on equatorial slots; alt-az slots show the “equatorial mounts only” note.
[ ] Gear flips each card on its own; Cancel discards edits, Save keeps them after restart.
[ ] Reduce motion on: cards crossfade instead of turning.
[ ] Clock for a fixed date, time and site matches a reference value (SynScan hand controller or a planetarium program) within 2 minutes of clock time.
[ ] Southern-hemisphere site: Sigma Octantis selected automatically.
[ ] RA 20° from home: amber note and button show; confirmed slew brings RA home and the note clears.
[ ] PHD2 not running: drift card says so, Start buttons disabled.
[ ] PHD2 simulator with a 10′ azimuth error: azimuth stage reports 10′ ± 2′ after a 3 min measurement.
[ ] Nudge test: reducing the simulator error reports “keep turning this way”; increasing it reports “turn the other way”.
[ ] Dec guide mode “Auto” before start: restored to “Auto” after Done, after Stop, and after killing the GS.Mounts browser tab mid-measurement.
[ ] Star lost for 40 s: stage pauses, no slews; resumes when the star returns.
[ ] Target past a limit: rejected before the confirm dialog with the reason.
[ ] Gear icon disabled while measuring.
[ ] Phone page: Polar opens the clock full screen with the same reading as the Polar tab card; the pad is hidden, Stop still works, Close returns to the hand control. Change the reticle setting on the card: the phone follows within one update.
[ ] Release gate: with the Sky-Watcher reticle convention, the clock reading matches a SynScan hand controller’s “Polaris position” for the same site and time at three times spread over a night (where HA 0 sits on the dial and which way the clock runs). The mapping is fixed in code only after this passes.
[ ] Horizon profile with 25° in the east and 10° in the west, Altitude side Auto: the west is chosen and the confirm dialog shows the horizon altitude used. No profile: horizon taken as flat. Import a NINA horizon file: points match the file.