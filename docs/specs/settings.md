# Settings implementation (extends SPEC.md section 14.1)

Owner's instructions, 2026-11-27. Implement exactly as follows.

## Location
- One file: %ProgramData%\GreenSwampMounts\settings.json. Only GS.Mounts.LocalServer writes it.
- Never store settings in the install folder. The installer never installs, overwrites or deletes settings.json;
  uninstall always leaves the folder (there is no box to remove it, from 0.1.14).
- Copies of the settings, sites, PEC curves and pointing models by version, and what happens at a change of version:
  [settings-backups.md](settings-backups.md).
- ASCOM Profile stores only the Chooser registration/description per ProgID, nothing else.

## Structure
- Root: schemaVersion (int), server { language, kestrelPort, lanEnabled, accessCodeHash, logging,
  hiddenMenuItems }, slots [ ... ].
- hiddenMenuItems (added 2026-12-29): the items of the left menu that are hidden, empty by default: "overview",
  "mount1" to "mount6", "sites", "notices", "logs", "support", "donation". A name not known, and "settings", hide
  nothing, without a message, and are kept when the file is written, so that a name from a newer version survives an
  older one. Letter case is ignored. A list that cannot be read (null, or not a list) becomes empty, and an entry
  that is not text is dropped, each with the usual message; a null entry is kept and ignored.
- Each slot: slot, driverId, displayName, transport { kind, usb { vid, pid, serial }, fallbackPort, baud, udp },
  pollIntervalActiveMs, pollIntervalIdleMs, site, park, limits, guideRates, allowRawCommands, controlMode,
  driverSettings { driver-owned, own version }.
- A slot missing from the file or with no driverId is "not configured".
- C# side: immutable records with validation in Core/Abstractions; driverSettings typed and validated by its driver.

## ISettingsService (GS.Mounts.Infrastructure)
- Load at startup -> migrate -> validate -> keep in memory. Readers get immutable copies; no shared mutable objects.
- Changes only via UpdateSlot / UpdateServer (a record, or a change made to the saved one). Serialize all updates.
- Each update: validate; refuse connection fields (driverId, transport, port, baud) while that slot's MountSession
  is running; write atomically (temp file + File.Replace, keep settings.json.bak); raise SlotChanged(slot) or
  ServerChanged.
- Running sessions apply safe fields live on SlotChanged (site, limits, poll intervals, guide rates, control mode,
  raw-commands switch). Kestrel port and LAN mode need restart (UI says so).
- ~~Saving a slot also updates its ASCOM Profile description shown in the Chooser.~~ Replaced 2026-11-28: the
  description is fixed at registration ("GS Mount N") and a save never changes it.
- Invalid values: reset that value to its default, log old -> new, keep the rest. Never crash on bad settings.
- Missing file with no backup: all slots unconfigured, server defaults. A first start (no settings or sites file of
  any kind) then sets up mount 1: new-install-defaults.md.

## Rules added after the review of 2026-12-23
- A missing file with a settings.json.bak beside it is recovered from the backup, with a warning. The same for
  sites.json.
- A file another program holds is tried again for about a second, when read and when written. A backup that cannot
  be read is never written over: defaults, read-only. Saves still happen one at a time and in order, but reading the
  settings does not wait for a save that is waiting for the file (added Dec 24, second review): until it is written,
  readers are given what was saved before.
- A slot is not taken to be parked when its file came from a backup or a newer version, or when its driver, mount
  type or connection (address, port or adapter; not speed) is changed. Both are said. Two adapters are compared by
  their identity, whatever the port; where only one side names an adapter (a port first typed or imported by name
  and later chosen from the list, or the other way round) the port's name is all there is to go by, and the slot
  stays parked if that is the same.
- Added 2026-12-24, from the review of the fixes: the same when an upgrade fails and a backup is used in the file's
  place, and when loading removes the position a slot is parked at (or cannot read its name): the slot is no longer
  taken to be parked, and the log says so. A slot parked at one position stays parked when another is removed.
- Added 2026-12-25, from the review of those fixes: the same when loading changes the position a slot is parked at
  without removing it (a number in it that cannot be read is dropped alone, which leaves other angles). A slot
  parked at one position stays parked when another is changed.
- Added 2026-12-26, the exception: a set put back at a change of version (settings-backups.md) comes back as it was
  saved. Whether each mount is parked, PEC's note of what its step count counts from and each mount's frame.json are
  as the set has them, and the user is told to check where each mount stands before moving it.
- A park or unpark that cannot be saved raises an alert until a later one is saved.
- A mount's settings file (`ISettingsFiles.ImportSlot`) never says how the mount stands now: whether it is parked,
  and what its step count counts from for PEC (`PecSettings.Lineage`, `StepOffset`), stay the slot's own, whichever
  mount the file was written from. (The last two added 2026-12-24: pec.md.) So does what has ended its step counts
  (`PecSettings.LineagesEnded`, added 2026-12-25).
