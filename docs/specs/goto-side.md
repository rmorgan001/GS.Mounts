# GS.Mounts – GoTo Side Near the Meridian

Corrected copy of 29 Dec 2026, checked against the code of GS.Mounts 0.1.15. The changes from the first copy, and the
questions still open, are listed at the end.

## Summary

A per-slot setting decides which pointing state a German equatorial mount uses when a GoTo or `DestinationSideOfPier`
target lies inside the hour angle limit on its side of the meridian. The default is **Keep current side**, which is how
GS.Mounts chooses today, so existing installs keep their choice of side. Two things change for every option, the default
included: the tracking-limit guard, on at 10 minutes, and a SideOfPier write just past the west limit (both under Rules
for every option). Normal side, keep for small moves is the alternative for imaging with NINA. Outside the limits there
is only one valid pointing state, and the setting has no effect. The hour angle limits default to 15° on each side, so
by default the setting covers targets within an hour of the meridian.

## Background

GSServer 1.2.2.7 chose the side with the shorter RA-axis move inside its flip angle. From a park on the west side of the
pier (RA axis 5.75°, Dec axis 130°), a target less than an hour east of the meridian went through the pole to the
post-flip side, so NINA never flipped. GSServer 1.2.3.7 keeps the current side instead, and a user’s tests on an EQ8-R
(3, 4, 23 and 26 Dec 2026) confirmed it fixes that case. They also showed the cost of keep-side: from the west side of
the pier, targets up to 45 minutes west of the meridian stayed counterweight-up, so NINA flipped almost at once.

## Current behaviour in GS.Mounts

GS.Mounts already implements Keep current side. The setting adds the other options without changing these parts:

- `AxisGeometry.GermanTarget` keeps the current side inside the flip limits, takes the normal side from the pole
  (`IsNearPole` and outside the flip limits), and takes the other side for a forced flip.
- Slews and `DestinationSideOfPier` both go through `AxisGeometry.SlewTarget`.
- `SlewGoal.Equatorial` chooses the side once per slew; `SameSide` keeps it for later corrections.
- `PointingLayer.SideOfPier` returns without moving when the mount is already on the requested side.
- `GeometryOptions` has separate `HourAngleLimitEastDegrees` and `HourAngleLimitWestDegrees`, 15° each by default
  (LimitSettings in SlotSettings); TrackingLimitDegrees defaults to 0, at most 15.
- A sync (`MountSync.Apply`) takes the nearer solution when the counterweight is up and the position is within 30°.
  Otherwise it asks `SlewTarget`, so today it follows the keep-side rule.
- There is no pending flip: a SideOfPier write starts its slew at once.
- The spiral search and drift alignment slew through the ordinary GoTo (`SlewToCoordinatesAsync`). The spiral refuses a
  point that would change side only while its Limits box is ticked (`MountPanel.WouldFlip`).

## Options

- **Normal side, keep for small moves**
  - Enum value: `NormalKeepSmall`
  - Behaviour inside the limits: Normal (counterweight-down) side, except stay on the current side when the target is
    less than `KeepSideMaxMoveDegrees` on the sky from where the mount points
  - Best for: Imaging with NINA, or any program that flips by writing SideOfPier: the side matches what the program
    expects, and a re-centre never switches
  - Cost: One threshold to explain. A flip asked for by sending the GoTo again does not happen, because that is a small
    move
- **Normal side**
  - Enum value: `Normal`
  - Behaviour inside the limits: Always the normal side
  - Best for: Simplest rule. The only option under which sending the GoTo again after the meridian flips the mount
  - Cost: A re-centre between the meridian and NINA’s flip flips the mount itself
- **Keep current side (default)**
  - Enum value: `KeepCurrent`
  - Behaviour inside the limits: Stay on the current side whenever it is valid (today’s behaviour)
  - Best for: Fewest pole crossings
  - Cost: From the west side, targets up to an hour west stay counterweight-up and NINA flips at once. A GoTo sent again
    after the meridian does not flip until the target is past the west limit
- **Shortest move**
  - Enum value: `Shortest`
  - Behaviour inside the limits: The side with the smaller RA-axis move (GSServer 1.2.2.7)
  - Best for: Visual use
  - Cost: From park, eastern targets go to the post-flip side; NINA never flips

A sync and a guide pulse (a dither) choose no side under any option.

## Rules for every option

- **Scope.** Only German equatorial mounts, and only when both solutions are inside the flip limits. AltAz and fork
  paths are unchanged, and so are the horizon limit, Apply the horizon limit to slews, axis travel, the largest sync and
  park and home (fixed axes). The east limit governs a target that has yet to cross the meridian and the west limit one
  that has crossed it, so the setting applies only on a side whose limit is above 0. With an east limit of 0, eastern
  targets always go to the normal side whatever the option. The same holds below the pole: a circumpolar target near
  lower culmination is in a choice zone too. A slew to altitude and azimuth on a German mount makes the same choice,
  without the guard.
- **Forced flip.** A `SideOfPier` write, the UI flip button or the Mount API flip command always takes the other side. A
  write to the side the mount is on does nothing, wherever the mount stands. With the counterweight up past the west
  limit but within the tracking allowance, a write to the other side, which there is the normal (counterweight-down)
  one, flips the mount instead of being refused (there is a tracking allowance only while Limits On is ticked and the
  meridian action is not Do nothing, as in the existing limit code), so a client’s late flip still works. The flip
  button is offered there too (`CanFlipSideOfPier`). Anywhere else outside the flip limits a write to the other side is
  refused, as it is today: from the counterweight-down side, from past the tracking limit, and past the west limit when
  there is no tracking allowance.
- **At the pole.** Within 1° of the pole and outside the flip limits (home, or a park at the pole), the mount has no
  side: use the normal side. Shortest move skips this rule.
- **One selection.** Slews and `DestinationSideOfPier` all call `AxisGeometry.SlewTarget`. Each caller says how the side
  is to be chosen: by the setting (a GoTo from a client or the page, and `DestinationSideOfPier`), keep the current side
  (a sync, a spiral point), or the normal side (drift alignment, and the offer before a PEC capture). GS.Mounts has no
  pending flip to consume: a SideOfPier write starts its slew at once, and `DestinationSideOfPier` changes nothing.
- **Chosen once per slew.** Spiral search points always keep the current side, like a sync: with its Limits box ticked
  the spiral refuses a point that needs a meridian flip, and a side option must not make more points need one. Its check
  (`MountPanel.WouldFlip`) is made with the same keep-side choice. A sync never uses the option. It is resolved as it is
  today: by the nearer solution when the counterweight is up and the position is within 30°, and otherwise by the
  keep-side rule, because choosing the other side would move the axes’ zero by up to 180°. Precision corrections keep
  the side chosen at the start (`SameSide`), whatever the option.
- **Tracking-limit guard.** If the chosen side would reach the tracking limit within TrackingLimitMarginMinutes of
  tracking (default 10, 0 turns the guard off), and the other solution would not, use the other one. The only limit
  ahead of a tracking mount is the western one (west limit plus the tracking allowance, as in
  DegreesAheadToHourAngleLimit), so there is no east-side check. Not applied to a forced flip, or to a slew to altitude
  and azimuth, which ends with tracking off. `AxisGeometry` cannot work the guard out alone: it has the hour angle
  limits, but not the tracking limit, Limits On, the meridian action or the tracking rate. `PointingLayer` passes it the
  degrees of tracking wanted ahead (the margin at the selected tracking rate) and the allowance. That is the allowance
  the limit headroom gauge uses (`Meridian` and `Headroom` in PointingLayer), so the guard, the gauge and the limit
  action always agree. The guard is off with Limits On unticked or the meridian action set to Do nothing; the decision
  line then says GuardInactive. It is not switched off by the mount being parked, or by tracking being off, when
  `DestinationSideOfPier` is asked: the answer is for the GoTo that would follow, which tracks.
