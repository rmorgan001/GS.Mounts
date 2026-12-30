# Observing sites manager (extends SPEC.md section 14.1.4)

Owner's instructions, 2026-11-27. Implement as follows.

## Site record (GS.Mounts.Core)
- Id: int, assigned by the manager, starts at 1, increments, NEVER reused (file stores nextId).
- Name: common name, required, 1-64 chars trimmed, unique case-insensitive.
- LatitudeDeg: -90..+90, north positive.
- LongitudeDeg: -180..+180, east positive (same as ASCOM SiteLongitude); +180 stored as -180.
- ElevationM: -500..10000 metres. (Raised from 9000 by the owner, 2026-11-28, to cover ASCOM's range.) The ASCOM
  coordinate conversion takes nothing below -300 m, so a lower site is converted as -300 m.
- CreatedUtc, ModifiedUtc: set by the manager.

## Storage
- %ProgramData%\GreenSwampMounts\sites.json: { "schemaVersion": 1, "nextId": N, "sites": [...] }.
- Same machinery as settings.json: atomic write + .bak, versioned migrations, downgrade no-save, corrupt-file
  recovery, unknown fields preserved. Implement one shared JsonStore<T> used by both files.

## ISiteManager (interface in GS.Mounts.Abstractions, implementation in Infrastructure)
- GetAll() sorted by Name; Get(id); Create(SiteInput) assigns Id; Update(id, SiteInput) keeps Id;
  Delete(id, SiteDeleteMode { RefuseIfInUse, DetachSlotsToCustom }); SlotsUsing(id);
  event Changed (Created | Updated | Deleted + Id).
- SiteInput(Name, LatitudeDeg, LongitudeDeg, ElevationM). Calls processed one at a time; validation returns
  field-level errors.

## Slot site setting (replaces plain slot "site" object)
- { "mode": "Linked", "siteId": 2 }  or  { "mode": "Custom", "custom": { name?, latitudeDeg, longitudeDeg,
  elevationM } }.
- Linked: slot uses the site's current values; site updates apply live to every linked slot (after any slew in
  progress, and on a mount whose drift alignment is running a stage, when the stage has ended: added Dec 25).
- Custom: own values, same validation.
- A Custom setting may also carry "siteBefore": the number of the saved site the slot used before a program's push gave
  it this copy, else null. Any other change of the slot's site drops it, a mount's settings file does not carry it, and
  the number is not given to a new site.
- Linked -> Custom pre-fills from the site. "Save as new site" creates a site from custom values and links the slot.
  If the name is one that a program's push gave, and is taken, a number is added: "Site (12-29 16-42-05) (2)".
- siteId not found: warning on Overview; slot cannot connect until a site is chosen.

**Across the equator** (added Dec 23, from the review): park and home positions are axis angles, so each slot records which hemisphere they were made for (`Park.South`). However its site came to move, a slot whose resolved latitude is now on the other side has them turned when it next connects, with an alert; a connected mount keeps its hemisphere until then. The wizard records it at Finish, and the server records it at start for a file that does not say (added Dec 25, from the review of those fixes: so does the import of a mount's whole settings file that does not say, for the site that comes with it, and a fork's latitude with it). ~~Imports clear it.~~ Replaced Dec 24, from the review of the fixes: an import of park positions records the hemisphere it turned them for, and turns the slot's own park and home positions to it if they were made for the other, so that the one record is true of everything saved; a site imported or changed afterwards is then followed at the next connection like any other. Changed Dec 25, from the review of those fixes: an import onto a saved slot no longer turns the slot's own positions, as its mount may be connected or parked. Where a turn is owed the record stays as it is and the imported positions are saved turned back to it, so that the one record is still true of everything saved, and the turn takes them all when it is made, at the next connection or the unpark (mount-import.md).

**A mount that connects parked** (added Dec 24, from the review): it has not moved, and the turned angles of its park position are another pose, so nothing is turned at connecting. Its counters are set to the angles it was parked at, an alert says the turn waits, and the positions (park and home) are turned and saved when it is unparked, once; a mount left parked is treated the same at each connection until then. A mount whose driver starts it at home is no longer parked at connecting, and is turned there. The alert says "were turned" only once the turn is saved; a turn that cannot be saved is said so, the positions stay as they were, and it is tried again at the next connection. A home position now applies to a connected mount when it is saved, as a park position does.

