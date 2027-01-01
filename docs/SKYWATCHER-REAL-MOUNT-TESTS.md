# Sky-Watcher driver: tests on a real mount

The driver's automated tests use a fake controller that speaks the wire protocol, so they prove the driver does what
the command list says, not that a mount agrees. Work down this list, stopping at the first failure; the session log
(Tools site, Serial timeline) shows every command and reply.

**On hardware so far** (owner's report, 2026-12-09): a Sky-Watcher EQ6 Pro over USB passed ConformU and GS.TestHarness,
and Cartes du Ciel connected to it. It has not yet been used under the night sky. The checks below are not ticked off
one by one; which ones those runs cover was not recorded. An earlier ConformU run on 2026-12-05 is in
`POSITION-READS-VERIFICATION.md`.

Start with the mount unloaded, the clutches locked and a hand on the power switch.

## 1. Connect

| # | Do | Expect |
|---|----|--------|
| 1 | Slot driver `SkyWatcher`, serial or USB, baud 115200 (9600 on older controllers) | Connects; the log shows `:e1` `:e2` replies |
| 2 | Mount information | Model and firmware as the handset shows; steps per turn match the mount's figure |
| 3 | Same over UDP (Wi-Fi adapter, usually 192.168.4.1 port 11880) | Same replies; no timeouts |
| 4 | USB adapter chosen by vendor and product id | The right COM port is found; with the cable out, the slot says so |
| 5 | Firmware before 3.34: `advancedCommandSet` is irrelevant | Old commands only (`:j`, `:f`), no `:X` |
| 6 | Firmware 3.34 or later, `advancedCommandSet` on | Polls are `:X0F…` and `:X0001`; off, they are `:j` and `:f`. The monitor shows no "controller's clock has not moved forward" warnings in normal running |

## 2. Reads only

7. Positions follow the mount when turned by hand (clutches slack). Both axes, both directions, no jumps.
8. Poll rate looks sensible with the mount still (near zero, not noise).
9. Home sensor reading, on a mount that has them: before and after passing the sensor.

## 3. Motion, in this order

10. Sidereal tracking on axis 1: the rate matches the handset's; stopping it stops the axis.
11. Slow slew each way on each axis; reverse direction without stopping (the driver stops first).
12. Fast slew (above 128 times sidereal) each way; stop from speed (`Stop`, then instant stop).
13. Short goto (under 640 times sidereal's steps) and a long one; the mount lands on target and stops. Check the break steps if it overshoots or crawls.
14. Southern hemisphere: give the mount a site south of the equator (the hemisphere comes from the site, and a mount with no site does not connect); directions agree with the handset. Wrong way round means the site is wrong.
15. Move by steps, small and large, both ways.

## 4. Guide pulses

16. RA pulse of 500 ms at 0.5 sidereal: tracking returns to sidereal after it.
17. Dec pulse the same way; then with `goToDecPulse` on.
18. With pPEC on, `alternatePPec` on: pPEC goes off for the RA pulse and back on after (log: `:W1030000`, `:W1020000`).

## 5. Options (only on mounts that report the capability)

19. pPEC on and off from the API; training start and stop.
20. Encoders on; encoder count changes as the axis turns, and by as much as the step count does (Gym takes the two to be
    of one scale).
21. Full current at low speed on and off; polar LED brightness.
22. Snap ports: port 1 and 2 on and off with a multimeter or camera.
22a. ST-4 guide rate (setup, advanced): leave it at the default "Mount's own" and connect (the log shows no `:P`). Choose 0.25, reconnect
    (`:P13` is sent and answered `=`), and guide through the ST-4 port: the mount should move at a quarter of sidereal. Try
    1 and 0.125 as well. A controller that answers `:P` with `!0` still connects.

## 6. Failure handling

23. Pull the cable during a slow slew: the mount is told to stop (log: stop writes), then the driver tries to reconnect up to `ReconnectAttempts`, then gives up and the slot shows the link as lost.
24. Pull it for a second only: the link recovers by itself and tracking carries on.
25. Switch the mount off while connected: same as 23, with no hang when closing the slot.
26. Wi-Fi: walk away until the signal is poor; replies late or bad cause retries, not wrong positions.

## 7. Checks for the fixes of 2026-12-03

These behaviours were changed after the code review and have only been tested without hardware.

### Guide pulses

27. RA and Dec pulses with tracking on, including an RA pulse backwards faster than sidereal: tracking carries on at sidereal afterwards.
28. Move an axis, press STOP ALL, then send a raw axis pulse (`AxisPulse`): the axis moves at the pulse's speed alone, not at the earlier move or tracking rate as well.
29. Old command set, Dec pulses of 100 ms and 500 ms from rest: the position changes by about speed times length.
30. Old command set, pulses of 1000 ms at 1, 2 and 3 degrees a second: note how far each really moves. They run in high-speed mode, which ramps up and down, so some difference from speed times length is possible.

### Pointing (German mount, watch the mount and cables)

31. Inside the flip limits, a slew keeps the mount's side of the pier; from home it takes the counterweight-down side; a forced flip takes the other side.
32. Slew to a target just inside a flip limit: it finishes on the side it started for, with no meridian flip during the corrections. The tracking limit may then act.
33. With the counterweight past the meridian, sync to a position close to where the mount points: accepted, and the declination axis and side of pier read as before.
34. With a long slew settle time, switch tracking off while the slew is settling: the axes stop at once.
35. Track through lower culmination inside the flip limits (the simulator is enough): no false hour angle limit.

### USB serial cable

36. Setup page with the cable out: it says no serial ports were found (where there are no others). Plug it in and press **Refresh ports**: the port appears, marked "(USB)".
37. Save, move the cable to another USB socket, then reload the page: the new port is shown, health does not report the port missing, and the mount connects.
38. With the cable out, change only the baud rate and save, then plug it back in: the slot still follows that cable.

### Server pages

39. Follow a notice's log link, then press **Logs** in the menu: the page shows the live monitor again.

## Report back

For anything that fails, keep the session log and note the model, firmware, transport and the step number.
Replies of unexpected length, `!` errors and positions that jump are the likeliest first findings; the reply lengths
in `SkyWatcherProtocol.ReplyFor` came from the command list and Alpaca's code, not from a mount.
