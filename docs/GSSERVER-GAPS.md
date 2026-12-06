# GSServer options not yet in GS.Mounts

Owner's request, 2026-12-06: add every GSServer option found missing, except those listed under "Left out". Worked in
batches on branch `gsserver-gaps`; each batch is tested, then committed only when the owner asks. Departures from this
plan are recorded under "Differences" as they happen.

## Left out (owner)

PEC beyond pPEC (on, mode, worm file, 360 file, offset); no sync past meridian; hand control anti RA/Dec, mode and
speed; RA backlash; focuser and rotator; DarkSky key; sleep mode, start minimized, hardware acceleration switch; pole
locator and Plot tabs; trace logger.

## Batches

| # | Batch | Items | State |
|---|---|---|---|
| 1 | What ASCOM applications ask for | aperture diameter and area, focal length, instrument name and description; focal length, eyepiece and camera size remembered for the spiral search | done, tested |
| 2 | Mount behaviour (slot settings) | disconnect on park; disable keys on goto; home, park and unpark warnings; global stop; RA gauge flip; alt-az tracking update interval | done, tested (see Differences) |
| 3 | Sky-Watcher driver (needs the real mount to verify) | minimum pulse RA and Dec; goto precision; custom RA and Dec tracking offsets; custom gearing (worm teeth, 360 steps) | done, tested; not tried on a real mount |
| 4 | Remembered values | spiral search steps and limits; GPS port and speed; set the computer's clock from GPS | done, tested |
| 5 | Server and extras | Cartes du Ciel address; beeps; gamepad mapping; 3D model pier height and pivot | done, tested (gamepad not tried on a real pad) |
| 6 | Simulator | the Can properties as a setup-page section for every mount; the simulator's mount type on the mount card | done, tested |

## Differences

- Alignment model: left out at the owner's request ("don't work on any alignment model").
- Front graphic: not ported; the Main tab's Show switches for the gauges and the 3D model do the same.
- 3D model axis offsets: the existing RA and Dec adjust boxes stand for GSServer's offsets. Pier height (100 to 1000 mm, usually 500) and pivot arm (0 to 500 mm, usually 130) are added to the 3D options; they shape the pier drawn under models not assembled from parts.

- Gamepad: buttons only, one pad for the server, mapped once for every mount, with a selector for the one mount it
  drives (a pad cannot be shared). It is read through Windows' joystick interface, not DirectX as GSServer does.
  Left out: sync (it has no target here), the focus actions, the volume actions, start-on-startup, the delay and
  the double-click speed. The pad does not ask first where a button would ask on the page (park, find home).
  The Settings page and a window of its own hold the mapping, with Learn for each action.
- Can properties: one section of every mount's setup, for every driver, all on to start with. A driver's own limits
  stay, so a Can the driver lacks cannot be switched on. The simulator no longer has its own set; values saved
  there in an earlier build are still read by the simulator and cannot now be seen in setup.
- Move rates and pulse rates are cards of the setup page, each with a Reset, not dialogs.
- Setup cards (and the Main tab's) fold to their headings with a click; the Main tab has no reset of its order.
- The GPS lookup is on the Sites page when adding or editing a site, not on the mount's site card.

- Batch 1: the sizes are saved in millimetres, as the spiral search shows them; GSServer saved metres. The area is worked
  out from the aperture, with no allowance for a central obstruction (GSServer has none either).
- Batch 2, **disconnect on park**: not built. GSServer has the setting but nothing reads it, so it never did anything.
- Batch 2, **global stop**: not built. GSServer's is a keyboard hook on the whole computer that stops the mount on any
  key press. A web server should not listen to every key typed on the machine, and STOP ALL is on every page.
- Batch 2, **RA gauge flip**: already there as the gauges' "flip" box, kept per browser.
- Batch 5, **beeps**: done as server settings (allow, pitch 37 to 32767 Hz, length 0 to 5000 ms); the beep sounds when a slew is complete even with the voice off. Still to do in batch 5: Cartes du Ciel address, gamepad mapping, alignment model, 3D model offsets, front graphic.
- Added at the owner's request during the work: a **Visible tabs** card on the setup page hides the Charts, Snap, 3D model and Stats tabs for a mount (Main and Setup always show).
- Batch 4: the spiral search keeps its two steps and its limits switch. GSServer's distance is the search's reach, a
  result, so it is not kept; GSServer's pause and speed have no counterpart here. The GPS port and speed are kept for
  the whole server, in the server settings, as GSServer keeps them for the whole program. Setting the computer's clock
  needs the server to run as an administrator; otherwise the dialog says so.
- Batch 3, **custom gearing**: only the custom steps (already there) and the custom RA tracking offset are built. The
  worm teeth and the Dec offset are not: GSServer uses the worm teeth only for PEC (left out) and shows the Dec offset
  without applying it. The RA offset is ported as GSServer has it, including that a larger register value gives a
  positive extra rate.
- Batch 3, the least pulse is measured after Dec backlash lengthens a pulse, as GSServer does, and a pulse left out is
  logged in the monitor and does not change the last declination direction.
- Batch 2, the park, find home and connect questions are per mount and on by default, as in GSServer. They ask on these
  pages only; ASCOM applications are never asked. The Model 3D page's connect button does not ask.