- `pec.lineagesEnded` (added 2026-12-25, with no new schema version): a list of `{ lineage, why }`, the server's own
  note of what the slot's step count counted from and what ended it (`notParked`, `jumped`, `reSync`, `autoHome`), at
  most 64, oldest first. A file without it reads as an empty list, with nothing said. A version that does not know it
  keeps it as it is, like any field it does not know. A list that is not one is reset to empty, and an entry that
  cannot be read is removed, each alone and logged: the rest of `pec` is kept. A reason this build does not know is
  taken out of its entry, which then claims none.
- `limits.gotoSideNearMeridian`, `limits.keepSideMaxMoveDegrees` and `limitActions.trackingLimitMarginMinutes` (added
  2026-12-29, with no new schema version; [goto-side.md](goto-side.md)): which side of the pier a GoTo near the
  meridian takes (`keepCurrent`, `normal`, `normalKeepSmall`, `shortest`), the move across the sky that keeps the side
  (0.5 to 15 degrees), and the minutes of tracking a GoTo wants before the tracking limit (0 to 60, 0 for none). A file
  without them reads as `keepCurrent`, 5 and 10, with nothing said. A version that does not know them keeps them as they
  are, like any field it does not know. An option this version does not know, or a number out of range, is reset to its
  default alone and logged: the rest of the slot is kept. A change applies to a connected mount's next GoTo.
- `showGymTab` and `gym` (added 2027-01-01, with no new schema version; [gym-tab.md](gym-tab.md)): whether the Gym tab
  shows, and `{ range { axis1Minus, axis1Plus, axis2Minus, axis2Plus }, watchMinutes, restSeconds }`: the degrees each
  axis may turn each way (0 to 180), the minutes between "Are you still watching?" (5 to 30) and the rest between loops
  (0 to 600 seconds). A file without them reads as off, 30 each way, 15 and 10, with nothing said. A value out of range
  is reset to its default alone and logged; the four sides of the range are one value.
- The built-in park position, Default (added 2026-12-29): it is worked out for the mount and never saved, so no park
  position is saved under its name, in any letter case. `park.name` null is Default; a limit or the watchdog holds the
  word `Default`. A save that brings a position of that name gives it the lowest free number (`Default1` and so on),
  and what names it by the same spelling follows; a save in which a limit or the watchdog spells it otherwise is
  refused, as for any position that is not saved. Set park here, and ASCOM `SetPark`, write over the chosen position;
  with Default chosen they save a new numbered one and choose it. A park at Default, by a limit or by name too, is
  saved as `park.name` null.
- Reading an old file does the same (added 2026-12-29): a position saved as "Default", in any letter case, becomes the
  lowest free `DefaultN`, at the same angles. The chosen position, a limit and the watchdog follow if they spell the
  name as it does, and a mount parked there stays parked. A chosen name that matches none of them reads as null. A
  limit or the watchdog that spells it otherwise, or whose "Default" could not be read, is reset as for any position
  that is not saved. Each new name is said in a message at load, without marking the mount as reset. The file is not
  marked as migrated: it holds the new names from the next save, and until then reading it again gives the same names
  and the same message. The first start of a new version saves the file, so the message is normally said once.
  Settings put back at a change of version, and a wizard's draft, are read the same way.
- A version before this one does not know `Default` for a limit or the watchdog (2026-12-29): it takes it for a position
  that is not saved, resets it when it reads the file, and says so. For a limit that puts all of `limitActions` back to
  its defaults, which stop tracking.
- Park and home angles are within 360 degrees; a park position needs its angles; baud is 1200 to 921600. A chosen
  park name that is not saved is allowed and said at load.
- A driver value that cannot be read is reset alone, the rest of the driver's settings kept.
- A page's Save writes only what was changed on that page, laid over what is saved now. Server settings change in
  one step.
- A page says when a save is held in memory only, and Setup names what waits for the next connection (go to
  precision, least pulses, RA tracking offset, alt-az interval, capabilities).
- Settings saved while a mount is slewing apply when the slew ends.

## Migration (upgrades keep the user's old settings)
- ISettingsMigration { int From; void Apply(JsonObject root); } one class per version step (V1ToV2, V2ToV3...).
  Work on raw JsonObject, not typed classes.
- On load: read schemaVersion; back up original as settings.v{old}.bak; apply steps in order one version at a time;
  fill new fields with defaults; validate; save atomically at the current version.
- Drivers may version their own driverSettings with their own migration steps.
- Newer schemaVersion than this build knows (downgrade): load what is understood, NEVER save over the file, show a
  warning on Overview ("written by a newer version; changes won't be saved").
