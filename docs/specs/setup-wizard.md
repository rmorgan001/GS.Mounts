# First-run setup wizard — design

16 December 2026. Based on @rob's spec of the same date, changed as agreed the same day. Built.

## Purpose

Take an empty slot to a mount with its driver, connection, site, park position and limits set. For a first-time user
with one mount, in under ten minutes.

Not covered: PEC, charts, the look of the 3D model, PHD2, voice, snapshots, guide-rate tuning, backlash. The wizard
links to those pages at the end.

## The main rule

**The wizard only collects and saves settings.** It does not talk to the mount: no connection test, no search for the
mount, no motion. If the finished mount does not work, the user runs the wizard again.

## Entry

- Only from a **Setup wizard** button on the Overview page, always shown, also when no slot is configured. It never
  opens on its own. Empty slot cards and Slot Setup have no wizard button.
- Route `/mount/{slot}/wizard`, the step in the URL so a refresh keeps it.
- Five steps in a fixed order, the same for every slot, with "Step N of 5". Back is allowed up to Finish. Next unlocks
  when the step is valid.
- A slot with ASCOM clients connected cannot be set up until they disconnect (our call).

## Steps

### 1. Mount and connection

- Slot: the first empty one (1–6) is pre-selected; a configured slot may be chosen to set it up again. Name defaults
  to "GS Mount N".
- Driver: every registered one (Simulator, Sky-Watcher; Celestron when it registers). Then alignment: German
  equatorial, fork (polar) or alt-az (`DriverSettings.mountType` for Sky-Watcher).
- Sky-Watcher model list (EQ6-R, HEQ5, EQ8-R, EQM-35, AZ-EQ6, AZ-GTi, Star Adventurer GTi, …). It sets only the
  alignment and `Model3D.Mount`: EQ6-R → Eq6rPro, HEQ5 → Heq5Pro, EQ8/EQ8-R → Eq8rPro, EQM-35 → Eqm35Pro, any fork →
  Fork, otherwise Eq6rPro. The firmware decides the rest.
- Serial: ports with adapter name, VID/PID and serial number, adapters seen before for this mount type first. The
  USB adapter identity is saved, the port as `FallbackPort`. Network: address and port, default 192.168.4.1:11880.
  Baud under "Advanced".
- **Import from GSServer:** fills the wizard's steps from the existing import.
- Next: once a port or network address is chosen, or at once for the Simulator.

### 2. Observing site

- A saved site, a typed one (decimal or d° m′ s″, with N/S/E/W), or the existing GPS dialog. A new site is named and
  saved to the site list. The slot links to it (`SiteMode.Linked`) unless "Use for this mount only"
  (`SiteMode.Custom`).
- Refused: latitude 0 with longitude 0. Warned: longitude whose sign disagrees with the PC's time zone by more than
  3 hours; a southern site (RA directions reversed); a PC clock out by more than 2 s against GPS or network time.
- A text readback is required ("Backyard · 28.50° N, 81.40° W, 30 m"). No map in the first version (our call).

### 3. Home and park position

- A picture of home for the alignment: German equatorial counterweights down, scope at the pole; fork tube level
  toward the meridian; alt-az level, pointing north in either hemisphere. The user ticks **My mount is
  in this position**.
- Park position (changed 2026-12-29): **Default** is first with its degrees, then the saved positions, or **Park at
  home** while there are none. A new mount starts at **Park at home**, saved at Finish as "Home". Home is made at Finish
  whenever no position is saved, even with Default chosen; Default then stays chosen. More positions are added later on
  the mount's Setup page.
- A slot already set up keeps its positions, and its choice is pre-selected. One that parks at Default keeps it: the
  wizard used to change it to a saved position without a word. One whose saved park name names nothing also parks at
  Default, so it is shown as Default and stays there through Finish.
- Track after unpark (default on for equatorial).

### 4. Limits

Limits are on (`LimitActions.On`) for every slot the wizard makes. The step shows no 3D picture of the limits.

| Limit | Shown for | Default | Setting |
| --- | --- | --- | --- |
| Hour angle east / west | German equatorial | 15° each | `Limits.HourAngleLimitEastDegrees`, `…WestDegrees` |
| Tracking past the meridian limit | German equatorial | 0° (0–15) | `LimitActions.TrackingLimitDegrees` |
| GoTo side, asked as a question: does an imaging program do meridian flips? | German equatorial | Keep current side | `Limits.GotoSideNearMeridian` |
| Horizon (minimum altitude) | all | 0° | `Limits.MinimumAltitudeDegrees` |
| Refuse slews below the horizon | all | on | `LimitActions.HorizonLimitsSlews` |
| Axis travel | fork, alt-az | from the alignment | `AxisTravel` |
| Action at meridian / horizon limit | all | Stop (Park offered, at Default or a position) | `LimitActions.Meridian`, `Horizon` |
| Sync limit | all | 30° | `SyncLimitDegrees` |

- First ask "Is anything near the mount that the scope or camera could hit?" If yes, suggest a 10–20° horizon limit
  and a smaller hour-angle window, and say the wizard cannot detect pier collisions.
- A limit set to Park starts at Home, or at the first saved position, not at Default, which can be picked (2026-12-29).
- Turning limits off needs the tick "I understand the mount can run into the pier or tripod".
- Each field has a reset to default and Slot Setup's help text.

