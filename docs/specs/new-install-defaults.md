# What a new installation starts with

Short design, 2026-12-04. Status: approved by the owner, 2026-12-04.

## Intent

A new installation starts with all six mounts unconfigured and no saved sites. It should start with a mount 1 that
can be used and tried at once.

**Not wanted:** changing anything for an existing installation; changing the defaults of mounts 2 to 6, or of a slot
configured later.

## Approaches

| | Approach | Trade-off | |
|---|---|---|---|
| A | Create the settings and the site once, at the first start | Ordinary saved settings, nothing special afterwards | **Chosen** |
| B | Change the general slot defaults | Affects all six mounts, and every slot configured later | |
| C | Ship settings files with the installer | Two files to keep in step with the schema; portable and test runs get nothing | |

## Behaviour

A start is a first start when the data folder has **never held settings or sites**: no `settings.*` or `sites.*`
file, so neither the files, their backups, nor a damaged one put aside. Then:

| Item | Value |
|---|---|
| Mount 1 driver | Simulator, mount type `GermanPolar` |
| Mount 1 name | `My-Sim` |
| Voice | on, volume 100, voice `Microsoft Zira Desktop` |
| Park position | `Park Home`, axis angles 90, 90 (the home position), selected; the mount is not parked |
| Saved site | `Launch Complex 39`: latitude 28.608389, longitude -80.604333, elevation 3 m |
| Mount 1 site | linked to that saved site |

- The site is Kennedy Space Center's 28°36′30.2″N 80°36′15.6″W. The elevation was not given; 3 m is an estimate.
- A computer without that voice speaks with its usual one.
- Mounts 2 to 6 stay unconfigured.
- A damaged, unreadable or newer file is not a first start.
- Nothing is created when every mount is simulated (support data), when the settings are only held in memory, or
  when there is no data folder.
- A data folder given on the command line that has neither file is a first start for that folder.
- A failure to save is not a reason not to start.
- A first start cut short, after the site was saved and before the mount (added Dec 24), is finished at the next start:
  there is no `settings.*` file, `sites.json` is the only sites file, and it holds the launch site and no other.
- `docs/specs/settings.md` ("Missing file: all slots unconfigured") is brought up to date.

## Making mount 1 a real mount

Added 2026-12-23, from the review:

- Choosing a real driver in place of the simulator, in the wizard or on Setup, takes the example site away, so that the
  owner chooses their own before connecting. A site chosen or typed meanwhile is kept, and going back to the simulator
  brings the example site back.
- A mount being set up on the Setup page (a slot with no mount yet, or a real one in the simulator's place) is offered
  the wizard's horizon limit of 0°, which can be taken off. A mount already set up is not changed. A horizon limit
  saved for the simulator goes with the slot; limits saved for it with no horizon (an hour angle only) are offered
  0° like none (added Dec 24, second review).
- A real driver chosen on the Setup page in place of the simulator does not take over the simulator's park and home
  positions, or the limits' and watchdog's choice of them (added Dec 24). They are angles made for the simulator. The
  wizard already drops them. With none saved, the mount parks at its usual park position. A limit or the watchdog that
  parks at Default keeps it, as Default is worked out for the new mount (changed Dec 29).
- The same holds when the mount type of any mount set up is changed on the Setup page (added Dec 24). A dialog asks
  first and lists what changes with it; the page then says so until Save, and choosing the saved type again keeps the
  positions.
- Axis travel is in axis angles too, so it goes with the positions in both cases, and the dialog lists it (added
  Dec 24, second review). The travel boxes empty when the type is changed and fill again with the saved type; figures
  typed for the new type are kept.

## What newer features do at first
Added 2026-12-24, from the review. These are the general defaults, so they hold for a mount set up later too.

| Feature | At first |
|---|---|
| Client watchdog | off, its MoveAxis time limit included. Turned on: park after 30 minutes unused, with a warning 5 minutes before; client programs watched; use of the screens counts |
| Phone alerts | off |
| Update check | once a day, releases only |
| Pointing model | off for the server; the Points tab is shown and says so |
| PEC | tab not shown, no curve chosen, nothing played on connect |
| Other tabs | Plots, Snap, 3D, Stats, Polar and Points shown |
| Notices on a mount's pages | critical and errors |
| Gamepad | off |
| Other computers and phones | no access over the network, and no hand control for any mount |
| Guided tours and the wizard's guide | on |
| Voice | the server's voice on; a mount's off, but for mount 1 above |
| Logging | session log on, kept 7 days |

**Language.** The pages start in English, or in the language of `/lang` for that run, until Server settings says
otherwise. The language chosen in setup is not saved: setup never writes settings.