- Preserve unknown JSON fields when saving.
- Corrupt JSON: rename to settings.corrupt-{yyyyMMdd-HHmmss}.json, try newest .bak, else defaults; log and show on
  Overview. The same is done with a file holding text with half of a character that takes two (such as "\ud800"), and
  with one whose reading fails in any way not foreseen: no file can stop the server starting. A file with a newer
  schemaVersion is left in place all the same, as above, if that number can still be read: it has to come before the
  place where the file is damaged. The newest good .bak is then used for that run, or else defaults, and nothing is
  saved; the warning says that a newer version wrote the file, and which .bak was used. A damaged
  settings.json.bak that a newer version wrote is not written over either: whatever is used in its place, nothing is
  saved in that run, and the warning says that too. It ends with how to save changes again. With a backup in use that
  is not of a newer version (here settings.v2.bak): "To save changes again, move settings.json.bak to another
  folder, copy settings.v2.bak to a new settings.json.bak, and restart GS.Mounts." With defaults in use: "To save
  changes again, move settings.json.bak to another folder and restart GS.Mounts." A damaged settings.v{N}.bak of a newer
  version does not stop saving, as no save writes over it.
- When the .bak in use in place of a missing or damaged file was itself written by a newer version, nothing is saved in
  that run either, and the warning now says so: "The contents come from settings.json.bak. That was written by a newer
  version (schema 99), so changes won't be saved. To save changes again, install the newest version of GS.Mounts that
  you have used." Beside a damaged newer settings.json.bak it says: "The contents come from settings.v98.bak. That and
  settings.json.bak, which cannot be read, were written by a newer version, so changes won't be saved.", and then the
  same advice.
- All of this advice on how to save changes again is left out while another program holds one of the other backups, as
  that one may be read at the next start. The same holds for sites.json, with its own names. With every mount simulated
  nothing is saved in any case, whatever is moved or copied; a separate alert says so.
- A number too large to read (such as 1e400) is reset alone, as any other value that cannot be read. A site holding one
  stays in sites.json unused, as any other site that cannot be used.
- A mount entry whose slot number is already used or is not 1 to 6, one that is reset whole to defaults, and mounts
  or sites that are not a list have no place in the file a save writes. The file as it was is therefore first kept
  beside it as settings.dropped-{yyyyMMdd-HHmmss}.json (sites.dropped-... for sites.json). This is done at the start
  that finds such a thing, before anything is saved, and the start's warning names the file. Nothing the program does
  replaces or removes such a file; an identical one that is already there is used again. Until it can be made, nothing
  is saved.
- If settings.v{old}.bak cannot be written, the file is not upgraded: its contents are used in memory, nothing is saved
  in that run, and the warning names the .bak. The same copy is made of an older .bak that is recovered from.
- A migration step throws: stop, leave the original file untouched, use backup or defaults, log. Never write a
  half-migrated file.

## UI
- /mount/{slot}/setup edits that slot (also opened by SetupDialog()); /settings edits the server section.
- Driver-specific fields come from the driver's IDriverSettingsDescriptor (type, range, label resource key,
  lockedWhileConnected) rendered by one generic editor. WebUI never references driver projects.
- MountApiN changes only the live session, not saved settings (except control mode if allowed).
- Phase 1b: "Import from GSServer" button copies site, park positions, guide rates, port, limits into a slot.
- **Developer tools (SPEC.md section 14.1.5), changed 2026-12-29 at the owner's word:** they are on the Developer card
  of /settings, not in the tray's Support menu: the tick, the test notices, a typed support folder, the recent
  folders, simulate all, and use my own data. A choice is for the next start; the page restarts nothing and asks for
  nothing. The folder is typed or pasted, as a web page has no folder chooser that gives the server a path. The tray
  keeps only Use my own data, with its Restart now? question, so that there is a way back when the pages do not work.
  It shows whether the tick is on or not, and now for simulation alone too.
- **Menu Items (asked for by the owner, 2026-12-29):** a card of /settings, between the notices and the updates, with
  a tick for each item of the left menu, in the menu's order: Overview, the six mounts, Sites, Notices, Logs, Support
  and Donation (the menu's "Support on GoFundMe"). Settings is not on it and is always in the menu. A tick means
  shown, and every box starts ticked, while the stored list, hiddenMenuItems (see Structure), is of the hidden items:
  an older file shows everything. Saved with the page's Save, for the whole server; only the boxes changed on that
  page are laid over the list saved at that moment, and open windows follow without a reload.
  - A hidden mount is in the menu while its link is not Disconnected, so a failing link does not take it away. It
    leaves when it is disconnected, by hand or because the server gave up recovering the link.
  - Only the left menu changes: it is for room, not access. A hidden page opens by its address, from links and from
    tours; a hidden mount goes on working and stays on the Overview page, in the ASCOM Chooser and on the phone pages;
    the tray menu and STOP ALL MOUNTS are as before. A tour leaves out only a step that points at a hidden item.
  - The names, the order and the rule are in one place, GS.Mounts.Abstractions.Ui.MenuItems.

## Tests
- tests/GS.Mounts.Infrastructure.Tests/SettingsFixtures/v1.json, v2.json, ... one sample file per released schema
  version.
- Test: each fixture migrates to the current version and every original value survives.
- Tests for: atomic write, .bak creation, downgrade no-save, corrupt-file recovery, unknown-field preservation,
  connection fields refused while connected, SlotChanged raised.
