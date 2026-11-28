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
- User scope: %LocalAppData%\<Company>\GS.Server.exe_Url_<hash>\<version>\user.config (XML). One folder per version;
  a different <hash> folder if the install path or signing changed.
- App scope/defaults: GS.Server.exe.config in the GSServer install folder (default
  {commoncf}\ASCOM\Telescope\GSServer).

## Finding the file
1. Search current user's %LocalAppData%, one level below each company folder, for GS.Server.exe_Url_* (do not
   hard-code company name).
2. List version subfolders containing user.config.
3. Pick highest System.Version; tie -> newest last-write time.
4. More than one _Url_ folder with candidates -> picker (path, version, last-write date, newest first).
5. Nothing found -> message + "Browse for user.config".
- Server runs as interactive user (AppID RunAs), so %LocalAppData% is correct.

## Reading
- Parse with XDocument: configuration/userSettings/<section>/setting[@name]/value. Do NOT use
  System.Configuration.ConfigurationManager.
- Values missing from user.config -> fall back to GS.Server.exe.config.
- Malformed XML -> show error, import nothing.

## Mapping
- Explicit table in code: GsServerSettingsMap (GSServer name -> GS.Mounts field, with unit conversion). Source names
  from GS.Server\SkyTelescope\SkySettings.cs and the Properties settings classes.
- Groups: Site (lat, long, elevation); Park (positions, default); Guiding (RA/Dec guide rates, min pulse durations,
  backlash, Dec pulse as GoTo); Connection (port + baud -> transport.fallbackPort; USB identity set when user picks
  adapter); Limits (horizon, meridian/hour-angle, axis); Driver (Sky-Watcher options with a matching driverSettings
  field: pPEC, encoders, advanced command set).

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
- Malformed XML -> nothing imported.
- Unmapped settings -> reported.
- Connection group refused while slot connected.