### 5. Summary and save

- Every value to be written, grouped by step, each with an Edit link. Guide rates are set to 0.5× sidereal
  (0.002089 °/s both axes) and listed.
- Nothing reaches the slot's settings before **Finish**. Finish validates, saves the slot (and a new site, saved at
  step 2, stays), and registers it with ASCOM if needed, with the existing dialog.
- Written: `DriverId`, `DisplayName`, `DriverSettings.mountType`, `Transport`, `Site`, `Park`, `HomePosition`,
  `Limits`, `LimitActions`, `AxisTravel`, `SyncLimitDegrees`, `GuideRates`, `Model3D.Mount`. No new settings format.

At the end: "In NINA or PHD2, choose GS Mount 1 in the ASCOM Chooser", "Set the mount to its home position before
connecting", and links to the mount's page, PHD2, guide rates, PEC, the 3D model and health thresholds.

## Drafts, Cancel, words, help, access

- The draft is kept in memory and in `wizard-draft-N.json` beside the settings files, saved at each Next. A draft
  under 7 days old is offered as "Continue where you left off".
- Cancel discards the draft after a confirm; the slot is as it was. Finish deletes the draft.
- `SettingsValidator` runs at each Next and at Finish; messages show on the step that owns the field.
- Every string in all five resource files; a help entry for each step; fields reuse the `Tip*` keys.
- Full keyboard use, visible focus, step changes announced to screen readers.

## Rules added after the review of 2026-12-23

- A model used only equatorial sets the alignment; AZ-GTi and AZ-EQ6 leave it and ask for it to be checked.
- Custom steps a revolution saved for the slot are shown in step 1 and the summary, with a button to drop them.
- "My mount is in this position" is dropped by a change of driver or alignment, by a draft continued more than 10
  minutes later or with the mount parked, and at Finish if the mount has been parked since. Nothing past step 3 is
  shown without it.
- Both limit actions on "Carry on", or a horizon of -90, need the same tick as limits off.
- A change of driver drops the home sensor offset, backlash and RA offset, and stops PEC playing on connect.
- The site moving across the equator turns the park positions; a park position at the default home stays at home. The
  summary says so.
- Added 2026-12-24, from the review of the fixes: the wizard starts from the hemisphere the slot's positions were
  made for (`Park.South`), not from where its site is now, so a turn still owed (the site moved across the equator
  elsewhere, and no connection since) is made in the draft and saved at Finish, with the same note in the summary.
  The same for a slot with no site that is given one, a saved site edited while the wizard is open or a draft is
  kept, and the home position when a site is imported. What an import has turned itself is not turned again.
- Added 2026-12-24, second review: for a fork the wizard starts from the latitude its positions were made for
  (`Park.Latitude`, sites.md), so a park position at home follows a site changed elsewhere, and Finish records the
  site's latitude.
- Added 2026-12-25, from the review of those fixes: a site imported moves the positions of a driver or alignment
  left behind in the draft as well, as a site typed in does, so that they come back turned for it.
- A watchdog park position that has gone is cleared, so the watchdog parks at the chosen one. One set to the
  built-in **Default** keeps it.
- Added 2026-12-29: a change of driver or alignment keeps Default where it is chosen, for Park, for a limit and for the
  watchdog, as it is worked out for the new kind of mount. A limit that parked at a saved position stops tracking.
- Because Finish makes Home, a watchdog left at the selected park position, which only stopped tracking while no
  position was saved, parks after it.
- A saved site typed or imported again is linked. A box that cannot be read says so and holds step 2.
- A draft that cannot be saved or deleted stops nothing. The last page says when nothing is written to disk.

## Approaches

| Approach | For | Against |
| --- | --- | --- |
| Test connection and motion inside the wizard | A bad setup is found at once | Connecting from a draft, a hold, a motion test and its safety rules |
| Collect everything, save, then test | No connection changes | Still needs the motion test and its safety rules |
| **Collect and save only** (chosen) | Small, and cannot move or disturb a mount | A wrong port or setting shows up only when the mount is first used |

Chosen by @rob: no motion or connection tests; a mount that does not work is set up again.

## How the parts fit

| Piece | Where |
| --- | --- |
| Wizard page and a component per step | `GS.Mounts.WebUI/Pages/Wizard/` |
| `SetupWizardViewModel` (draft, step validity) | `GS.Mounts.WebUI/ViewModels/` |
| Port list, baud, sites, park, limits | moved out of `SlotSetupViewModel` to be shared, not copied |
| Start button | `Overview.razor` |

New work that the first spec took to exist:

- The GSServer import writes straight to a slot. Step 1 needs it to fill the draft instead.

## Tests and acceptance

Automated:

- Running the wizard from start to Finish opens no port and sends the mount nothing.
- Finish writes settings that pass validation and survive a JSON round trip; Cancel writes no slot settings.
- Each default in step 4 reaches the saved slot.
- A draft over 7 days old is not offered; a fresh one resumes at its step.
- Every new string key is in all five files.

By hand:

- [ ] Empty server to a saved "GS Mount 1" in under 10 minutes.
- [ ] NINA and PHD2 connect to the new slot and guiding works.
- [ ] COM number changed between runs: the slot still connects by USB identity.