**A fork's latitude** (added Dec 24, second review): a fork's home is level toward the equator, and its usual park position too, so they depend on the latitude itself and not only on its side of the equator; a German mount's do not, and nothing here changes one. A fork's slot records the latitude its positions were made for (`Park.Latitude`) beside the hemisphere. Wherever positions follow a site (a connection, the wizard, an import), a fork's park position that is at the usual home of the recorded latitude goes to the usual home of the new one, on either side of the equator; its other positions are turned only across the equator, as before. A move on the same side raises no alert, as the home itself moves without one. A site changed under a connected fork is followed at once, unless the mount is parked or slewing. A fork that connects parked at its home park position, or with no park position chosen, is taken to stand where the recorded latitude put it, with an alert, and its positions follow when it is unparked; parking with no position chosen records the latitude in use. The server records the latitude at start for a fork whose file does not say, when its site is on the side its positions were made for. With no latitude recorded (a turn already owed when this was added) the old latitude is taken as the same distance the other side of the equator, as before, and the alert's advice to check the positions stands. Changed Dec 25, from the review of those fixes: an import onto a saved slot does not make a move of latitude the fork owes, nor record the new latitude; the next connection or the unpark does, so a fork parked with no position chosen is still taken to stand where it was parked (mount-import.md).

**A fork's usual positions from before 0.1.10** (added Dec 25, left from the review of those fixes): versions before 0.1.10 worked a fork's usual home out through the pole between the equator and about 5 degrees north, and its usual park as far as about 10 degrees north: half a turn round on the first axis and past the pole on the second (at 3 degrees north the home was 180, 262 and is 0, -82), which is the same place in the sky and outside a fork's travel. South of the equator and further north they were as they are now. A slot set up then holds the old angles in a park position (the wizard's "Home", or one a move of latitude took home). A park position is known as the old usual home or park when its angles are what was worked out then for the latitude the positions were made for (`Park.Latitude`, or the site's if none is recorded), to a hundredth of a degree on each axis, the old usual home only in a slot with no home position of its own; any other position is one somebody chose and is never changed, and no other kind of mount is looked at. One that is known becomes the usual home or park as it is worked out now. This is done where positions follow a site: at a connection, and at the unpark for what waited; the session log is told once, with the old and the new angles, and nothing is said again once it is saved. A fork that connects parked at such a position has not moved: it is taken to stand at the angles it was parked at, with an alert, and the position is put right when it is unparked, as a turn is. Until the mount next connects, the pages show the old angles. A move of latitude (a connection, the wizard, an import onto a slot that owes one) knows the old usual home as the usual home, and takes it to the usual home of the new latitude; an import onto a saved slot leaves the slot's own positions for the connection. Not known, and so not changed: a fork parked by an earlier version with no park position chosen stood at the old usual park, and nothing saved says so; it is taken to stand at the usual park as it is worked out now.

## Delete a site in use
- RefuseIfInUse (default): fail and list slots. DetachSlotsToCustom: copy values into each linked slot as Custom,
  then delete. UI offers both.

- The horizon profile goes with the spot: a slot that stops using a saved site (deleted, its own values chosen, or a
  client's write) keeps the site's profile in its own values while it stays within about 100 m (added Dec 24). Moved
  further, its horizon is flat.

## What a page says
Added Dec 24, from the review.
- A deleted site is no longer a pointing model's default site: the model shows none. Its number stays in the model's file
  and is never given out again.
- The Sites page shows what is wrong with sites.json, as the Overview page does: that changes are not being saved, or how
  many entries cannot be used and are left in the file.
- Where a longitude is typed (the wizard, the Sites page, a mount's own site), one whose sign looks reversed against the
  computer's time zone is asked about. It is a question only; a distant observatory is saved as typed.

## ASCOM SiteLatitude / SiteLongitude / SiteElevation setters
- Per-slot setting allowClientSiteChanges (default true).
- Client set on a Linked slot: slot becomes Custom (site values + the change); the shared site is never modified by
  a client.
- Whatever a client changes, on a Linked or a Custom slot, gives the copy the name "Site (MM-dd HH-mm-ss)", the
  computer's local date and time (added Dec 30). Latitude, longitude and elevation come as three calls: the first that
  changes something sets the name, and later changes by the same client within 60 seconds of it keep it. After that,
  from another client, or once the site has been changed anywhere else, there is a new name. The same client is the same
  COM object, also if it disconnects and connects again; the 60 seconds do not follow a change of the computer's time. A
  write that changes nothing, or is refused, does not rename. A parked or slewing mount's site can be written as ever.
- Five seconds after the last change of such a push it is judged, once (added Dec 30). If a saved site is at the place
  (within 0.0003 deg and 1 m of elevation; the one used before if it is, else the nearest), the slot is linked to it;
  while the mount slews or a drift alignment runs, that waits until they end. If none is, the server works out what looks
  wrong, and keeps the site: a move of over 50 km, latitude and longitude both 0, a longitude whose sign looks reversed
  against the computer's time zone. The session log says what was changed and what came of it.
- More on the judging: a later change of the same push voids it, and the push is judged again. A match is never warned
  of, however far the mount moved. Warnings do not wait for a slew. While a link waits, the push is judged afresh every
  second, so a saved site edited or deleted meanwhile is not linked by mistake; a parked mount is linked at once. A link
  that could not be saved is not tried again. The distance is the great circle, in whole km rounded up, from the saved
  site used before, as it is now: the one Go back returns to. So a second push is not measured from the first one's
  copy. If there is no such site, it is from the site just before the push, and a mount that had no site is not judged
  on it. The time zone is taken without summer time.
- Going back (added Dec 30): while the slot's site is what the client left, the mount can be linked again to the saved
  site it used before the push, as that site is now, which ends the push for good. It is refused while the mount slews
  or is parked (also when it was left parked and is not connected), and while a drift alignment runs. There is nothing
  to go back to if no saved site was used before, if it has been deleted, or if the push was linked to that very site.
- The dashboard shows a notice for as long as the slot's site is what the push left, also once it is linked to the saved
  site it matched (added Dec 30, in place of "now custom"). Its lines: "Site changed by <client>; now <name>", or
  "...; it matches the saved site <site>, which the mount now uses"; each thing that looks wrong, on a line of its own,
  in the order distance, 0 and 0, sign; how to stop programs changing the site, naming the setting; and the Go back
  button, off with its reason while going back is refused, and absent if there is nothing to go back to. Until the push
  is judged it has no warning, and says the first of the two forms.
- The alert says the same in English: `slot{n}.site.changed`, a Warning, or once linked `slot{n}.site.matched`, an Info.
  When the judging adds a warning or a link, the words change: a notice closed before then shows again, and an alert
  already read is raised anew. A push that is judged and found to be neither says nothing new. The alert ends when the
  user goes back or the site is changed on a page. Neither is sent to a phone. A restart of the server ends the notice
  and its button, but not the alert, which can still colour the mount until it is read (`mount-health.md`).
- allowClientSiteChanges false: setters throw InvalidOperationException.
- While a stage of the slot's drift alignment runs, a setter that would change the site throws InvalidOperationException
  too (added Dec 25); one that writes what is there already changes nothing, as ever, and is not refused.
- On a Linked slot, a write within what rounding loses (0.0003 deg, about 30 m, and 1 m of elevation) changes
  nothing, and the link stays (added Dec 24). A slot's own values take exactly what is written.

## UI
- /sites page (SitesViewModel): table Id, Name, coordinates, elevation, slots using it; Add, Edit, Delete.
- Coordinate input: decimal degrees or D:M:S with N/S/E/W; stored decimal; displayed both ways.
- Slot setup: site picker (list + "Custom"), custom fields, "Save as new site".

## GSServer import (14.1.3)
- Site group: link to an existing site matching within 0.000001 deg, 1 m and half a degree
  Celsius (so that the temperature imported is not lost to another site's), else create "Imported from GSServer"
  (numbered if the name exists).

## Tests
- CRUD with validation errors; ids not reused after delete; unique names; +180 longitude normalized; linked slot
  updates on site change; delete refused when in use; detach copies values; ASCOM setter on Linked slot converts to
  Custom; missing siteId handled; sites.json atomic write, migration, corrupt-file recovery.
