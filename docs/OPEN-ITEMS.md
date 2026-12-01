# Open items

What is known and not done, to look at later. As of 2026-11-30, at `967ea82`. Detail is in `PROGRESS.md`.

**Checked** says an item was looked at again on 2026-11-30 and still holds. Items without it are carried over from
2026-11-28 and have not been looked at since.

## Safety choices to revisit

| Item | Checked |
|---|---|
| The hand control's Abort does not ask; other stop buttons do, which adds a step to an emergency. | Yes |
| The hand control window has no button that stops tracking: its Abort leaves tracking on. | Yes |
| One click keeps the mount moving with nothing held. | |
| Dialogs (GoTo, spiral search, setup dialogs, GPS, health, auto home) cover STOP ALL while open. | Yes |
| Typed park positions on a German mount are not checked for collisions. | |
| Default guide pulses are the move rates, up to 4 °/s for 1000 ms. | Yes |
| An abort from an **ASCOM client** does not cancel a move or pulse a page still has waiting, so it could follow the abort. Stops from these pages and STOP ALL do. A move already being sent as a stop arrives starts and is stopped at once, not prevented. The mount API was not looked at. | ASCOM only |

## Not verified

| Item | Checked |
|---|---|
| Nothing has run on a real mount. The Sky-Watcher and Celestron driver projects are empty. | Yes |
| The installer is built, installed silently and uninstalled by CI. It has **not been run by hand** on a desktop. | Yes |
| The COM test scripts (`tests/Test-Com.ps1`) are not run by CI, and have not run since the site properties became writable and the names changed. | CI part |
| Self-elevation, and elevated with non-elevated clients, are untested on the present server. | |
| Milestone 1 checks are not done. The express-wait criterion was missed earlier and awaits the owner. | |
| The Windows voice has not been heard; tests use a stand-in. Voices were only listed. | |
| The GPS reader has not been run against a receiver. | |
| The auto home pop-up, Mount health and the Main tab's switches have been run on the simulator only; the pop-up has not been seen in a browser. | Yes |
| Sleep and wake: the power registration is accepted by Windows, but the computer has **not been slept or woken** with it, attended or by a timer. | |
| Serial fault: a mount that does not confirm its stop after the line reopens is **disconnected** rather than resumed. Proven with stand-in transports only. | |

## Left from the reviews of 2026-11-28

| Item | What is left |
|---|---|
| Fast guide pulses | On an equatorial mount the pulse's end is checked against the limits. On an **altazimuth** mount only the horizon limit is checked, not axis travel. |
| "Slewing complete" | A fault reported after the announcer has already seen the slew end could still be followed or preceded by "complete". |
| Part dialogs and ASCOM setup | The change (a dialog's Save no longer ends a waiting `SetupDialog`) has **no test**. |
| Page-only fixes | STOP ALL's position, switches following the mount, the park list reverting, Escape and keyboard in the spiral map were checked in a headless browser, with **no automated test**. |
| Second review | Reviewed at `711559b`: 16 findings, all fixed but the old voice choice, below. |
| Fix reviews | The fixes to both reviews have not themselves been reviewed. |
| Old voice choice | A voice and volume chosen server-wide by an earlier build are not carried over to the mounts (left on the owner's word). |

## Mount health (2026-11-30)

| Item | What is left |
|---|---|
| Alerts nothing raises | Repeated device errors, adapter not found, low voltage, poll rate below target and link errors are in the catalogue only. No driver adds health checks. |
| Pulse latency | Can show Amber now and then while guiding, when a pulse waits behind a poll and another pulse. |
| Round-trip baseline | 50 ms is assumed for every transport until measured, so a slower one may colour for its first 10 minutes. |
| Wording | The dialog's units ("per 100", "deg", "ms") and the alerts check's text are not translated. |
| Setup | A data freshness Red age below its Amber age is accepted. The narrowed thresholds table has not been looked at again. |
| Help | Does not say that after a failed connection a mount stays Red until a connection succeeds, a disconnect from these pages, or a restart. |
| Efficiency | The once-a-second evaluation copies more than it needs; the dialog does not dispose its cancellation source. |

## Main tab switches (2026-11-30)

- On a window narrower than 900 pixels with nothing kept, the 3D viewer starts and is then disposed.
- Charts are gathered and their log written only while a mount's page or charts window is open.

## Import from another mount and from a file (2026-12-01)

- Seen in a headless browser with the simulator only; applying and a file chosen in the browser were tested without one.
- The Settings page's whole-file import for a mount is no longer offered; `ISettingsFiles.ImportSlot` is unused by the pages.
- Fields of the GSServer path are unchanged; a clashing connection is blocked for mounts and files only, not for GSServer.

## Build and tests

| Item | What is left |
|---|---|
| CI | **For now runs quick only** (2026-12-01): no fault injection or Conform unless started by hand with "full" ticked. The last full pass was of `0bf77ea`, with Conform Universal 4.5.3, in about 35 minutes. A branch with no pull request is not tested. |
| Pulse timing | On CI, 95 % of pulses need only be within 20 ms; elsewhere 5 ms. Under load a local run can fail this test. |

## Not built or not ported

- Encoders, alternate PPEC, GoTo Dec pulse and full current: left out until a Sky-Watcher driver exists.
- GPS: setting the computer's clock.
- Voice: spiral search messages, a separate limit warning, hand control speed, PEC, alignment, gamepad and
  mouse-lock messages, and a server-wide on/off.
- Spiral search: step sizes, limits and camera figures are not remembered; GPS port and speed likewise.
- Refraction applies only to J2000 conversions (as GSServer), and ASCOM cannot set `DoesRefraction`.
- Network (LAN) access is off and not implemented.

## Documents

- The build specification needs updating for Notices (section 13.5), Mount health and the Main tab switches.
- The README's warning still says the installer and the CI workflow have never run.

## Translations

- All page, tray and spoken text and the help guide are in the five languages. The translations are Claude's and want
  a native speaker's review.
- Messages thrown by the server (refusals, faults, registration problems) and log entries are English only, and the
  guide quotes two of them in English.

## ProgIDs renamed (2026-12-01)

- Telescopes are now `ASCOM.GS.Mount1.Telescope` to `…Mount6.Telescope`, and the mount API `GS.Mount1.MountApi` to
  `GS.Mount6.MountApi`. Builds before had `ASCOM.GS.Mounts.TelescopeN` and `GS.Mounts.MountApiN`, which ConformU refuses.
- Registering again removes the old names; until then a PC that had them shows both. Applications and scripts that saved
  an old name must be pointed at the new one. The COM class IDs are unchanged.
- Not run: the registration itself on a real machine, and ConformU against the new names.

## Smaller

- The ASCOM `Name` is "GS Mount N", while the driver information and description still say "GreenSwamp Mounts".
- A PC already registered shows "GS Mounts N" in the Chooser until it is registered again.
- A browser holds a breakout window to its own smallest width and to the screen's size.
- The COM spike is kept on the branch `spike/com`, which shares no history with `main`.
