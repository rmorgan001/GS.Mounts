# New Installation Defaults Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A first start creates a ready simulator on mount 1 and the saved site Launch Complex 39.

**Architecture:** A static `FirstStart` in the server's hosting folder, called by `ServerData.Open`. Whether it is a first start is read before the settings and sites are opened; the values are saved through the ordinary services.

**Tech Stack:** .NET 10, xUnit + Shouldly.

**Spec:** `docs/specs/new-install-defaults.md`

## Global Constraints

- Branch `new-install-defaults` from `main`; the spec and this plan are committed there.
- `Tools/Measure-TrackingAfterGoTo.ps1` is separate work: leave it out of these commits.
- Values exactly: driver `Simulator`; `mountType` `GermanPolar`; name `My-Sim`; voice on, volume 100, `Microsoft Zira Desktop`; park `Park Home` (90, 90), selected, not at park; site `Launch Complex 39`, 28.608389, -80.604333, 3 m.
- Build and test with `-c Release`: a running server locks the Debug output.

## Review Focus

- An existing installation with only one of the two files: nothing is created or overwritten.
- A damaged `settings.json`: handled as before; no defaults laid over it.
- Support data (`/simulate-all`) on an empty folder: no file is written.
- A second start after the user cleared mount 1: it stays cleared.
- A data folder that cannot be written: the server still starts.

---

### Task 1: Create the defaults at a first start

**Files:**
- Create: `src/GS.Mounts.LocalServer/Hosting/FirstStart.cs`
- Modify: `src/GS.Mounts.LocalServer/Hosting/ServerData.cs` (`Open`)
- Create: `tests/GS.Mounts.LocalServer.Tests/FirstStartTests.cs`

**Interfaces:**
- Produces: `internal static bool FirstStart.Is(string folder)` (neither file exists) and `internal static void FirstStart.Create(ISettingsService settings, ISiteManager sites)`.

- [ ] **Step 1: Write the failing tests** in `FirstStartTests`, each on its own temporary folder, opening with `ServerData.Open(new DataLocation(folder, logs, null, null), [new SimulatorDriverFactory()])`:

```csharp
[Fact]
public void A_first_start_sets_up_mount_1()
{
    using var data = Open();
    var one = data.Settings.GetSlot(1);

    (one.DriverId, one.DisplayName, one.Transport).ShouldBe(("Simulator", "My-Sim", null));
    one.DriverSettings["mountType"]!.GetValue<string>().ShouldBe("GermanPolar");
    (one.Voice, one.VoiceVolume, one.VoiceName).ShouldBe((true, 100, "Microsoft Zira Desktop"));
    (one.Park.Name, one.Park.AtPark).ShouldBe(("Park Home", false));
    one.Park.Positions.ShouldBe([new ParkPosition("Park Home", new AxisPosition(90, 90))]);
    var site = data.Sites.Sites.ShouldHaveSingleItem();
    (site.Name, site.LatitudeDeg, site.LongitudeDeg, site.ElevationM)
        .ShouldBe(("Launch Complex 39", 28.608389, -80.604333, 3));
    one.Site.ShouldBe(SlotSite.LinkedTo(site.Id));
    Enumerable.Range(2, 5).ShouldAllBe(slot => !data.Settings.GetSlot(slot).IsConfigured);
}
```

(Use `ISiteManager`'s own member for listing the sites if it is not named `Sites`.)

Further tests, by name and assertion:
- `A_second_start_leaves_the_users_changes`: open; save mount 1 with `DriverId = null`; reopen; mount 1 unconfigured, still one site.
- `A_folder_with_settings_only_is_left_alone` and `A_folder_with_sites_only_is_left_alone`: write the one file (as `DataFolderTests.Fill` does); open; mount 1 not named `My-Sim`, no `Launch Complex 39`.
- `A_damaged_settings_file_is_not_a_first_start`: write `damaged`; open; mount 1 unconfigured, no sites.
- `Simulating_every_mount_writes_nothing`: `SimulateAll` true on an empty folder; the folder has no `settings.json` or `sites.json`.
- `A_folder_that_cannot_be_written_still_opens`: make `settings.json.tmp` a directory so that saving settings fails; `Open` does not throw.

- [ ] **Step 2: Run them** — `dotnet test tests/GS.Mounts.LocalServer.Tests -c Release --filter "FullyQualifiedName~FirstStartTests"`. Expected: `A_first_start_sets_up_mount_1` and `A_second_start_leaves_the_users_changes` FAIL; the others pass.

- [ ] **Step 3: Implement.** In `ServerData.Open`, read `FirstStart.Is(folder)` before constructing the services; call `Create` after both exist and before the snapshot subscriptions, only when not `simulateAll` and neither service is read-only. `Create` makes the site first (its id is needed), then saves slot 1; a `SettingsException` ends it quietly, the services' own warnings being what the user sees.

- [ ] **Step 4: Run the same command.** Expected: all PASS.

- [ ] **Step 5: Commit** — `Set up a simulator on mount 1 at a first start` (with the spec and this plan).

### Task 2: Documents, and the whole suite

**Files:**
- Modify: `docs/specs/settings.md` (the "Missing file" line), `docs/PROGRESS.md` (a short dated entry)
- Modify: tests that assumed an empty folder opens unconfigured, if any

- [ ] **Step 1: Replace the "Missing file" line** with: `Missing file: all slots unconfigured, server defaults. A first start (neither file) then sets up mount 1: new-install-defaults.md.`

- [ ] **Step 2: Add the PROGRESS entry.**

- [ ] **Step 3: Full check** — `dotnet build -c Release` (0 warnings, 0 errors), `dotnet test -c Release --no-build` (0 failed). A test that fails only because its empty folder is now set up is given the two files it means to start from; any other failure is investigated.

- [ ] **Step 4: Try a real start** against an empty folder with `/datadir` (with the user's server closed, or on another port), and read the two files written.

- [ ] **Step 5: Commit** — `Say what a first start creates`.
