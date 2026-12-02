# Sky-Watcher driver: tests on a real mount

Nothing in the driver has run on hardware yet. The tests so far use a fake controller that speaks the wire protocol, so they
prove the driver does what the command list says, not that a mount agrees. Work down this list, stopping at the first
failure; the session log (Tools site, Serial timeline) shows every command and reply.

Start with the mount unloaded, the clutches locked and a hand on the power switch.

## 1. Connect

| # | Do | Expect |
|---|----|--------|
| 1 | Slot driver `SkyWatcher`, serial or USB, baud 115200 (9600 on older controllers) | Connects; the log shows `:e1` `:e2` replies |
| 2 | Mount information | Model and firmware as the handset shows; steps per turn match the mount's figure |
| 3 | Same over UDP (Wi-Fi adapter, usually 192.168.4.1 port 11880) | Same replies; no timeouts |
| 4 | USB adapter chosen by vendor and product id | The right COM port is found; with the cable out, the slot says so |
| 5 | Firmware before 3.34: `advancedCommandSet` is irrelevant | Old commands only (`:j`, `:f`), no `:X` |
| 6 | Firmware 3.34 or later, `advancedCommandSet` on | Polls are `:X0F…` and `:X0001`; off, they are `:j` and `:f` |

## 2. Reads only

7. Positions follow the mount when turned by hand (clutches slack). Both axes, both directions, no jumps.
8. Poll rate looks sensible with the mount still (near zero, not noise).
9. Home sensor reading, on a mount that has them: before and after passing the sensor.

## 3. Motion, in this order

10. Sidereal tracking on axis 1: the rate matches the handset's; stopping it stops the axis.
11. Slow slew each way on each axis; reverse direction without stopping (the driver stops first).
12. Fast slew (above 128 times sidereal) each way; stop from speed (`Stop`, then instant stop).
13. Short goto (under 640 times sidereal's steps) and a long one; the mount lands on target and stops. Check the break steps if it overshoots or crawls.
14. Southern hemisphere: set `southernHemisphere`; directions agree with the handset. Wrong way round means the switch is wrong.
15. Move by steps, small and large, both ways.

## 4. Guide pulses

16. RA pulse of 500 ms at 0.5 sidereal: tracking returns to sidereal after it.
17. Dec pulse the same way; then with `goToDecPulse` on.
18. With pPEC on, `alternatePPec` on: pPEC goes off for the RA pulse and back on after (log: `:W1030000`, `:W1020000`).

## 5. Options (only on mounts that report the capability)

19. pPEC on and off from the API; training start and stop.
20. Encoders on; encoder count changes as the axis turns.
21. Full current at low speed on and off; polar LED brightness.
22. Snap ports: port 1 and 2 on and off with a multimeter or camera.

## 6. Failure handling

23. Pull the cable during a slow slew: the mount is told to stop (log: stop writes), then the driver tries to reconnect up to `ReconnectAttempts`, then gives up and the slot shows the link as lost.
24. Pull it for a second only: the link recovers by itself and tracking carries on.
25. Switch the mount off while connected: same as 23, with no hang when closing the slot.
26. Wi-Fi: walk away until the signal is poor; replies late or bad cause retries, not wrong positions.

## Report back

For anything that fails, keep the session log and note the model, firmware, transport and the step number.
Replies of unexpected length, `!` errors and positions that jump are the likeliest first findings; the reply lengths
in `SkyWatcherProtocol.ReplyFor` came from the command list and Alpaca's code, not from a mount.
