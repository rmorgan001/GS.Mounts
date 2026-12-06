# Settings implementation (extends SPEC.md section 14.1)

Owner's instructions, 2026-11-27. Implement exactly as follows.

## Location
- One file: %ProgramData%\GreenSwampMounts\settings.json. Only GS.Mounts.LocalServer writes it.
- Never store settings in the install folder. The installer never installs, overwrites or deletes settings.json;
  uninstall leaves the folder (optional unchecked "remove settings" task only).
- ASCOM Profile stores only the Chooser registration/description per ProgID, nothing else.

## Structure
- Root: schemaVersion (int), server { language, kestrelPort, lanEnabled, accessCodeHash, logging }, slots [ ... ].
- Each slot: slot, driverId, displayName, transport { kind, usb { vid, pid, serial }, fallbackPort, baud, udp },
  pollIntervalActiveMs, pollIntervalIdleMs, site, park, limits, guideRates, allowRawCommands, controlMode,
  driverSettings { driver-owned, own version }.
- A slot missing from the file or with no driverId is "not configured".
- C# side: immutable records with validation in Core/Abstractions; driverSettings typed and validated by its driver.

## ISettingsService (GS.Mounts.Infrastructure)
- Load at startup -> migrate -> validate -> keep in memory. Readers get immutable copies; no shared mutable objects.
- Changes only via UpdateSlot(slot, settings) / UpdateServer(settings). Serialize all updates (one at a time).
- Each update: validate; refuse connection fields (driverId, transport, port, baud) while that slot's MountSession
  is running; write atomically (temp file + File.Replace, keep settings.json.bak); raise SlotChanged(slot) or
  ServerChanged.
- Running sessions apply safe fields live on SlotChanged (site, limits, poll intervals, guide rates, control mode,
  raw-commands switch). Kestrel port and LAN mode need restart (UI says so).
- ~~Saving a slot also updates its ASCOM Profile description shown in the Chooser.~~ Replaced 2026-11-28: the
  description is fixed at registration ("GS Mount N") and a save never changes it.
- Invalid values: reset that value to its default, log old -> new, keep the rest. Never crash on bad settings.
- Missing file: all slots unconfigured, server defaults. A first start (no settings or sites file of any kind) then sets up mount 1:
  new-install-defaults.md.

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
  Overview.
- A migration step throws: stop, leave the original file untouched, use backup or defaults, log. Never write a
  half-migrated file.

## UI
- /mount/{slot}/setup edits that slot (also opened by SetupDialog()); /settings edits the server section.
- Driver-specific fields come from the driver's IDriverSettingsDescriptor (type, range, label resource key,
  lockedWhileConnected) rendered by one generic editor. WebUI never references driver projects.
- MountApiN changes only the live session, not saved settings (except control mode if allowed).
- Phase 1b: "Import from GSServer" button copies site, park positions, guide rates, port, limits into a slot.

## Tests
- tests/GS.Mounts.Infrastructure.Tests/SettingsFixtures/v1.json, v2.json, ... one sample file per released schema
  version.
- Test: each fixture migrates to the current version and every original value survives.
- Tests for: atomic write, .bak creation, downgrade no-save, corrupt-file recovery, unknown-field preservation,
  connection fields refused while connected, SlotChanged raised.
