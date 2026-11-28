# Open items

What is known and not done, to look at later. As of 2026-11-28, after the fixes to the review of the whole codebase.
Detail is in `PROGRESS.md`.

## Left from the review of 2026-11-28

All findings were changed in code. These remain:

| Item | What is left |
|---|---|
| Stop after a queued move | Stops from these pages and STOP ALL cancel a move or pulse still waiting. An abort from an **ASCOM client** or the mount API does not, so a page's queued move could follow it. A move already being sent as a stop arrives starts and is stopped at once, not prevented. |
| Fast guide pulses | On an equatorial mount the pulse's end is checked against the limits. On an **altazimuth** mount only the horizon limit is checked, not axis travel. |
| "Slewing complete" | A fault reported after the announcer has already seen the slew end could still be followed or preceded by "complete". |
| Part dialogs and ASCOM setup | The change (a dialog's Save no longer ends a waiting `SetupDialog`) has **no test**. |
| Page-only fixes | STOP ALL's position, switches following the mount, the park list reverting, Escape and keyboard in the spiral map were checked in a headless browser, with **no automated test**. |
| Fix review | The fixes themselves have not been reviewed. |

## Left from the review of the whole codebase

All 25 findings were changed in code. These remain:

| Item | What is left |
|---|---|
| Sleep and wake | The new power registration is accepted by Windows, but the computer has **not been slept or woken** with it, attended or by a timer. |
| Serial fault | A mount that does not confirm its stop after the line reopens is now **disconnected** rather than resumed. Proven with stand-in transports only. |
| Second review | Reviewed at `711559b`: 16 findings, 15 fixed with tests. Those fixes have not been reviewed. |
| Old voice choice | A voice and volume chosen server-wide by an earlier build are not carried over to the mounts (left on the owner's word). |

## Safety choices to revisit

- The hand control's Abort does not ask; other stop buttons do, which adds a step to an emergency.
- The hand control window has no button that stops tracking: its Abort leaves tracking on.
- One click keeps the mount moving with nothing held.
- Dialogs (GoTo, spiral search, setup dialogs, GPS) cover STOP ALL while open.
- Typed park positions on a German mount are not checked for collisions.
- Default guide pulses are the move rates, up to 4 °/s for 1000 ms.

## Not verified

- Nothing has run on a real mount. The Sky-Watcher and Celestron driver projects are empty.
- Conform and the COM scripts have not run since the site properties became writable and the names changed.
- The installer has never been run (needs administrator rights).
- The CI workflow has never run; its silent-install arguments are the likeliest to fail, and it uses Conform 4.5.3.
- Machine-wide registration, self-elevation, and elevated with non-elevated clients are untested.
- Milestone 1 checks are not done. The express-wait criterion was missed earlier and awaits the owner.
- The Windows voice has not been heard; tests use a stand-in. Voices were only listed.
- The GPS reader has not been run against a receiver.

## Not built or not ported

- Encoders, alternate PPEC, GoTo Dec pulse and full current: left out until a Sky-Watcher driver exists.
- GPS: setting the computer's clock.
- Voice: spiral search messages, a separate limit warning, hand control speed, PEC, alignment, gamepad and
  mouse-lock messages, and a server-wide on/off.
- Spiral search: step sizes, limits and camera figures are not remembered; GPS port and speed likewise.
- Refraction applies only to J2000 conversions (as GSServer), and ASCOM cannot set `DoesRefraction`.
- Network (LAN) access is off and not implemented.

## Translations

- All page, tray and spoken text and the help guide are in the five languages (2026-11-28). The translations are
  Claude's and want a native speaker's review.
- Messages thrown by the server (refusals, faults, registration problems) and log entries are English only, and the
  guide quotes two of them in English.

## Smaller

- The setup page keeps the slot it opened with; it is not reachable from another setup page today, but would show the
  old slot if it were.
- The ASCOM `Name` is "GS Mount N", while the driver information and description still say "GreenSwamp Mounts".
- A PC already registered shows "GS Mounts N" in the Chooser until it is registered again.
- The Overview is a table, not cards; its Driver and Port columns are now the slot label's third line.
- A browser holds a breakout window to its own smallest width and to the screen's size.