- **Logging.** Every decision, flip request, sync and side change is written to the session log at Information, as set
  out under Logging and diagnostics.

## Settings and Setup page

| Setting | Type | Default | Range |
| --- | --- | --- | --- |
| `GotoSideNearMeridian` | enum `GotoSide` | `KeepCurrent` | the four options |
| `KeepSideMaxMoveDegrees` | double, degrees | 5 | 0.5 to 15 |
| `TrackingLimitMarginMinutes` | double, minutes | 10 | 0 to 60; 0 turns the guard off |

- Per slot, in `SlotSettings`: the option and the threshold with the hour angle limits (`LimitSettings`), the margin
  with the tracking limit (`LimitActionSettings`). `PointingOptionsFactory` maps the first two into `GeometryOptions`
  and the margin into `PointingOptions`, beside `TrackingLimitDegrees`.
- No schema-version bump and no migration: a file without the three fields reads as the defaults, as `pec.lineagesEnded`
  was added (docs/specs/settings.md, which gets a line for these). A bump would stop an older version of GS.Mounts
  saving the file.
- `SettingsValidator` checks the ranges of the threshold and the margin.
- GSServer import: no equivalent setting, so the slot’s own values are left as they are.
- On `/mount/{slot}/setup`, next to the hour angle limits: a dropdown with a one-line description per option, and the
  threshold field shown only for Normal side, keep for small moves. Both are greyed out only while both hour angle
  limits are 0. A note under them shows where the choice applies, for example “Choice applies to targets within 0° east
  / 15° west of the meridian”. The margin sits next to the tracking limit, with the help text “Set this longer than your
  imaging software’s delay after the meridian plus your longest exposure.”

## Implementation

- `src/GS.Mounts.Core/Pointing/GotoSide.cs` (new): The enum
- `src/GS.Mounts.Core/Pointing/GeometryOptions.cs`: `GotoSideNearMeridian` and `KeepSideMaxMoveDegrees`, with defaults
- `src/GS.Mounts.Core/Pointing/PointingOptions.cs`: `TrackingLimitMarginMinutes`, beside `TrackingLimitDegrees`
- `src/GS.Mounts.Core/Pointing/AxisGeometry.cs`: `SlewTarget` takes how the side is to be chosen and what the guard
  needs. `GermanTarget` switches on it after the existing checks for one solution, a target at the pole and a forced
  flip. It returns its reason with the target and writes no log line
- `src/GS.Mounts.Core/Pointing/SlewGoal.cs`: `Equatorial` and `Horizontal` pass the choice and the guard through, and
  keep the reason of the first choice
- `src/GS.Mounts.Core/Pointing/MountSync.cs`: `Apply` (line 105) asks `SlewTarget` for the keep-side choice whatever the
  option; the `SyncSide` line
- `src/GS.Mounts.Core/Pointing/PointingLayer.cs`: Works out the guard’s degrees and allowance. A slew entry that takes
  the choice, for the spiral and drift alignment. SideOfPier setter and `CanFlipSideOfPier`: allow the flip to the
  normal side within the tracking allowance (today both require IsWithinFlipLimits, lines 1307 and 1276). The
  session-log lines from Logging and diagnostics, written once for each GoTo, question and write
- `src/GS.Mounts.Abstractions/Settings/SlotSettings.cs`: Three settings, no schema bump
- `src/GS.Mounts.Abstractions/Settings/SettingsValidator.cs`: The ranges of the threshold and the margin
- `src/GS.Mounts.Infrastructure/Pointing/PointingOptionsFactory.cs`: Map the settings into `GeometryOptions` and
  `PointingOptions`
- `src/GS.Mounts.LocalServer/Sessions/MountConnection.cs`: The copy of settings changed while connected (about line 673)
  takes the three new values, so a change applies to the next GoTo without a reconnect
- `src/GS.Mounts.LocalServer/Web/MountPanel.cs`, `IMountPanel`, `MountDashboardViewModel.cs`: The spiral’s check
  (`WouldFlip`) and its slew use the keep-side choice
- Setup page in `src/GS.Mounts.WebUI`: Dropdown, threshold field and margin field
- `docs/specs/settings.md`: The three fields

The decision in `GermanTarget`, after the existing checks for one solution, a target at the pole and a forced flip:

```csharp
var atPole = IsNearPole(currentApp) && !IsWithinFlipLimits(current);
var smallMove = SpiralSearch.Separation(Pointing(current), Pointing(primary))
                < options.KeepSideMaxMoveDegrees;
var useOther = choice switch
{
    GotoSide.Shortest        => IsNearerOnAxis1(other, primary, current),
    _ when atPole            => false,
    GotoSide.Normal          => false,
    GotoSide.NormalKeepSmall => otherIsPresentSide && smallMove,
    GotoSide.KeepCurrent     => otherIsPresentSide,
    _                        => false
};
var chosen = useOther ? other : primary;
var rival = useOther ? primary : other;
if (guard is { } wanted && Ahead(chosen) < wanted && Ahead(rival) >= wanted) chosen = rival;
return chosen;
```

- `choice` is what the caller asked for: the setting’s option, or Keep current side or Normal side when the caller fixes
  it.
- `Pointing(x)` is `ToEquatorial(MountToApp(x), 0)`, so the small move is measured on the sky with the helper the spiral
  already has. RA-axis travel alone would count a 40° move in declination as small, and a 1° move at declination +85° as
  11°.
- `guard` is the degrees of tracking wanted ahead, null when the guard is off. `Ahead(x)` is
  `DegreesAheadToHourAngleLimit(x.Axis1Degrees, allowance)`.
- Shortest move is tested first, so it skips the pole rule.

## Tests

Run each case for every option, at latitudes 44° N and 44° S, with east and west hour angle limits of 15° and a tracking
limit of 10°. Add them beside the existing `AxisGeometry` and `PointingLayer` tests. The park is on the west side of the
pier: RA axis 5.75°, Dec axis 130°. At 44° S each case starts from the mirror image and ends on the same kind of side,
which has the same pier-side name as in the north: the normal side is pierWest for a target east of the meridian and
pierEast for one west of it, in both hemispheres.

1. From the park, GoTo a target 30 minutes east of the meridian.
2. From the same park, GoTo a target 30 minutes west.
3. From home, GoTo a target 5 minutes east.
4. On the normal side on a target 30 minutes east, write SideOfPier to flip to the counterweight-up side, then GoTo the
   same target again. The other way, flipped from the counterweight-up side to the normal side, every option stays on
   the normal side.
5. A 2° re-centre near the meridian: (a) from the normal side at 1° east to a target 1° west; (b) from the
   counterweight-up side at 3° west to a target 5° west.
6. `DestinationSideOfPier` before each GoTo equals the side the GoTo ends on. Asked while parked, it equals the side of
   the GoTo made after the unpark.
