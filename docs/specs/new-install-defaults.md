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
- `docs/specs/settings.md` ("Missing file: all slots unconfigured") is brought up to date.
