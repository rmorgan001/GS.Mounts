# Import from GSServer (extends SPEC.md section 14.1.3, Phase 1b)

Owner's instructions, 2026-11-27. Implement as follows.

## Purpose
- Button "Import from GSServer" on /mount/{slot}/setup. Reads an existing GSServer install's saved settings,
  previews changes, applies chosen values to that slot via ISettingsService.UpdateSlot. GSServer files are READ
  ONLY, never modified.

## First step (before coding)
- Inspect GSServer source at C:\Users\Robert\source\repos\GSServer (read-only) and find every settings store and its
  format: Properties.Server, Properties.SkyTelescope, Properties.Gamepad, Properties.Alignment, Settings.Settings,
  Shared.Settings (see GSServer.SaveAllAppSettings). Record locations/formats in docs/PROGRESS.md.

## Where GSServer settings live (.NET Framework ApplicationSettingsBase)
- User scope: %LocalAppData%\<Company>\GS.Server.exe_Url_<hash>\<version>\user.config (XML), or
  GS.Server.exe_StrongName_<hash> for a signed build. One folder per version; a different <hash> folder if the install
  path or signing changed.
- App scope/defaults: GS.Server.exe.config in the GSServer install folder (default
  {commoncf}\ASCOM\Telescope\GSServer).

## Finding the file
1. Search current user's %LocalAppData%, one level below each company folder, for GS.Server.exe_Url_* and
   GS.Server.exe_StrongName_* (do not hard-code company name).
2. List version subfolders containing user.config.
3. Pick highest System.Version; tie -> newest last-write time. A version whose file holds no SkyTelescope section is
   passed over.
4. More than one installation folder with candidates -> picker (path, version, last-write date, newest first).
5. Nothing found -> message + "Browse for user.config".
- Server runs as interactive user (AppID RunAs), so %LocalAppData% is correct.

## Reading
- Parse with XDocument: configuration/userSettings/<section>/setting[@name]/value. Do NOT use
  System.Configuration.ConfigurationManager.
- Values missing from user.config -> fall back to GS.Server.exe.config.
- Malformed XML -> show error, import nothing. No SkyTelescope section -> error, import nothing.
- The names answered by GSServer's defaults are listed in a note.

## Mapping
- Explicit table in code: GsServerSettingsMap (GSServer name -> GS.Mounts field, with unit conversion). Source names
  from GS.Server\SkyTelescope\SkySettings.cs and the Properties settings classes.
- Groups: Site (lat, long, elevation); Park (positions, default); Guiding (RA/Dec guide rates, min pulse durations,
  backlash, Dec pulse as GoTo); Connection (port + baud -> transport.fallbackPort; USB identity set when user picks
  adapter); Limits (horizon, meridian/hour-angle, axis); Driver (Sky-Watcher options with a matching driverSettings
  field: pPEC, encoders, advanced command set).

## Rules added after the review of 2026-12-23
- Park positions and limits need a saved driver. Apply refuses park positions, limits and driver options if the slot's
  driver or mount type has changed since the preview.
- Added 2026-12-29: Apply refuses park positions and limits if the slot's own park positions, by name or angle, have
  changed since the preview: the names the import gives were worked out beside those there were then.
- Changed 2026-12-29: Default is the name of the built-in park position (settings.md), so GSServer's own "Default" is
  imported as "Default1", or the lowest number free both on the slot and among GSServer's own positions. If the slot
  has a numbered one at the same angles, to 0.01 degrees, that one is used, so the same import twice adds nothing. The
  chosen position, and a limit that parks there, follow by GSServer's exact spelling of the name. A limit that spells
  it otherwise names no position, and only stops tracking.
- Polar mode with PolarMode "Left": park positions and limits are not imported; a note says why.
- Park positions are merged: positions only the slot has are kept, the same names are replaced (a "Default" takes a
  number first, as above). A list with a nameless, duplicate or out-of-range (-360..360) position is rejected whole.
- Added 2026-12-24, from the review of the fixes: the hemisphere the positions were turned for is recorded
  (`Park.South`), and the slot's own park and home positions made for the other hemisphere are turned to it in the
  same save (mount-import.md, sites.md).
- Changed 2026-12-25, from the review of those fixes: on a saved mount a turn the slot owes is left to its next
  connection, as the mount may be connected or parked. The slot's own positions and the record stay, and the imported
  positions are saved turned back to the hemisphere recorded, for the turn to take with them. The setup wizard's
  draft is turned as before (mount-import.md).
- Horizon: HzLimitTracking / HzLimitPark / HzLimitSlewing give the altitude and what is done there (park at
  ParkHzLimitName if GSServer has it, else stop tracking). Meridian: LimitPark / LimitTracking / ParkLimitName /
  AxisTrackingLimit likewise. A limit GSServer has switched off leaves the slot's own, with a note.
  An AxisTrackingLimit over 15 is imported as 15, the most a slot may hold, and the report says so.
- CustomGearing: the custom steps a revolution (and RA tracking offset) go to the driver's fields, else a note.
- Guiding also takes MinPulseRa, MinPulseDec and DecBacklash. PpecOn goes to the driver's pPec setting.
- The largest sync and "no sync past meridian" are separate, so one rejected does not take the other.
- Connection: the USB adapter is kept while the port is the same, and shown in the preview when it would be lost.
  A speed never saved is GSServer's 9600.
- Setup wizard: Finish saves the slot as saved now plus the wizard's answers and the imported groups (imported guide
  rates included). It shows rejected values, notes and why a group was left out, and logs them.

## Applying
- Preview: each field "current -> imported", grouped, checkbox per group.
- Apply selected groups in ONE UpdateSlot call (validation, connection-field lock while connected, atomic save,
  SlotChanged all apply).
- Import report on page + log: unmapped GSServer settings and values that failed validation.
- Log: source path, version, groups applied, values changed.

## Tests (fixture folder trees with sanitized user.config files)
- Several version folders -> newest picked.
- Two _Url_ folders -> picker shown.
- Missing values -> fall back to exe.config.
- A _StrongName_ folder is found.
- Malformed XML -> nothing imported.
- Unmapped settings -> reported.
- Connection group refused while slot connected.