7. With the tracking limit set to 0, from the pre-flip side at 13° west, GoTo a target 14° west (1°, about 4 minutes,
   from the limit). Repeat with the margin at 0.
8. Both hour angle limits at 0: the setting has no effect.
9. Sync, with the option Normal side and No sync past the meridian unticked (its default): from the normal side at 2°
   east, sync to a position 3° west. The side is unchanged and axis 1 changes by about 5°, not 175°. A sync from the
   counterweight-up side within 30° is resolved before any option is looked at, so it cannot show this.
10. `DestinationSideOfPier` asked while a flip is under way changes nothing: the flip ends on the side asked for.
11. A flip asked for by the GoTo alone: from the pre-flip side at 5° west, GoTo the same target again.
12. Below the pole: from the park, GoTo a target at declination +70° that is 30 minutes short of lower culmination.

The side each case ends on, N for the normal (counterweight-down) side and U for the counterweight-up side:

| Case | Keep current side | Normal side | Normal side, keep for small moves | Shortest move |
| --- | --- | --- | --- | --- |
| 1 | N | N | N | U |
| 2 | U | N | N | N |
| 3 | N | N | N | N |
| 4 | U | N | U | U |
| 5a | U, side kept | N, side changed | U, side kept | U, side kept |
| 5b | U | N | U | U |
| 7, margin 10 | N, reason Guard | N | N, reason Guard | N, reason Guard |
| 7, margin 0 | U | N | U | U |
| 8 | N | N | N | N |
| 11 | U, no flip | N, flips | U, no flip | U, no flip |
| 12 | U | N | N | U |

The table was worked out by hand from `GermanTarget` as it is now and from the rules above. A test that disagrees with
it is to be understood before either is changed.

Asymmetric limits, for every option:

- East 0°, west 15°: from the park, GoTo a target 30 minutes east. N under every option: there is one solution.
- East 0°, west 15°: from the park, GoTo a target 30 minutes west. As case 2.
- East 15°, west 0°: from the park, GoTo a target 30 minutes east. As case 1. The guard does not act: with the 10°
  tracking limit the normal side has 70 minutes of tracking ahead.

SideOfPier past the west limit (west limit 15°, tracking limit 10°):

- On the pre-flip side at 18° west, counterweight up, write the other side. Expect a flip to the counterweight-down
  side, and the flip button offered.
- There, write the side the mount is on. Nothing happens, and it is not an error.
- On the counterweight-down side at 18° west, write the other side. Expect it to be refused.
- Standing at 26° west with the counterweight up, where the limit action has stopped tracking: a write to the other side
  is refused, and a write to the side the mount is on does nothing.
- With Limits On unticked, or the meridian action Do nothing, at 18° west on the pre-flip side: a write to the other
  side is refused, as today.

Existing tests: `AxisGeometry` tests are not affected, because the guard acts only when `PointingLayer` passes it. A
`PointingLayer` test that slews from the pre-flip side to a target with under 10 minutes of tracking before the limit
(12.5° to 15° west with no tracking limit) now ends on the normal side, by the guard. Such a test is changed knowingly.
Any other failure points to a change in `GermanTarget` that alters Keep current side.

## Related features

### Headroom checks for long tracking jobs

- **PEC capture and resync.** Before starting, compare the tracking headroom to the meridian limit with the planned
  length (worm period × turns, plus one minute). If it is shorter, the card says how many minutes are left and offers to
  slew to the normal side first, or to start anyway.
- **Drift alignment.** Its GoTo always asks for the normal side, whatever the option (`SessionDriftMount.SlewTo` passes
  that choice). It picks the star so that the stage’s planned length fits in the headroom; if no star fits, it says so
  before slewing.
- Both use the same headroom as the guard and the limit headroom gauge, and are skipped when that headroom is not
  active.

### Flip overdue notice

- On the pre-flip side past the meridian, when the headroom falls below `TrackingLimitMarginMinutes` and no SideOfPier
  write or flipping GoTo has been asked for, raise a Warning notice: “Meridian limit in N min — no flip requested”.
- It goes through the existing notices, the alert centre and phone alerts, clears when the mount flips or stops
  tracking, and is raised once per crossing.
- Session log line `FlipOverdue` (Warning) with minutes left, hour angle, side, and the last client that slewed or
  synced.
- Off when the headroom is not active.

### Show the side before a GoTo

- The GoTo dialog on the Actions card shows the side the slew will end on and why, for example “Will end on pierWest
  (counterweight down) — keeps the current side”, updated as the coordinates change.
- The no-motion check that `SlewToCoordinates` already makes (`SlewProblem` in PointingLayer, the preview before it
  moves) returns the side, the reason code, and whether the guard changed it. A preview writes no decision line.
- The Mount API exposes the same preview, so scripts and support can see a decision without moving the mount.

### GSServer import

- HourAngleLimit: HourAngleLimitEastDegrees and HourAngleLimitWestDegrees, both the same value
- AxisTrackingLimit: TrackingLimitDegrees, capped at 15
- (no setting): GotoSideNearMeridian, KeepSideMaxMoveDegrees and TrackingLimitMarginMinutes are left as the slot has
  them

The import report lists each mapped value and says when the tracking limit was capped. Before this, a
tracking limit over 15 failed the settings check, and the import refused the whole limit-action item, its action and
park position with it (`GsServerImport`, `GsServerSettingsMap.MeridianAction`).

### Simulator meridian test preset

- A Simulator-only button, “Meridian test”, shown with the developer options on (2026-12-30), that sets up the cases from a user’s reports: a target 10 minutes east of
  the meridian, starting from a park on the west side of the pier, or one on the east side.
- A second target, two minutes east, crosses the meridian while you watch. A faster Simulator clock would not help: the
  meridian comes by the server’s clock, not the Simulator’s.
- It logs `GotoSideSettings` and a marker line, so a test log is easy to find.

### ConformU per option

- `tools/verify.ps1` runs ConformU once per GoTo side option on a Simulator slot, at 44° N and 44° S, and keeps each
  run’s report.
- A run fails if SideOfPier and DestinationSideOfPier disagree.
- In a ConformU log of mount 1 (ConformU_Logs, run 1), ConformU asks `DestinationSideOfPier` at 2 hours of hour angle,
  outside a 15° zone; only its SideOfPier write test tracks through the meridian. So these runs show that nothing is
  broken, and agreement inside the zone is shown by test 6. A run takes over 25 minutes, so eight take over three hours:
  they are run on request, not with every verify.

### Release note and help

- The release notes say what the setting does, that the default keeps today’s choice of side, what changes for every
  option (the guard and the late flip), and when to choose another option.
- The Help section starts with a short “What changed” box linking to the full section, for the first two releases after
  this one.

## Logging and diagnostics

A user’s session log alone must show why the mount went to each side, without a monitor log or a rerun. Every line below
goes to the session log at Information (Warning where marked), so it is there at the default log level users send in.

### Format

- One line per event, pipe-separated fields in a fixed order, like the GSServer session log, so GS.WebTools and other
  analyzers can read them.
- Numbers in invariant culture (decimal point, not comma) whatever the PC’s language. Angles in degrees to 4 decimals,
  times in UTC with milliseconds.
- Each line names the slot and carries an id. A GoTo’s is its slew’s, a `DestinationSideOfPier` question has its own,
  and a SideOfPier write shares one with the flip it starts and that flip’s result. A GoTo’s line also names the
  question, if one was asked for the same coordinates (within 1 arc minute) in the minute before it, so a support reply
  can follow one target from question to result.
