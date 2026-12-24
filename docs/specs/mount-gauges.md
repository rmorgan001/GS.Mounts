# Gauges that show what the mount is really doing

## Why

A mount can move while it reports that it is neither slewing nor tracking (seen with a runaway under GSServer:
`Slewing = False`, `Tracking = False`). These displays make that obvious, from readings rather than from what the mount
says.

## What is shown

- **Axis speed**, one dial per axis, in the Gauges card: a multiple of sidereal and °/s, averaged over about a second
  from the positions read. Stopped, tracking, guiding or slewing; red for movement while it should be still, or for
  tracking more than 10% off the set speed, once it has lasted 2 seconds. Red also raises a notice, page open or not.
- **Flip angles** (German equatorial only): the flip angle window shaded, and the time until tracking reaches the limit,
  with what happens there.
- **Guiding activity**, beside pier side: N/S/E/W lights for pulses as they arrive, red for ones sent with tracking off
  (those are refused).
- **Limit headroom**, a dial in the Gauges card: the nearest limit and its distance, green from 15°,
  amber from 5°, red under 5°.
- **Supply voltage**, on the bottom line, where the mount reports it: red with a notice under 11.0 V (readings under
  6 V are not taken for a 12 V supply) or once the controller has reported a low supply. The controller's report
  stands through one asking at least (the supply is asked every 10 s) and ends when the voltage next reads 11.0 V or
  more: whether the controller's own flag goes out again is not documented, so it is not waited for, and a flag left
  on raises nothing more until it has gone out and come back. A controller that gives no voltage is believed until
  its flag goes out. The notice stays in the list; the red and the health colour go. A voltage that cannot be read
  shows no figure and ends nothing: "low" stays if the supply was low when last read. The same while the link is poor
  or recovering, when the supply is not asked (2026-12-24).
- **PEC worm ring**, on the PEC tab: the worm's place, playback, the loaded curve; grey and "likely out of sync" when
  the curve is out of step with the worm, as `pec.md` judges it.

UTC and the coordinate system moved from the coordinates bar to the bottom line.

## Limits

- An ST4 autoguider bypasses the program, so long ST4 pulses can read as a wrong speed.
- Altazimuth tracking speeds vary with the target, so only movement while stopped is judged there.
- The speed dials judge speed, not direction: an axis turning the wrong way at the tracking speed is not flagged.
  Which way is right depends on the hemisphere, the pier side and the rate offsets, and a wrong guess would raise false
  alarms, to a phone too.
- The 11.0 V threshold is fixed.
