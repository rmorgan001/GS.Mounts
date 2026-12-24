# Tests to run on the mount

Saved 2026-12-22 to do later; kept up to date as changes are made. These need the real mount; the automatic tests cannot cover them.

## Points: a sync run

1. Check that NINA, or whatever you sync from, sends the same kind of coordinates as the mount's setting
   (Topocentric). A mismatch shows a false polar error of about 9′. The card catches it only when the syncs are spread
   over time.
2. Press **New sync series**.
3. Take 12 syncs: both sides of the pier, at least 4 hours of sky, at least 40° of declination, with one
   within 20° of the celestial equator.
4. After the first 4 or more, ask Claude to read the session log. Each `measurement` line should show
   `coast=` of a few arcseconds, and the RA error should no longer grow by about 5″ a sync.

## Points: the direction to move

- When the card says which way to move the polar axis, turn that way, press **Pole adjusted** and sync again.
  The polar error should be smaller. The east–west figure is measured on the sky, so at 28° latitude the
  adjuster has to turn about 14% more than the figure.

## PEC with PHD2

- Untick **Reverse PHD2's right ascension** if it is ticked, and capture a new curve. With it playing, the RA
  error should get smaller, not larger. The direction has not been checked on a mount.

## Hand control, on a real phone

1. Hold a direction, then tap **Stop** with another finger: it stops at once. With tracking on it then asks about
   tracking; with tracking off it does not. *Passed on mount 6, 2026-12-23.*
2. Hold a direction into an east or west limit until the button greys, then lift: the mount is stopped.
   *Passed on mount 6, 2026-12-23: stopped 0.15° past the hour-angle limit, tracking switched off.*
3. Turn the phone's Wi-Fi off while holding a direction: the mount stops and a red banner shows within a few seconds,
   on the hand control and on the Actions page.
   *Not run, 2026-12-23: reaching for the Wi-Fi switch lifts the finger first, which stops the mount for that
   reason. The Wi-Fi has to go away without the phone being touched, such as by unplugging the router.*
4. With network access on, change the PIN on the computer: the phone goes back to the keypad.

## PEC playback and resync

1. Change gain while playing, then **Reset to defaults**: the RA error follows both.
2. **Resync curve** keeps the curve as it was, named "… before resync", and playing that one is worse.
3. With the mount's PPEC on, **Start playback** is refused, and the other way round.

## Health colours

- Pull the USB cable while tracking, leave it out for a full minute, put it back and connect: the dot goes Red, and
  stays Red until the critical notice is marked read, then turns green about 30 seconds later. Then read Axis 1 on the
  mount's page: it shows whether the mount went on tracking while the cable was out (about 0.25° further) or not.
  *Run on mount 6, 2026-12-23, out about 20 seconds: Red, then green once read. It came back reading exactly home,
  where about 0.14° of tracking was expected, so whether the mount kept tracking is not known. Amber after a recovery
  was not seen: a cable pulled by hand is out too long for the line to be recovered.*

## Client watchdog

1. Start a move from NINA and end NINA in Task Manager: the axis stops within a couple of seconds.
2. Start a move from NINA and suspend its process: the axis stops at the timeout.
3. Set the gone time to 5 minutes and the warning to 2. With the mount tracking, end NINA in Task Manager: a warning
   about 3 minutes later, a park at about 5. A program that is still running and asking for the position counts as
   present however idle it is, so leaving it connected never parks the mount.
   *Passed on mount 6, 2026-12-23, with Cartes du Ciel: told at once that it had exited and left the mount tracking,
   warned 3 minutes after its last call, parked 2 minutes later.*
4. The same, but press **Keep going** when warned: no park then, and the wait starts again.
   *Passed on mount 6, 2026-12-23: no park, and the next warning came 3 minutes later.*
5. While the watchdog is parking, press **Stop**: the mount stops, the notice says the park was stopped, and there
   is no "could not park".
   *Passed on mount 6, 2026-12-23: stopped 3 seconds into the park, said so, and no "could not park".*
6. With phone alerts on and the mount tracking, end NINA in Task Manager while another program stays connected: a
   warning reaches the phone.
7. With only the phone's hand control open, leave the mount tracking: a countdown and **Keep going** appear on the
   phone before it parks.

8. During test 3, watch the bar under the mount's name: an amber shield says the watchdog is armed, then counts down in red, then
   says what it did and how long ago. The mount's health turns amber until the alert is read.

Closing NINA normally stops the mount without parking it. That is intended (decided Dec 23).
*Cartes du Ciel, on mount 6, 2026-12-23: closed the usual way it disconnects first, so no "exited" notice. With a web
page also connected the mount stayed connected and tracking, and the watchdog stayed armed.*

If any of these goes wrong, send the mount's session log for that night: the lines starting `Watchdog:` say when
it armed, what held it off, what it warned and did, and why.

## Drift alignment, with PHD2

1. Azimuth: turn an adjuster one way and **Measure again**; the card should say which way to go. Turn well past,
   and it should say you have gone past.
2. After a turn that throws the star out of PHD2's box, **Measure again** should find a new one.
3. **Stop** mid-measurement: PHD2's Dec guide mode is back as it was.
4. Altitude: note the refraction figure the card gives, and compare with a drift run or plate solve from another
   program.
5. With the Simulator as PHD2's mount and its camera simulator's polar error set to 10′, azimuth should read
   about 10′.

## GS Server import

Do this with the clutches loose enough to stop it by hand, or be ready at the power switch.

1. Import from GSServer on the real mount's slot and read the preview before applying: latitude, park positions and
   the selected park position.
2. Apply, then park at each imported position in turn: the mount points where GS Server parked it.
3. With "Park at horizon" on in GS Server, the imported horizon limit parks there and does not just stop.

## Parked, across a restart

1. Park, close the server, switch the mount off and on, start and connect: it is taken to be at the park position,
   and a go to lands where it should.
   *Run on mount 6, 2026-12-23, parked at home: it came back as parked, and after Unpark, a move and Park it returned
   to the same place. No go to was tried. A power-up also assumes home, so run this again parked away from home.*
2. While parked, change the mount's COM port in Setup: an alert says it is no longer marked parked.

## Import from another mount

1. Copy Park from the simulator (or another mount) onto the real mount, then park at each imported position with a
   hand on Stop: each must be where its name says, with no cable or pier strike.