- One line for each event. The choice is worked out more than once for a slew (the check that the target can be reached,
  the slew’s own aim, the planner), and again by the page for its flip button and by a preview. None of those writes a
  line: `GermanTarget` returns its reason, and the caller that is the event writes it.
- A program may ask `DestinationSideOfPier` every second. The same question with the same answer is written once, and
  again only when the answer or its reason changes, or after a minute.

### Lines

- **Settings at connect and on every change**
  - Name: `GotoSideSettings`
  - Fields: Option, KeepSideMaxMoveDegrees, TrackingLimitMarginMinutes, east and west hour angle limits, tracking limit,
    meridian limit action and park name, latitude, the selected park position and its side
- **Each side decision (GoTo, DestinationSideOfPier, forced flip)**
  - Name: `GotoSideDecision`
  - Fields: Id, caller, target RA/Dec, hour angle, current mount and app axes, current side, both candidates (axes and
    side), RA-axis move to each, distance on the sky, small-move result, pole rule used, headroom in minutes for each
    candidate, guard used, chosen side, reason
- **A target with one solution**
  - Name: `GotoSideDecision`
  - Fields: Same line, reason `OutsideLimits`, candidates for the other side left empty
- **SideOfPier write**
  - Name: `SideOfPierRequest`
  - Fields: Id, requested side, current side, hour angle, inside flip limits, inside tracking allowance, result (`Flip`,
    `NoChange`, `Refused`) and refusal reason
- **Flip finished or stopped**
  - Name: `SideOfPierResult` (Warning if not completed)
  - Fields: Id, side before and after, seconds taken, how it ended (completed, aborted, limit action, fault)
- **Sync**
  - Name: `SyncSide`
  - Fields: Side before, side kept, size of the sync on each axis
- **Side changed, from the axes**
  - Name: `SideOfPierChanged`
  - Fields: Old and new side, Dec axis angle, during a slew or not, slew id
- **DestinationSideOfPier did not match**
  - Name: `GotoSideMismatch` (Warning)
  - Fields: Id, the question’s id, predicted side and reason, side the GoTo ended on and reason. Written only for a GoTo
    that names a question
- **Approaching the meridian limit**
  - Name: `MeridianHeadroom`
  - Fields: Minutes left, logged when it falls below the margin, below 5 minutes, and at the limit, with the action
    taken (Warning at the limit)

Reason codes: `OutsideLimits`, `ForcedFlip`, `AtPole`, `TargetAtPole`, `KeepCurrent`, `Normal`, `SmallMove`, `Shortest`,
`Guard`.

`GuardInactive` is logged as an extra flag when the headroom is not active (Limits On unticked or meridian action Do
nothing), and `SpiralKeepSide` when a spiral search point kept its side.

### Not in the session log

Precision-correction steps and position polls stay at Debug, so a night’s session log stays readable.

### Support snapshot and checks

- The support snapshot includes the slot’s GoTo-side settings and the last 50 decision lines.
- Tests check that every reason code produces its line, that fields parse with invariant culture under a French locale,
  that one GoTo writes one decision line, that a GoTo’s line names the question asked just before it, and that a flip’s
  request and result share an id.

## Help and tour

A user who has never heard of “pier side” should be able to pick the right option and understand what the mount does
near the meridian. Everything below is written in all five help languages (`HelpEn`, `HelpDe`, `HelpFr`, `HelpIt`,
`HelpZh`) and tour resources, in short sentences that also read well through `TourSpeech`.

### Field help on the Setup page

Each field gets a `FieldHelp` note of one or two sentences, ending with a link to the help section.

- Flip Angle East / West: How far either side of the meridian the mount may choose either side of the pier. 15° is one
  hour.
- GoTo side near the meridian: Which side a GoTo uses when it has a choice. Keep current side is the safe default; for
  imaging with automatic meridian flips, Normal side, keep for small moves usually works best. If your program flips by
  sending the GoTo again, choose Normal side.
- Keep the side for moves under: A re-centre smaller than this on the sky never changes side.
- Tracking limit margin: A GoTo avoids a side that would reach the meridian limit within this time. Set it longer than
  your imaging software’s delay after the meridian plus your longest exposure. 0 turns it off.

### Help page section: “GoTo side near the meridian”

A new subsection under Limits (`id="goto-side"`), with:

1. **The two ways to point.** A German equatorial mount can reach a target near the meridian from either side of the
   pier: counterweight down (the normal side) or counterweight up. A drawing shows both, labelled with ASCOM’s pierEast
   and pierWest and with plain words (“telescope east of the pier, looking west”).
2. **Flip angles in time.** What the east and west limits mean, with a worked example: at 15°, a target is in the choice
   zone for one hour either side of the meridian. What 0 means on each side.
3. **Each option** with one scenario: what happens when a NINA sequence starts from park 30 minutes before the meridian,
   and when it re-centres just after it.
4. **Which should I choose?** A short table: imaging with a program that flips by writing SideOfPier (NINA); imaging
   with a program that flips by sending the GoTo again (Normal side, or a west flip angle of 0 with a tracking limit);
   visual observing; mixed use; no flip angle (0/0). SGP and APT are named in a row only once it is confirmed how each
   flips.
5. **How it fits with the limits.** A timeline drawing of one target from rising to setting: choice zone, meridian, the
   imaging software’s flip, the west limit, the tracking allowance, and the meridian limit action. It shows where the
   margin sits and why a late flip still works within the tracking allowance.
6. **Troubleshooting.** Symptom, cause and fix for:
   - “My imaging software says no flip is needed” (the mount is already on the post-flip side; Shortest move or a park
     on that side).
   - “The mount flips right after a GoTo” (Keep current side from the pre-flip side).
   - “The mount stopped or parked at the meridian” (tracking limit, margin, or a flip that was too late).
   - “A flip was refused” (past the tracking limit, or asked for from the counterweight-down side outside the flip
     angle).
   - “My imaging software’s flip did nothing” (it flips by sending the GoTo again, under an option that keeps the side).
   - How to find the decision in the log, and what its fields mean.
7. **Glossary.** Pier side, pointing state, counterweight up/down, meridian flip, hour angle, flip angle, tracking
   limit.

### Tours

- **Setup page tour.** After `SetupLimits`, three steps for the new fields: `SetupGotoSide`, `SetupKeepSideMove`,
  `SetupTrackingMargin`. Each card explains the field in two or three sentences and points to the Help section. Passed
  over for fork and altazimuth mounts, where the fields are hidden.
- **New topic tour, “Meridian flips”** (`TourTopic` named `MeridianFlips`, menu text `TourTopicMeridianFlips`), across
  pages:
  1. A card with no selector showing the two-pointing-states drawing.
  2. Setup, Limits card: the flip angles east and west.
  3. Setup: GoTo side near the meridian, with the recommendation for imaging.
  4. Setup: the tracking limit and the margin.
  5. Setup: the meridian limit action (stop, park or nothing).
  6. Main tab: the flip angles dial and its countdown.
  7. Main tab: the limit headroom gauge.
  8. Actions card: Flip SoP and its thumbs-up and tick states.
  9. Notices: what a limit notice looks like (sample, as `Sample: true`).
  10. A closing card linking to the Help section.
