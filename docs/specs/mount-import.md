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
| Park | Park positions and the selected one, added to or replacing this mount's by name (one called Default gets a number, see below), and the home sensor positions. Not whether it is parked |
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
- Added 2026-12-24, from the review of the fixes: the hemisphere the imported positions were turned for is recorded
  (`Park.South`: the target's site, the one imported with them, or the source's if the target has none). The
  target's own park positions and home position that were made for the other hemisphere are turned to it in the same
  save, so a site imported with the positions, after them, or changed later is followed (sites.md). A source that has
  crossed the equator and not connected since is read as it will park once turned. A parked target that owes a turn
  is unparked first, as for any change of its park position.
- Added 2026-12-24, second review: a fork's own park position at home goes to the home of the new latitude in that
  save, by the latitude recorded for it (`Park.Latitude`, sites.md), and the new latitude is recorded.
- Changed 2026-12-25, from the review of those fixes: an import onto a saved mount no longer makes a turn the mount
  owes. The mount may be connected, and keeps its hemisphere until it next connects, or parked, and stands where it
  was parked: with its own positions turned in the save, a connected mount parked at the mirror image of its park
  position, and a parked fork lost the latitude it was parked at. So when the target's positions are recorded as made
  for the other side of the equator from its site (the site imported with them counts), or a fork's for another
  latitude, its own park and home positions and the record (`Park.South`, `Park.Latitude`) are left as they are, and
  the imported positions are saved turned back to what is recorded. The turn is then made as for any site moved
  across the equator, at the next connection or when a parked mount is unparked (sites.md), and takes the imported
  positions with the mount's own. A parked target is unparked first only when the import would change its chosen
  park position. The preview shows the positions as they are saved, and says that they are turned. With nothing
  owed, or no hemisphere recorded, the import is as before. So is the setup wizard's draft: the wizard makes the
  turn in its draft, and saves only with the mount disconnected (setup-wizard.md).
- Two park positions of one name are not imported. Two that are both called Default are, each with a number of its own
  (changed 2026-12-29).
- Changed 2026-12-29: Default is the name of the built-in park position (settings.md). A position that a file
  has saved as "Default" is imported as "Default1", or the lowest number free in both the file and the target. If the
  target has a numbered one at the same angles, to 0.01 degrees and as they are saved on it, that one is used, so the
  same import twice adds nothing. The chosen position, and a limit that parks there, follow. The preview shows the new
  name.
- An import never chooses Default (2026-12-29). A source with nothing chosen parks at Default, but that cannot be told
  from never having chosen, so the target's own choice stays. A limit that parks at the built-in Default is imported
  as it is, with or without the positions.
- A file that holds a saved "Default", and in which a limit or the watchdog spells that name otherwise, is refused, as
  for any park position that is not saved (2026-12-29).
- A mount's file read whole onto a slot (`ISettingsFiles.ImportSlot`) replaces that slot's positions, so its "Default"
  takes the lowest number free in the file alone (2026-12-29).
- Added 2026-12-29: Apply refuses park positions and limits if the target's own park positions, by name or angle, have
  changed since the preview: the names the import gives were worked out beside those there were then.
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
