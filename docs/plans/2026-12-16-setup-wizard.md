# Setup Wizard Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A five-step wizard, started from Overview, that collects a slot's driver, connection, site, park position and limits, and saves them.

**Architecture:** A pure draft (`WizardDraft`) holds a whole `SlotSettings` plus the wizard's own answers; `ApplyTo(latest)` merges it into the saved slot at Finish. One view model drives one Razor page with a component per step. The mount is never opened.

**Tech Stack:** .NET 10, Blazor Server, CommunityToolkit.Mvvm, xUnit + Shouldly, resx localization (en, de-DE, fr-FR, it-IT, zh-CN).

**Spec:** `docs/specs/setup-wizard.md`. Read it and "Differences from the spec" below; where they disagree, this plan wins.

## Differences from the spec

Found by checking the spec against the code.

1. **Home pictures.** Draw what `DefaultPositions.Home` does: German equatorial counterweights down at the pole; fork looking toward the equator, 5° up; alt-az level, pointing **north in both hemispheres**. `HomePosition` is not written unless the slot already has one.
2. **`Park.AtPark` is cleared at Finish**, so the next connection takes the mount to be at home, not at an old park position.
3. **Setting up a configured slot again** starts from its saved settings and keeps everything the wizard does not show. Guide rates are still set to 0.5× sidereal. A change of driver resets `DriverSettings`; a change of driver or alignment drops park positions, `HomePosition`, `AxisTravel` and the limit park names, whose angles no longer mean the same.
4. **The slot must be disconnected**, whoever connected it (ASCOM client or the mount page), at the start and at Finish.
5. **GSServer import** fills the draft's whole slot. The summary lists the sections imported beyond the wizard's own.
6. **Axis travel** defaults are by alignment (fork: 115, -90, 90; else the geometry's), not by 3D model. Untouched, nothing is written.
7. **Ports** show name, VID/PID and serial number. There is no adapter product name in `SerialPortChoice`, and none is added.
8. **Shared code:** only the connection entry is moved out of `SlotSetupViewModel`. The wizard's park and limit fields are too few to share.

## Global Constraints

- The wizard opens no port and sends the mount nothing: no connection test, search or motion.
- Entry only from the **Setup wizard** button on Overview; never opens by itself; no button on slot cards or Slot Setup.
- Five steps, fixed order, "Step N of 5". Route `/mount/{Slot:int}/wizard?step=N`.
- Nothing is written to slot settings before Finish. No new settings format.
- Every new string has a key starting `Wizard` in all five resx files. Help entry per step in all five help pages. Fields reuse the `Tip*` keys.
- Full keyboard use, visible focus, step changes announced (`aria-live`).
- Match the existing GPL file header and XML doc comments (a missing `<param>` fails the build).
- The running app holds build outputs: build and test in a fresh copy under the scratchpad (copy `git ls-files -co --exclude-standard`), then run `dotnet test tests/GS.Mounts.LocalServer.Tests --filter FullyQualifiedName~Wizard`.
- Do not commit or push unless the owner asks. Where a task ends, stop with the change in the working tree.
- Record any departure from this plan in this file.

## Review Focus

1. An application connects to the slot while the wizard is open → Finish refuses with a message, the draft is kept. (Task 3)
2. The chosen port belongs to another slot → said at step 1, not first at Finish. (Task 4)
3. Coordinates typed with a decimal comma or as d° m′ s″ → stored as the right decimal degrees. (Task 5)
4. A draft file that is damaged or from another version → ignored, the wizard starts fresh. (Task 2)
5. Alignment changed on a slot with park positions → old positions are not carried into the new mount type. (Task 1)

## File Structure

| File | Holds |
| --- | --- |
| `src/GS.Mounts.Abstractions/Ui/IWizardDrafts.cs` | `WizardDraft`, `IWizardDrafts` |
| `src/GS.Mounts.WebUI/ViewModels/Wizard/WizardRules.cs` | defaults, merge, warnings, problem → step |
| `src/GS.Mounts.WebUI/ViewModels/Wizard/SetupWizardViewModel.cs` | steps, Next/Back/Finish/Cancel |
| `src/GS.Mounts.WebUI/ViewModels/Wizard/LimitPoses.cs` | where the axes stand at each limit |
| `src/GS.Mounts.WebUI/ViewModels/ConnectionEntry.cs` | port and network boxes, shared with Slot Setup |
| `src/GS.Mounts.WebUI/Pages/Wizard/SetupWizard.razor`, `Step{Connection,Site,Home,Limits,Summary}.razor` | the page |
| `src/GS.Mounts.LocalServer/Web/WizardDrafts.cs` | draft files |
| `tests/GS.Mounts.LocalServer.Tests/Wizard{Rules,Drafts,ViewModel,Page}Tests.cs` | tests |

---

### Task 1: The draft and its rules

**Files:** Create `IWizardDrafts.cs`, `WizardRules.cs`, `WizardRulesTests.cs`.

**Interfaces — Produces:**

```csharp
public sealed record WizardDraft(int Slot, int Step, DateTime SavedUtc, SlotSettings Settings)
{
    public bool HomeConfirmed { get; init; }
    public bool ObstacleNearby { get; init; }
    public bool LimitsOffAccepted { get; init; }
    public IReadOnlyList<ImportGroup> Imported { get; init; } = [];
}
public static class WizardRules
{
    public const double GuideRate = 0.002089;                       // degrees a second
    public static WizardDraft Start(int slot, SlotSettings saved, DateTime nowUtc);
    public static SlotSettings ApplyTo(WizardDraft draft, SlotSettings latest, double latitude);  // the chosen site's, for a fork's home
    public static AlignmentMode ModeOf(SlotSettings slot);         // DriverSettings["mountType"], else GermanPolar
    public static double? SuggestedLongitude(double longitude, TimeSpan utcOffset);
    public static int StepOf(string problemField);                  // 1..4
}
```

`Start` for an unconfigured slot: `DisplayName` "GS Mount N"; `Limits` (0, 15, 15); `LimitActions` defaults (On, Stop, `HorizonLimitsSlews` true, tracking 0); `SyncLimitDegrees` 30. For a configured slot: the saved settings, unchanged.

`ApplyTo`: the draft's `DriverId`, `DisplayName`, `DriverSettings`, `Transport`, `Site`, `Park`, `HomePosition`, `Limits`, `LimitActions`, `AxisTravel`, `SyncLimitDegrees`, `Model3D.Mount` over `latest` (other `Model3D` values stay); `GuideRates` = (GuideRate, GuideRate); `Park.AtPark` false. With `Imported` non-empty the draft's whole `Settings` is the base instead of `latest`. Apply the resets of difference 3, comparing `ModeOf(latest)` with `ModeOf(draft.Settings)`. If `Park.Positions` is empty, add `("Home", HomePosition ?? DefaultPositions.Home(geometry))`, `Name` "Home", `TrackAfterUnpark` = mode != AltAz.

`StepOf` by field prefix: `displayName|driverId|driverSettings|transport` → 1; `site` → 2; `park|homePosition` → 3; anything else → 4.

`SuggestedLongitude`: returns `-longitude` when `|longitude/15 − h| > 3` and `|−longitude/15 − h| ≤ 3`, else null.

- [ ] **Step 1: Write the failing tests**

| Test | Assertions |
| --- | --- |
| `A_new_slot_starts_with_the_wizard_defaults` | name "GS Mount 2"; `Limits == new(0, 15, 15)`; `LimitActions.On`; sync 30 |
| `Finish_sets_half_sidereal_guide_rates_and_is_not_parked` | both rates 0.002089; `Park.AtPark` false |
| `Settings_the_wizard_does_not_show_are_kept` | `latest.Optics` changed after `Start` survives `ApplyTo` |
| `A_new_alignment_drops_the_old_park_positions` | saved GermanPolar with position "Shed", mode Polar → only "Home"; `AxisTravel` null; `LimitActions.MeridianPark` null |
| `The_same_alignment_keeps_park_positions` | "Shed" kept and chosen |
| `A_west_longitude_typed_as_east_is_suggested` | (81.4, −5 h) → −81.4; (−81.4, −5 h) → null; (0.1, +1 h) → null |
| `The_result_passes_validation` | `SettingsValidator.Check` empty for Simulator and Sky-Watcher drafts with a site and port |

- [ ] **Step 2:** Run; they fail to compile.
- [ ] **Step 3:** Implement the two files.
- [ ] **Step 4:** Run; all pass.

### Task 2: Keeping drafts

**Files:** Create `LocalServer/Web/WizardDrafts.cs`, `WizardDraftsTests.cs`. Modify `LocalServer/Web/WebUiHost.cs` (`StartAsync` gains `IWizardDrafts? drafts = null`), `LocalServer/Hosting/Server.cs` (build it on `location.DataFolder`, pass it to `StartUi`).

**Interfaces — Produces:**

```csharp
public interface IWizardDrafts
{
    WizardDraft? Get(int slot);      // null if none, unreadable, for another slot, or over 7 days old
    void Save(WizardDraft draft);
    void Delete(int slot);
}
public sealed class WizardDrafts(string folder, Func<DateTime> utcNow) : IWizardDrafts
```

File `wizard-draft-N.json`, written with the settings files' JSON options.

- [ ] **Step 1: Failing tests:** `A_saved_draft_comes_back`; `A_draft_over_seven_days_old_is_not_offered` (7 d 1 min → null, 6 d → found); `A_damaged_draft_is_ignored` (file `{"slot":` → null, no throw); `Delete_removes_it`.
- [ ] **Step 2:** Run; fail.
- [ ] **Step 3:** Implement and register.
- [ ] **Step 4:** Run; pass.

### Task 3: The view model

**Files:** Create `SetupWizardViewModel.cs`, `WizardViewModelTests.cs` (with a `FakeSetup : ISlotSetup`).

**Interfaces — Consumes:** Tasks 1 and 2. **Produces:**

```csharp
public sealed class SetupWizardViewModel : ObservableObject
{
    public SetupWizardViewModel(ISlotSetup setup, IWizardDrafts drafts, ISiteManager sites, int slot, Func<DateTime> utcNow);
    public WizardDraft Draft { get; }
    public bool CanContinueDraft { get; }
    public void ContinueDraft();
    public void Change(Func<SlotSettings, SlotSettings> change);
    public void Answer(Func<WizardDraft, WizardDraft> change);
    public IReadOnlyList<string> Problems { get; }   // for the step shown
    public bool CanGoNext { get; }
    public bool Next();                              // saves the draft
    public void Back();
    public void GoTo(int step);                      // never past the furthest valid step
    public bool Finish();
    public void Cancel();                            // deletes the draft
    public string? ErrorMessage { get; }
}
```

Step validity: 1 — driver chosen, and for a driver with `UsesPort` a port or address; 2 — a site with latitude and longitude not both 0; 3 — `HomeConfirmed`; 4 — limits on, or `LimitsOffAccepted`. Each step also has no `SettingsValidator` problem mapped to it. `Finish` refuses with a message when `setup.IsConnected(slot)`; else `setup.Save(slot, latest => WizardRules.ApplyTo(...))`, then deletes the draft. A thrown refusal becomes `ErrorMessage` and keeps the draft.

- [ ] **Step 1: Failing tests:** `Next_is_locked_until_the_step_is_valid` (one case per step); `Next_saves_the_draft`; `Finish_saves_the_slot_once_and_drops_the_draft`; `Nothing_is_saved_before_Finish` (`FakeSetup.Saves == 0` after four `Next`); `Cancel_saves_nothing`; `Finish_is_refused_while_the_slot_is_connected` (message, draft kept, `Saves == 0`); `A_refused_save_keeps_the_draft`.
- [ ] **Step 2:** Run; fail.
- [ ] **Step 3:** Implement.
- [ ] **Step 4:** Run; pass.

### Task 4: The page, the Overview button and step 1

**Files:** Create `ViewModels/ConnectionEntry.cs`, `Pages/Wizard/SetupWizard.razor`, `StepConnection.razor`, `WizardPageTests.cs`. Modify `SlotSetupViewModel.cs`, `SlotSetup.razor`, `Overview.razor`, the five `Strings*.resx`.

**Interfaces — Produces:** `ConnectionEntry` with `ConnectionKind`, `SerialPort`, `Baud`, `NetworkAddress`, `NetworkPort`, `Ports` (`PortOption` list), `RefreshPorts()`, `Show(TransportSettings?)`, `Typed(TransportSettings? saved)`: the members now on `SlotSetupViewModel`, moved, which Slot Setup then uses through it. Each step component takes `[Parameter] SetupWizardViewModel View`.

Step 1 content is the spec's: slot (first empty pre-selected), name, driver, alignment (`DriverSettings.mountType`), model list, connection, Advanced baud. Model list and 3D mount: EQ6-R → Eq6rPro, HEQ5 → Heq5Pro, EQ8-R → Eq8rPro, EQM-35 → Eqm35Pro, AZ-EQ6, AZ-GTi, Star Adventurer GTi → Eq6rPro; any fork alignment → Fork. Ports: those whose adapter some slot with the same driver already saved come first. New serial default: UDP address 192.168.4.1, port 11880.

- [ ] **Step 1:** Run the existing `ConnectionSetupTests` (baseline pass), move the code to `ConnectionEntry`, run again: same pass.
- [ ] **Step 2: Failing page tests:** `Overview_has_the_wizard_button_with_no_slot_configured` (href `mount/1/wizard`; the first unconfigured slot, else 1); `Slot_setup_has_no_wizard_button`; `The_wizard_shows_step_1_of_5`; `A_port_of_another_slot_is_said_at_step_1` (message from `SettingsValidator.RequireFreeConnection` shown, Next disabled); `Every_wizard_key_is_in_all_five_files` (keys starting `Wizard` equal across the resx files).
- [ ] **Step 3:** Implement. A connected slot shows "disconnect first" and no steps. An existing draft offers "Continue where you left off"; an address with `?step=` above 1 continues it without asking, so that a refresh keeps the step.
- [ ] **Step 4:** Run; pass.

### Task 5: Step 2, the site

**Files:** Create `StepSite.razor`. Modify view model, resx, `WizardViewModelTests.cs`, `WizardPageTests.cs`.

Saved site list (name, latitude, longitude, elevation); typed site (boxes tidied with `Coordinates.Tidy`); the existing `GpsDialog`; "Use for this mount only". A typed site is created with `ISiteManager.Create` on Next and linked (`SlotSite.LinkedTo`), once only. Warnings: `SuggestedLongitude` (use `TimeZoneInfo.Local.BaseUtcOffset`); southern site; clock when `|IServerSetup.Clock().Offset| > 2 s` or the GPS fix's `|Utc − PcUtc| > 2 s`. Readback: "Name · 28.50° N, 81.40° W, 30 m".

- [ ] **Step 1: Failing tests:** `A_typed_site_is_created_once_and_linked` (Next, Back, Next → one site); `For_this_mount_only_keeps_a_custom_site`; `Nought_nought_is_refused`; `Coordinates_are_read_with_a_comma_or_in_degrees_and_minutes` (de-DE "28,5" → 28.5; "81 24 0 W" → −81.4); page: `The_site_is_read_back_in_words`.
- [ ] **Step 2:** Run; fail. **Step 3:** Implement. **Step 4:** Run; pass.

### Task 6: Step 3, home and park

**Files:** Create `StepHome.razor`, three inline SVG home pictures in it. Modify resx, `WizardPageTests.cs`.

Picture by alignment (difference 1); tick "My mount is in this position"; park choice "Park at home" or the slot's existing positions; "Track after unpark" (default on unless alt-az).

- [ ] **Step 1: Failing tests:** `The_picture_follows_the_alignment` (three cases, by the picture's `aria-label`); `Next_needs_the_tick`; `Existing_park_positions_are_offered_and_the_saved_one_chosen`.
- [ ] **Step 2:** Run; fail. **Step 3:** Implement. **Step 4:** Run; pass.

### Task 7: Step 4, limits

**Files:** Create `StepLimits.razor`. Modify resx, `WizardViewModelTests.cs`, `WizardPageTests.cs`.

The spec's table, rows shown by alignment, each with reset and Slot Setup's `FieldHelp` text. The obstacle question, when yes, suggests horizon 15° and hour angle 5° each, applied by a button. "Park" offered as an action only with a park position, and then asks which. Turning limits off needs the tick. Axis travel boxes show the defaults of difference 6 and write only when changed.

- [ ] **Step 1: Failing tests:** `Each_default_reaches_the_saved_slot` (all table values after `Finish`); `Hour_angle_rows_show_only_for_german_equatorial`; `Limits_off_needs_the_tick`; `Untouched_axis_travel_is_not_written`.
- [ ] **Step 2:** Run; fail. **Step 3:** Implement. **Step 4:** Run; pass.

### Task 8: Step 5, summary and Finish

**Files:** Create `StepSummary.razor`. Modify resx, `WizardPageTests.cs`, `WizardViewModelTests.cs`.

Every written value grouped by step with an Edit link (`GoTo`); guide rates; the imported sections when any. Finish, then: the done screen with "In NINA or PHD2, choose GS Mount N in the ASCOM Chooser", "Set the mount to its home position before connecting", links to the mount page, PHD2, guide rates, PEC, 3D model, health thresholds. Registration as Server settings does it: a `ServerSettingsViewModel`, `OpenRegistration()`, and `RegisterDialog` when `Recommended != Nothing`; its refusal message is shown. Cancel asks first.

- [ ] **Step 1: Failing tests:** `The_summary_lists_every_value_with_an_edit_link`; `Finishing_tells_what_to_choose_in_the_Chooser`; `The_whole_wizard_opens_no_connection` (a run through Finish on a `ServerHarness` with a logging link factory: no transport is created).
- [ ] **Step 2:** Run; fail. **Step 3:** Implement. **Step 4:** Run; pass.

### Task 9: The limit preview

**Files:** Create `LimitPoses.cs`. Modify `Pages/Model3DCard.razor`, `StepLimits.razor`, `WizardViewModelTests.cs`.

**Interfaces — Produces:**

```csharp
public enum LimitShown { HourAngleEast, HourAngleWest, Horizon }
public static class LimitPoses
{
    public static AxisPosition At(LimitShown limit, AlignmentMode mode, double latitude, LimitSettings limits);
}
public sealed record Model3DPreview(Model3DSettings Settings, AlignmentMode Mode, double Latitude, AxisPosition Position, PierSide Side);
// on Model3DCard: [Parameter] public Model3DPreview? Preview
```

Hour angle, axis 2 = 0: north East axis1 = −E, West = 180 + W; south East = 180 + E, West = −W. Horizon: `AxisGeometry.PrimaryFromHorizontal(new(90, minimum altitude))`. Side: `SideOfPier(MountToApp(position))`. With `Preview` set the card draws it instead of the mount and saved settings, and shows no connect button or options. Buttons above it choose the limit; editing a field selects that limit.

- [ ] **Step 1: Failing tests:** `Hour_angle_poses` (E=W=15: north −15 and 195; south 195 and −15); `The_horizon_pose_points_at_the_limit_altitude` (`ToHorizontal` altitude equals the limit, German and fork).
- [ ] **Step 2:** Run; fail. **Step 3:** Implement. **Step 4:** Run these and `Model3D*Tests`; pass.

### Task 10: Import from GSServer

**Files:** Modify `Abstractions/Ui/IGsServerImport.cs`, `Infrastructure/Import/GsServerImport.cs`, `StepConnection.razor`, resx. Test in `tests/GS.Mounts.Infrastructure.Tests` beside the existing import tests.

**Interfaces — Produces:** `(SlotSettings Settings, IReadOnlyList<ImportGroup> Groups) Fill(SlotSettings draft, ImportSource source);` Maps as `Preview`/`PreviewMount` do (by `source.Slot`), against the draft rather than the saved slot, applies every item of each group not blocked, saves nothing and creates no site (an imported place stays `SiteMode.Custom`).

- [ ] **Step 1: Failing tests:** `Fill_puts_GSServers_values_in_the_draft` (driver, park and limits present); `Fill_saves_nothing_and_makes_no_site`; `Fill_works_for_a_slot_with_no_driver`.
- [ ] **Step 2:** Run; fail. **Step 3:** Implement; step 1 lists `Find()` and `Mounts(slot)`, and sets `Imported`. **Step 4:** Run; pass, with the existing import tests.

### Task 11: Help and the whole suite

**Files:** Modify the five `Help/Help*.razor` (a section `wizard` after `setup`, one entry per step, in the contents), `HelpTests.cs` if needed.

- [ ] **Step 1:** Write the help in all five.
- [ ] **Step 2:** Run all four test projects in a fresh copy. Expected: no failures.
- [ ] **Step 3:** Start the app on support data with all mounts simulated, walk the wizard from Overview to Finish, and check the 3D preview by eye at each limit.
- [ ] **Step 4:** Tell the owner what is left to check by hand (the spec's three items).

## Departures from the plan, made while building

- `WizardDrafts` is in `Infrastructure/Settings`, where the settings JSON options are.
- `WizardDraft` also holds `ThisMountOnly`, so that it survives a refresh.
- A change of driver or alignment is done by `WizardRules.Retype` as it is made, not by `ApplyTo` at Finish.
  Going back to the saved driver and alignment brings the saved park positions, axis travel and limit actions back.
- `WizardRules.ApplyTo` takes the latitude.
- `Model3DCard` has no `Preview` parameter. The limit picture is its own component, `Pages/Wizard/LimitPreview.razor`,
  sharing `Model3DBrowser` with the card: no connect button, options or live state to switch off.
- The limit picture has buttons for which limit it shows; editing a limit also shows it.

After the final review:

- A configured slot with no limits, sync limit or park position named is given the ones the steps show (0° horizon,
  15° flip angles, 30° sync, "Home" or the first position), so that Finish saves what was on the screen.
- A draft is not offered, and Finish is refused, once the slot's settings have changed elsewhere.
- The done screen links the mount page, Setup and the help, not each of PHD2, guide rates, PEC, the 3D model and
  health thresholds on its own.
- The owner had the 3D limit pictures and their buttons removed (task 9 is not part of the wizard).