- **Setup wizard, Limits step.** The coach card asks “Do you image with automatic meridian flips?” Yes sets Normal side,
  keep for small moves; No keeps Keep current side. It shows one sentence about what each choice means; the one for Yes
  says to choose Normal side instead if the program flips by sending the GoTo again.

### Done when

- [x] Every new field has a `FieldHelp` note, and its link opens the Help section at `#goto-side`. Looked at: the
  three fields in `SlotSetup.razor` and the question in `StepLimits.razor`; test
  `Each_new_field_has_a_note_that_links_to_the_help_at_goto_side`.
- [x] The Help section, both drawings, the tour steps and the wizard text exist in all five languages. Looked at: the
  five `Help*.razor`, each with both pictures, and the five `Strings*.resx`, each with every key of the tours, the
  wizard and the notes; tests in `HelpTests` and `LanguageTests`.
- [ ] The topic tour runs end to end on a German equatorial Simulator slot and passes over the German-only steps on an
  altazimuth slot. Tests hold the order of the ten steps, that the German-only steps are passed over on another kind
  of mount, and that a folded card is opened. Left: nobody has yet taken the whole tour in the running app. It is in
  `docs/mount-tests-to-run.md`, section 1.
- [x] Each troubleshooting entry matches a real log line or notice text. Looked at: test
  `Every_log_line_and_notice_in_the_section_on_the_GoTo_side_is_one_the_server_writes`.

## Decisions

- Default: `KeepCurrent` (decided 29 Dec 2026). `NormalKeepSmall` stays available as an option.

* Threshold defaults confirmed: 5° and 10 minutes (29 Dec 2026).

Decided 29 Dec 2026, on the review of this spec:

- Small moves are measured on the sky, not by RA-axis travel. The default stays 5°.
- The margin stays at 10 minutes, so the guard acts for every option, the default included. The summary and the release
  note say so.
- No schema-version bump: the three fields read as their defaults when a file lacks them.
- The four options stay as they are. A program that flips by sending the GoTo again needs Normal side, or a west flip
  angle of 0 with a tracking limit, and the help says so. SGP and APT are not named until it is known how each flips.
- The rest of the corrected copy is accepted as it stands, with the choices listed under Changes in this copy.

## Open questions

1. How do SGP and APT flip: by writing SideOfPier, or by sending the GoTo again? And does NINA write SideOfPier whenever
   the mount allows it? This is a fact to find, not a choice: the help table names a program only once it is known. Not
   checked.

## Changes in this copy

Corrections of fact, each checked in the code:

- Summary, Tests and release note: the default keeps today’s choice of side, but the guard and the late flip change
  behaviour for every option.
- Guard: `AxisGeometry` cannot work it out, so `PointingLayer` passes it in and the margin lives in `PointingOptions`. A
  parked mount no longer switches it off, or `DestinationSideOfPier` could differ from the GoTo after the unpark.
- Forced flip: a write to the side the mount is on does nothing anywhere, as the code has it, so the tests past the west
  limit are reworded. `CanFlipSideOfPier` is added, or the flip button would stay off where a write works.
- There is no pending forced flip in GS.Mounts: the rule and the old test 9 are gone.
- Sync: it is resolved as today, in `MountSync.cs`. The old test 8’s sync passed for another reason and could not fail;
  test 9 replaces it.
- Spiral: it refuses a flip only with its Limits box ticked, and goes through the ordinary GoTo, as drift alignment
  does. So each caller passes how the side is chosen.
- Settings: three, not two. The import leaves the slot’s values. `SettingsValidator`, `PointingOptions.cs`,
  `SlewGoal.cs`, `MountSync.cs`, `MountConnection.cs`, the panel files and docs/specs/settings.md are added to the file
  list.
- Code sample: Shortest move is tested before the pole rule, as the text says.
- Logging: lines are written by the callers, once for each event; a repeated question is not written each time; how ids
  are shared is defined; “or parked” is removed.
- Import: the cap on the tracking limit is new work. Today the item is refused.
- Simulator preset: a faster Simulator clock would not bring the meridian sooner.
- ConformU: what its tests reach, and how long eight runs take.
- `Sample: true`, and `SlewProblem` named.

Choices made in this copy, accepted on 29 Dec 2026:

- Small moves are measured on the sky.
- No schema bump.
- A slew to altitude and azimuth on a German mount makes the same choice, without the guard.
- A repeated `DestinationSideOfPier` question is written once a minute at most, and a GoTo names a question asked within
  a minute for coordinates within 1 arc minute.
- Help and options: a row for programs that flip by sending the GoTo again.
- Tests: cases 11 and 12, the table of expected sides, and the numbering that follows from them.

## Differences

2026-12-29, found while reading the code for the plan this is built from; each later departure is added here with
its date. The task numbers are those of that plan. The words a user reads are in `goto-side-words.md`; where the
wording there differs from the wording above, use the words there.

- The Mount API is a COM interface with no GoTo and no flip command. So there is no API flip to cover, and the
  preview is a new read member, `GetGotoSide` (Task 12).
- The help tests allow links only to whole sections. So the help is a section of its own, `id="goto-side"`,
  after Limits and in the contents, not a subsection under Limits (Task 18).
- A field's "?" note cannot hold a link today. `FieldHelp` gains an optional one (Task 8).
- The help section opens with "Which should I choose?", which the spec had fourth of seven parts: the owner
  asked on 2026-12-29 that users be able to pick the right option, so the answer comes first (Tasks 1 and 18).
- The help has no drawings and a drawing's words would need five copies. Each drawing is one picture with
  numbers in it, and the words are a numbered list under it (Task 18).
- Setup cards start folded, and the tour passes over a part it cannot see. The tour opens a folded card that
  holds the part it is about to show (Task 19).
- The tour's sample notice is one fixed notice. It is chosen by the step, so that a limit notice can be shown
  (Task 19).
- The wizard's coach card holds words only. The question is asked on the Limits step by two buttons, and the
  coach card points to it (Task 20).
- Nothing records who made a call. A small `Caller` names it, `Ascom|<id>`, `Api|<id>`, `Page`, `Phone`,
  `Gamepad`, `Spiral`, `Drift`, `Pec` or `MeridianTest`, for the decision line and the flip-overdue line (Task 9).
  The first of the two `Limit:` lines, which says who asked for what was moving the mount, uses the same
  names.
- The support package already holds the settings and two days of whole logs. It gains one short file with the
  settings line and the last 50 decisions (Task 11).
- The ConformU script writes to the real data folder and registers the server, so Claude cannot run it. The
  script is changed and checked as text; the owner runs it (Tasks 17 and 21).
- Drift alignment does not search for another star. With the normal side its star has the whole west limit
  ahead; where that is too little the stage says so before slewing (Task 14).
- `KeepCurrent` is the first value of the enum, so that a value never set is the default. The page lists the
  options in the spec's order.
- A rule fixed by the caller (the spiral's keep side, drift alignment's normal side) is applied without the
  guard: the spec does not say, and a guard that flipped a spiral point would defeat its rule.
- Three existing sets of limit tests bring the mount to the limit on the pre-flip side by a GoTo a few minutes
  short of it. The guard would send that GoTo to the other side, so their helpers turn the guard off (Task 6).
- GSServer's own line for a changed side, `set_IsSideOfPier`, stays for the log tools; `SideOfPierChanged` is
  written beside it (Task 10).
