# Import from another mount, and export (extends gsserver-import.md)

Owner's request, 2026-12-01: change the "Import from GSServer" button so it can also import from the other mounts, and
add export and import. Choices made with the owner: the old whole-file "Mount settings" card on the setup page goes,
since this replaces it; positions and limits are blocked between different kinds of mount.

## What there is

- On /mount/{slot}/setup, one button, **Import settings**, with **Export** beside it (the download at
  `/export/mount/{slot}`, unchanged).
- Import settings asks where from:
  - **Another mount**: each other mount that has a driver, as "GS Mount N · name".
  - **A GS Mounts file**: a file that Export wrote, from any mount.
  - **GSServer**: as before (finds its settings, or Browse for user.config).
- All three show the same preview: the groups Site, Park, Guiding, Connection, Limits and Driver, each field
  "current -> imported", a tick for each group, and **Apply selected**. Nothing changes until then. **Back** returns to
  the choice of where from.

## What is taken

| Group | From another mount or a file |
|---|---|
| Site | The place, as values; linked to a matching saved site or saved as "Imported from <source>" |
| Park | Park positions and the selected one, added to or replacing this mount's by name, and the home sensor positions. Not whether it is parked |
| Guiding | Guide rates, guide pulses and move rates |
| Connection | The transport (port and speed, or address) |
| Limits | Horizon and hour angle limits, largest sync, axis travel, and what happens at a limit |
| Driver | The driver's options, only when both mounts use the same driver; never its kind of mount or settings version |

Not taken: the name, driver, voice, 3D view, charts, snap, PHD2, health thresholds, poll intervals, control mode, and
anything of PEC, its step count's lineage and offset included (pec.md). Undo puts back only what the import set.

## Rules

- Park and Limits are blocked when the two mounts are different kinds (German, fork, altazimuth), naming both.
- Connection is blocked while this mount is connected. A port or address another mount has is allowed, and the preview
  says which mount has it. Blocked groups cannot be ticked. Another mount's connection is not ticked to start with.
- A file is read as `Export` wrote it and checked as a whole-file import was: it must be a mount file (not the
  server's), within the version this build reads, with a driver that is installed, and valid. Its driver options are
  migrated if older. A saved site it names is linked if the place matches.
- Park positions and the site are refused while the mount is slewing. All chosen groups are saved in one change.
- The log records the source, the groups, and each value changed.

## Rules added after the review of 2026-12-23

- Park positions are turned for the target: a position is read as where the source's mount stands (its hemisphere and
  its driver's way of counting) and written as what drives the target there. The preview says when that changes them.
  Home sensor positions are copied as they are.
- Two park positions of one name are not imported.
- The preview and log show everything a group changes, the limit actions' park positions and tracking limit included.
- What a file does not hold is not offered. What the source leaves unset is named, and the target keeps its own.
- Driver options from a newer version of the driver are not offered. `mountType` and `version` are never copied,
  whatever their capitals.
- Apply needs something ticked. **Undo import** puts back what was applied until the panel is closed, and is refused
  if any of it has been changed since.

## Left out on purpose

- The whole-file import that replaced everything (`ISettingsFiles.ImportSlot`) is no longer offered on the setup
  page; the code stays for the Settings page's server file and for tests.
- The Settings page's server export and import are unchanged.