- The margin field is hidden for fork and altazimuth mounts with the other two, as the tour expects.
- Seen on the way, and fixed in Task 12 because the preview reads the same boxes: the GoTo dialog's tip says it
  takes `12:30:00`, but the box takes only a plain number.
- The decision line of the log ends with a field `Flags|`, which holds `SpiralKeepSide` when a spiral search point
  kept its side and is empty otherwise. `GuardInactive`, above, is written as `Guard|Inactive`.
- The GoTo dialog says first whether the counterweight will be down or up, and after it the side as the log names it:
  "Will end with the counterweight down (pierWest) — keeps the current side", and not "Will end on pierWest
  (counterweight down)", as above (Task 12).
- 2026-12-29, after a reader who knew neither the code nor this spec read the words: the field help and the help
  outline above keep their facts and lose some of their wording. "Safe default" is "the default". The re-centre that
  "never changes side" is a small GoTo that "normally" leaves the side alone, because the guard and the flip angles make
  exceptions. The flip angle, GoTo side and margin notes, the line saying where the choice applies and the wizard's
  question explain the meridian, a meridian flip and the counterweight where they use them, because each is read alone.
  A flip is told as the telescope swinging across to the other side of the mount. The help says that the default
  chooses the side as earlier versions chose it, and not that nothing changes; that the late flip needs a tracking
  limit above 0°; and how to tell which way a program flips.
- 2026-12-29, Tests: the names of the pier sides are not exchanged at 44° S, as this spec said. The normal side has the
  same name in both hemispheres, and the sentence is corrected (Task 2).
- 2026-12-29: the choice is made by a new member, `AxisGeometry.Decide`, which returns the reason with the target.
  `GermanTarget`, named above, is now `GermanDecision`. `SlewTarget` keeps its form and always uses the Keep current
  side rule (Task 2). How a caller wants the side chosen is a `GotoSideChoice`, and not the plan's `SideChoice`: drift
  alignment already has a type of that name, and a file using both would not build (Task 3).
- 2026-12-29: the plan tested that Shortest move skips the rule for the pole by a GoTo from home to 20 minutes east,
  ending counterweight-up. From home, with the RA axis at 90°, the normal side is always the nearer one (85° against
  95° there). The test starts at the pole with the RA axis at 30° (150° in the south). No rule or table row changed
  (Task 2).
- 2026-12-29: a slew to altitude and azimuth on a German mount now keeps the side first chosen through its corrections,
  as a slew to coordinates always did. Before, a flip that ended within about half a degree of the pole could be undone
  by its own correction: the mount turned back to the side it had left, and the flip was reported as done (Task 3).
- 2026-12-29: Tests has the mount standing at 26° west where the limit action stopped it. With the west limit at 15°
  and the tracking limit at 10° it is stopped just past 25°, and the test asks there (Task 5).
- 2026-12-29: the late flip is made with tracking off as well, and tracking stays off. The spec does not say; the
  allowance hangs on the settings, not on the mount tracking at that moment. The watch over the limits does not get in
  the way of the flip: it leaves a mount to its slew while one is under way, and nothing there had to change (Task 5).
- 2026-12-29: what works once the limit has stopped a mount with the counterweight up was tried on the simulator, with
  a tracking limit of 10° and of 0°. "Find home", tracking on, then the GoTo ends with the counterweight down. A GoTo
  with tracking off is refused. With only tracking switched on, the second look at the limits stops the mount again, in
  less than a second, and the GoTo is refused; only a program that sends it before then is served (Task 5).
- 2026-12-29: with the meridian action Park, "Unpark" and then the GoTo end with the counterweight down: "Find home" is
  not needed, as the park has already taken the mount from the limit. "Unpark" switches tracking on unless the mount is
  set not to track after an unpark; then tracking must be switched on first, or the GoTo is refused (Task 5).
- 2026-12-29: until Task 8 the Setup page does not show the three settings, so its save carries them as they are saved.
  With every limits box emptied no limits are saved, as before, unless a GoTo side or its small move has been chosen:
  that is kept, with the defaults of the rest. The wizard keeps the three of a slot whose driver was taken away, where
  the other limits start at the wizard's defaults (Task 6).
- 2026-12-29: limits copied from another mount bring its three values with them (Task 6), and the preview and the log of
  such a copy name them, as mount-import.md says they should. The rows were added in Task 8, in English as every other
  row there is. A mount file from before this version has none of the three and brings the defaults, which the preview
  shows (Task 8).
- 2026-12-29: the validator also refuses an unknown GoTo side near the meridian, with "The GoTo side near the meridian
  cannot be used", as it refuses the unknown values of the limit actions beside it. The plan did not list the check
  (Task 6).
- 2026-12-29: The margin's field is labelled "Keep clear of the meridian limit by (min)", and not "Tracking limit
  margin", which readers took for "Meridian tracking limit"; the setting keeps its name, `TrackingLimitMarginMinutes`.
  The notes of "Meridian tracking limit" and "At the meridian limit" are written anew, to say which limit they mean. The
  help's first list gains lines for a user who does not know how the program flips and for one whose mount nothing
  flips, and says what a wrong choice costs (Tasks 1 and 8).
- 2026-12-29: the line saying where the choice applies is put together by the page and not by its view model, which
  holds no words of the interface. A value of the three that the page shows as it was loaded, or does not show, is saved
  as it is in the settings at that moment, so a page left open does not put back what was chosen elsewhere (Task 8).
- 2026-12-29: the plan's message "The tracking limit margin must be 0 to 60 minutes" is replaced by "The time to keep
  clear of the meridian limit must be 0 to 60 minutes", because the field is labelled "Keep clear of the meridian limit
  by (min)" (Task 8).
- 2026-12-29: the sentence under the option Normal side, keep for small moves names the move that is set, and not always
  5°. While both flip angles are 0, the line saying where the choice applies says instead that the setting has no effect
  (Task 8).
- 2026-12-29: on a page opened while the mount had no limits saved, a save now changes only the limits that were changed
  on the page: the lowest altitude and the flip angles saved elsewhere since then stay, as the GoTo side does (Task 8).
  The other way round, where limits were saved when the page was opened and have been cleared elsewhere since, the save
  does not bring the old ones back: those not changed on the page are the defaults.
- 2026-12-29: while both flip angles are 0, a small move that cannot be used does not stop the save, because its box is
  greyed: the saved move stays. A side, or a move that can be used, changed before the angles were set to 0 is saved
  (Task 8).
- 2026-12-29: a GoTo's line is written from the choice the slew itself made as it set out, and not from the check that
  accepted it, as the plan had it. The choice is made anew each time, by the clock and from where the mount is, so near
  the margin of the limit, or when a GoTo replaces one still under way, the two can differ. A GoTo that fails before the
  axes are sent has the line of the last choice made for it; a GoTo or flip that is refused has none (Task 9).
- 2026-12-29: in the lines on the side of the pier, right ascension, declination and hour angle are those of the
  mount's own (topocentric) system, as in `SkyGoTo`, so that they agree with each other whatever equinox a client uses.
  The client's own figures are in the entry of its call. `Mount`, `Normal` and `Other` are mount angles (Task 9).
- 2026-12-29: `AheadNormal` and `AheadOther` count the tracking allowance that is in force, as the limit gauge does,
  also where the choice had no guard. `Guard` is `Inactive` where limits are off or nothing is done at the meridian,
  whoever asked; otherwise it is `Off` for a choice made without the guard. For other mounts than German ones it is
  `Off`, and the minutes and the distance on the sky are empty (Task 9).
- 2026-12-29: the same question is one by the same caller, within 1 arc minute. The last 32 questions are remembered, so
  a program that asks of more targets than that in turn has each written each time. The question a GoTo names may be
  another caller's, and a slew to altitude and azimuth names none. A question by the server itself with a rule of its
  own, as the spiral's look ahead, is not written (Task 9).
- 2026-12-29: `GotoSideMismatch` is written only for a GoTo that got there: one stopped or failed on its way has not
  ended on a side. Nor is it written for one that ended within a slew's precision of the pole, where the side read from
  the axes turns on a hair. The lines are made in a class of their own, `GotoSideLog`, which the plan did not list
  (Task 9).
- 2026-12-29: a `DestinationSideOfPier` question about a target that a fork mount cannot reach writes no line: there is
  no side to tell of, and the answer is unknown (Task 9).
- 2026-12-29: in the lines on the side of the pier an altazimuth mount's sides are written `pierUnknown`, as
  `DestinationSideOfPier` answers for it (Task 9).
- 2026-12-29: `GotoSideSettings` holds the option and the rest under short labels, whether limits are on as well, and
  the selected park position by its name and side, not its angles. A park position with no saved name, and a meridian
  limit with none chosen, is written `Default`. The line is of the settings in use: a change made during a slew is
  written when the slew has ended and the change is taken up. It is written again only when something in it has
  changed (Task 10).
- 2026-12-29: a write of `SideOfPier` that is refused because the mount is parked or parking has its
  `SideOfPierRequest` too. Its side and hour angle are of the last look at the mount, and empty if there was none. A
  write that names no side, or to a mount that cannot be flipped by command, has no line (Task 10).
- 2026-12-29: a flip stopped on its way is not kept to ask the mount where it is, as that would hold the stop up: the
  side after it, in `SideOfPierResult`, is that of the last poll. `aborted` is also a flip that another command took the
  place of, and `fault` one that missed its target or was ended by a failure from outside, as of the link (Task 10).
- 2026-12-29: `SyncSide` gives the size of a sync from where the mount was as it arrived, with its sign and the shorter
  way round. A ReSync is not a sync, and shows in `ReSyncAxes` and, if the side changes, in `SideOfPierChanged`
  (Task 10).
- 2026-12-29: `SideOfPierChanged` is not written for the first look at a mount, which is no change, nor for an
  altazimuth mount, which has no side. A park and a move of an axis have `Slewing|True` and no slew id (Task 10).
- 2026-12-29: `MeridianHeadroom` is written as each stage is passed by a mount tracking by itself. Past two stages at
  once, only the nearer to the limit is written. A stage is written again once the mount has been half a minute above
  it, so that a small correction does not repeat it, and after a GoTo or a flip that ends within it, however near.
  With the margin at 0 there is no `Margin` stage. `Limit` is written when the western limit stops the mount, beside
  the limit's own two lines, and not for a mount stopped in the settle time of a slew, which has only those two.
  `Action` is `StopTracking` or `Park`: with nothing done at the limit there is no line (Task 10).
- The support package's `GotoSide.txt` is gathered from the packaged session logs only: the monitor and live logs
  may hold the same line a second time. With the session log switched off nothing new is
  gathered: the file holds only what was written while it was on, and is left out if there is none (Task 11).
- 2026-12-29: the GoTo dialog's line is put together by a part of the page, `GoToSideLine.razor`, and not by the view
  model as `GoToSideLine`, because the view model holds no words of the interface: it gives the preview, by
  `PreviewGoTo`. The line is worked out away from the page's own thread and from the last position read, so that typing
  never waits for the mount. It follows each key typed, and the mount and its settings while the dialog is open. For a
  GoTo that would be refused it says why. The phone's GoTo has no such line (Task 12).
- 2026-12-29: `PreviewSlew` takes a third, optional value, a position already measured, for the dialog. Without it the
  mount is asked where it is, as for a slew. The Mount API asks it (Task 12).
- 2026-12-29: the coordinate bar has no reader of typed coordinates, as the plan thought. The boxes are read by
  `CoordinateText.TryParseNumber`, taken out of the reader of the Sites page. They no longer take a number written with
  an exponent. The phone's boxes and a sync are read in the same way (Task 12).
- 2026-12-29: `GetGotoSide` has the number 22 but stands last in `IMountApi`, as programs built before find the
  members by their place (Task 12).
- 2026-12-29: where the GoTo would end on the other side from where the mount stands, the dialog's line says so before the
  reason: "the mount will turn over (a meridian flip)". `SlewPreview` holds it as `TurnsOver`, worked out from the same
  position as the rest. It is not said from home or within 1° of the pole, nor of a target at the pole, where the mount
  has no side. The words follow the side, not the size of the move: near the pole star a GoTo that changes side can be
  a small move and is still called turning over, and a large swing that keeps the side is not.
  `GetGotoSide` does not give it: a program compares with `SideOfPier`. While the refusal of a pressed Slew is shown the
  line is not; a change in a box takes the refusal away and brings the line back (Task 12).
- 2026-12-30: for a mount that is not German equatorial `GetGotoSide` gives an empty `Reason` and `Guarded` false, as no
  choice between sides was made: `OutsideLimits`, which the preview holds, would read as a refusal. While the computer
  sleeps or the server ends, the dialog and `GetGotoSide` give the reason a slew would then be refused with. A call of
  `GetGotoSide` is not in the session log, as a program may ask as often as it likes (Task 12).
- 2026-12-30: the notice that no flip has been asked for keeps the minutes it began with. Brought up to date it would be
  raised again each minute, and listed again for a user who has read it. The time it was raised stands beside it.
  Minutes are rounded to the nearest whole one. The line `FlipOverdue` has them to four decimals (Task 13).
- 2026-12-30: `PointingLayer` has a second read beside `FlipOverdueMinutes`: `FlipStaysOverdue`, whether what was once
  told of is still so. By the minutes alone, every sync, move by command and GoTo that keeps the side would end the
  notice and raise it again. So it lasts through those, until the mount is half a minute above the margin, as the
  stages of `MeridianHeadroom` do. A flip, or a GoTo to the other side, ends it as it sets out; if that is stopped
  with the mount still inside the margin and the counterweight still up, it is raised again, and the line is written
  again. Once the counterweight has swung below level, a flip that is stopped raises nothing. It does not begin with
  no minutes left, where the limit's own notice follows (Task 13).
- 2026-12-30: `LastMover` is who asked for the last GoTo, flip or sync since the mount was connected, and is empty if
  there has been none. A park, a search for home and a move of an axis are not counted (Task 13).
- 2026-12-30: a write of `SideOfPier` that is refused, or that names the side the mount is on, does not count as asking
  for a flip: the notice stands, or begins, all the same (Task 13).
- 2026-12-30: the phone's cooldown goes by the notice's key, as for its neighbours. A second warning within it, as after
  a flip stopped with the counterweight still up, can come late, or not before the limit (Task 13).
- 2026-12-30: the phone is told that the notice has cleared only if the mount is still tracking then: it has turned
  over, or the limits or the margin were changed. A mount that was stopped, by a limit or otherwise, parked or
  disconnected is not out of danger by that, and nothing is sent (Task 13).
- 2026-12-30: the time a drift stage needs is counted as PHD2's time limit for settling, once, and the measurement
  time. The tries a stage makes again when PHD2 does not settle are not counted, nor are the slew and a measurement
  made again after a knob is turned. They are the exception, or cannot be known, and counting them would refuse stages
  that would have fitted. A stage that does not fit ends before PHD2 is connected to, or, for a fresh star later in a
  stage, before the mount is slewed (Task 14).
- 2026-12-30: a drift stage is seldom refused for this. The azimuth star is taken on the meridian and the altitude star
  low in the east or west. The normal side has more tracking ahead than the west limit alone, as said above: on the
  meridian or just past it some thirteen hours, and hours still for a star low in the west; from the east it has the
  hours to the meridian too. Only a star that comes out just short of the meridian, as one given in J2000 coordinates
  can, has little more than the west limit and the tracking limit ahead (Task 14).
- 2026-12-30: the PEC card says and offers all of it in the question a start button asks: the minutes, and as a third
  answer "Counterweight down first", beside starting anyway and Cancel. The answer is there only with the counterweight
  up: with it down the mount is on the normal side already. It starts no capture; the user presses Start again when the
  mount has stopped. `MeridianReading` holds whether the counterweight is up. While the mount is slewing neither is
  said. The question stays as it was asked until it is answered: a line added as the time runs short would move its
  buttons, and could bring the third answer under a press meant for Start capture (Task 14).
- 2026-12-30: the parks of the Simulator's meridian test have the counterweight a little below level, and not up as the
  plan's notes for Task 16 had it. North of the equator the right ascension axis is at 5.75° on the west side of the
  pier and at 174.25° on the east, and the other way about in the south; the counterweight is up below 0° and above
  180°. The words of the test say "almost level", as the user sees it (Task 16).
- 2026-12-30: the meridian test is offered only for a German mount whose saved driver, and whose connected one, is the
  Simulator. It is refused, with nothing done, where the test park is below the mount's lowest altitude and the limits
  would stop the tracking there at once: that is the park on the east side of the pier, nearer the equator than a
  latitude of about 40° with the lowest altitude at 0° (Task 16).
- 2026-12-30: the marker line `MeridianTest` gives its target as the decision lines do, in the mount's own (topocentric)
  system, so that it can be matched to the line of the GoTo that follows. The GoTo dialog is filled in the coordinates
  the mount is set to. That GoTo is the user's own, and its caller is `Page`; `MeridianTest` is the caller of what the
  test itself does. The test saves no park position but, as every ReSync, where the worm's count begins (Task 16).
- 2026-12-30: the note of a capped tracking limit ends "it is imported as 15°", and not "15° was imported" as the
  plan had it: it is read before Apply, and also when the Limits group is not ticked (Task 15).
- 2026-12-30: the scripted ConformU runs give ConformU its default set of tests, in which the extended
  side-of-pier read and write tests are off (the Conform settings the script writes do not turn them on,
  and they could not be tried where the task was built); so no run tracks through the meridian, and the
  runs show that nothing is broken (Task 17).
- 2026-12-30: the card on what happens at the meridian limit says that “At the meridian limit” counts only while
  “Limits On” is ticked: with it unticked nothing is done there, whatever is chosen (Task 19).
- 2026-12-30: the card on the limit headroom dial says “on the Gauges card” and not “also on the Gauges card”: for a
  fork or altazimuth mount the card before it is passed over (Task 19).
- 2026-12-30: the last card of the meridian tour gives all four answers, in the order of the other two cards on the
  choice, so that a user who reads only that card can choose. It had left out a program that flips in the usual way
  and one that sends the same GoTo again (Task 19).
- 2026-12-30: the note behind the “?” of the margin has the rule as the help has it: the wait, the exposure and the
  margin together must be less than the time to the meridian limit. It says what a margin of 0 turns off (Task 19).
- 2026-12-30: the tour opens a folded card for a part inside it. A step about a card itself lights its heading, folded
  or not, as before: otherwise the Setup and Settings tours would leave every card open (Task 19).
- 2026-12-30: the meridian tour’s step on the flip angles lights the first of their two fields, and not the whole
  “Limits” card, so that a folded card is opened for it. Its step on the flip button is passed over on a fork or
  altazimuth mount, whose button has another name. Its card on the margin gives the whole rule, with the sum (Task 19).
- 2026-12-30: the meridian tour is about a German equatorial mount, and its first card says so. On a fork or altazimuth
  mount its steps on the settings, the flip angles dial and the flip button are passed over, and four cards are left:
  the picture, the headroom dial, the notice and where to read more (Task 19).
- 2026-12-30: the wizard asks “Does an imaging program do meridian flips for you?” and says in brackets what a flip
  is, for a newcomer who does not know the word (Task 20).
- 2026-12-30: the wizard also runs over a mount that has settings, so its two buttons show what is set. With “Normal
  side” or “Shortest move”, chosen on the Setup page, neither answer is marked, and the option stays
  until one of them is pressed. The summary names the option for a German mount (Task 20).
- 2026-12-30: the sentence for Yes names the mount’s own small move and not 5°, as the Setup page’s does (Task 20).
- 2026-12-30: the wizard’s guide card is longer by three sentences, and in a low window its buttons fell below the
  edge. It is now never higher than the window and scrolls, as the tours’ cards do (Task 20).
- 2026-12-30: with neither answer marked, a sentence under the wizard’s buttons names the option that is set and says
  that it stays unless Yes or No is pressed. Without it, a user whose program sends the same GoTo again could press Yes
  only because the question looked unanswered, and lose the option the program needs (Task 20).
- 2026-12-30: the help section has parts that the outline above does not name: how to stop the mount, a check that the
  telescope clears the pier, how to find out how a program flips, how to flip the mount yourself, what to do when the
  mount has stopped or parked at the limit, and a try-out on the Simulator. Readers who knew neither the code nor this
  spec needed them to choose safely (Task 18).
- 2026-12-30: the help does not give a west flip angle of 0 with a tracking limit as a remedy, as the outline has it,
  and "Which should I choose?" is a list, not a table (Task 18).
- 2026-12-30: a margin of 0 turns off the notice that no flip has been asked for as well as the guard, as both count
  the same minutes (Task 13).
- 2026-12-30: the ConformU runs for each option are a switch of their own, `-ConformSides`, and not part of
  `-Conform`, because they take over three hours. A run fails on any ConformU error, and on an issue that names
  `SideOfPier` or `DestinationSideOfPier`, and not only where the two disagree. The folder of each run is emptied as
  it starts (Task 17).
- 2026-12-30: the names of the options are shorter in German, French and Italian than a word for word translation, so
  that the list fits a phone (Task 8).
- 2026-12-30: the minutes in the notice that no flip has been asked for are rounded up, and not to the nearest whole one
  as said above: a notice that began with under half a minute left read "0 min" (final review).
- 2026-12-30: whether the mount would refuse a drift star is asked with the normal side too, as its slew and its minutes
  to the limit are, and not with the mount's setting. The answer is the same for every mount there is (final review).
- 2026-12-30: the two boxes of the phone's GoTo open the full keyboard. They asked for a number pad, which on many
  phones has no colon and on some no minus sign, so `12:30:00` and `-23:30:00` could not be typed (final review).
