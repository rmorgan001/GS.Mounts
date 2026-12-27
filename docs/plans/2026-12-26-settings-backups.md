# Settings Backups by Version Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or
> superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Each version of GS.Mounts keeps its own set of settings, sites, PEC curves and pointing models in
`C:\ProgramData\GreenSwampMounts\BackupSettings\GSMounts-<version>\`, and starts from a set it can use whichever
version ran before it.

**Architecture:** A new `VersionFolders` class owns the BackupSettings folder (writing, numbering, choosing and
putting back sets). A new `VersionChange` class decides, before the settings are loaded, what to do when the
version in the live file is not the running one. `SnapshotService` keeps `LatestSettings` and the support package
and hands the copy to `VersionFolders` in place of the dated folders. `JsonStore` writes the version line.

**Tech Stack:** C# / .NET 10, xUnit with Shouldly, `FakeTimeProvider`, System.Text.Json nodes, Inno Setup 6.

**Spec:** `docs/specs/settings-backups.md` (approved by the owner 2026-12-26). Read it before any task.

## Differences from this plan as built (2026-12-26)

The body below is the plan as approved and is left as it was. The design's departures are in
`docs/specs/settings-backups.md`. Signatures as built are in the task reports of the build.

**How the tasks were run**

- Tasks 1 to 8 ran in order, one at a time. Task 10 and the first part of Task 13 (installer, help, tour, settings.md,
  CHANGELOG, checklist, OPEN-ITEMS) ran beside Task 8. Then Tasks 9, 11 and 12 ran side by side, and the second part
  of Task 13 (these documents). The parallel tasks worked in git worktrees and were cherry-picked onto the branch.

**Changes to interfaces and steps**

- Task 1: a number with a leading zero is not a version.
- Task 2: a file that does not exist is not created only to carry the version line. The write at a start is a full
  save. The "not written at a start" test also checks that no `.bak` appears.
- Task 3: `Write` writes nothing and returns true when nothing differs.
- Task 4: curves and models of the newest set are brought up to date file by file (`FolderMirror`, new). A live folder
  that is absent or cannot be listed removes nothing from the newest set. Links are followed in the live folders,
  except one that loops. A link inside a set is never followed when a set is written. Setting aside also covers an
  unreadable sites.json, another version's line in sites.json and a manifest with no usable number.
- Task 5: only dated folder names the program made are deleted. `Dispose` takes the gate before looking for a waiting
  save.
- Task 6: `LivePlacement` (new) replaces the live files so that a killed process can be put right.
  `bool MendLive(out string? putAside)` was added. The files are renamed into place, not put there with `File.Replace`.
  `BeginAgain` builds the folder and leaves the live files to `PutInPlace`.
- Task 7: `VersionChangeNote` was built here, not in Task 9, and `Apply` takes it:
  `Apply(folders, dataFolder, now, time, note)`. It writes what it intends before `PutInPlace` and settles it at the
  next start. Its members are `Pending`, `CannotBeRead`, `RemoveNtfyToken`, `Set`, `Clear`, `TokenRemoved`, `Intend`,
  `Confirm`, `Abandon` and `Settle`. `VersionFolders.LiveIsNewer()` was added. Filing is tried for about a second.
  A message may come with any `Kind`, as when a half-done change left something to say.
- Task 8: `ServerData` also has `Note`, the one note of the data folder. The token is removed in `StaleNtfyToken`, if
  either the result or the note says so. New `SnapshotAlert`; `SnapshotService.MadeGood` and `IsFailedCopy` were
  added, and the snapshot alert clears when both copies are up to date. An overload
  `VersionFolders.Write(version, trigger, own, out bool failed)` was added.
- Task 9: `VersionChangeAlert.Watch(alerts, note)` takes no text. `AlertService` leaves out saved, unacknowledged
  entries of this alert when it loads, so that it is listed once.
- Task 10: the kept file is `{file name}.v{n}.bak`, written through a temporary file. `SettingsException` gained an
  inner exception; `JsonStore.Patiently` became internal.
- Task 11: the test seams are per instance (`Format` and `Steps`), not static. The property is `SchemaVersion`. New
  `PointingModelFormat` tells held from damaged; a held file is left and said.
- Task 12: the test seams are per instance, `SessionServices.PecFormat` and `PecSteps`, not `PecEngine.Steps`. A new
  name is "a 2", not "a (2)". No new curve takes the name of any `.json` file that was not loaded, and no such file
  is written over or deleted.

**After the whole-branch review**

- The review was followed by three fix passes, each with a re-check, not the single pass the process allows. The
  owner's rule that every known fault is mended before the test by hand came first.
- A set put back with no `Pec` or `PointingModels` folder takes the live folder out of use (`LivePlacement`). The live
  files were filed first.
- Two kinds of earlier set are kept for good and are not counted among the five: the one made from the live files
  when a deleted folder is begun again (manifest trigger `folder-deleted`), and a version's own set that could not be
  put back (`not-put-back`). `int? VersionFolders.SetApart(version)` marks the second, also in a `.set-apart` file in
  the version's folder, so that the next write of any run files it before anything is written over.
- Curves or models that cannot be reached make the copy a failed one, and a filing that left anything out fails.
- The notice is a message on every page on the computer until it is closed, whatever the page's choices, and closing
  it acknowledges it. `VersionChangeAlert.Watch(alerts, note, said)` raises this start's text when it has one.
- The mark to remove the ntfy token is cleared when the user saves a token, and a removal is logged.
- A PEC capture or resync always ends, waits about a second for a held file, and leaves no "before resync" copy when
  it fails. An edit to a pointing model waits in the same way.

**After the owner asked for the known small faults to be fixed (2026-12-26)**

- The design listed 22 small faults left for later. Four fixers mended them side by side: the sets and the change of
  version; the settings stores, old folders and `.bak` files; the pointing models; PEC and the help. Each part was
  reviewed and re-checked. One of the 22 is mended but for a rare case, which the design still lists.
- A curve or model that cannot be read stops nothing else being kept, and a new set has what the one before had of it.
- A link in a live folder that points at, into or above `BackupSettings` is not followed.
- Bringing a set forward that failed or was stopped is finished at the next start, with the live files filed first if
  they changed. The notice says when it could not be done.
- A version's own set that was not put in place is set apart also when settings.json was missing or damaged. It is not
  kept again when nothing in it is new, and a warning at the start says when one is kept.
- The filing at a change of version waits only for a held file, and two seconds in all.
- What changes while the notice's file is held is kept in a second file. Settings put aside are told of until
  acknowledged.
- The file as it was is kept as `settings.dropped-<date>-<time>.json` when a load leaves out something the user wrote.
- The copy before an upgrade is on the disk whole first. If it cannot be made, the settings are used and not saved.
- A `.tmp-` folder of 0.1.13 goes with the old dated folders, and each `.bak` is put right after a half-done change.
- A PEC curve file removed or put back while the server runs is seen, and the help says what is done with newer files.
- No value in settings.json or sites.json can stop the start. Those that could were found on the way; none was on the
  list.
- The reviews found and mended more in the pointing-model code than the list had. Chiefly, syncs waiting for a held
  points log could be lost with nothing said: they are now written later, or are said to be lost. A rename, delete or
  undo that was stopped part way could part a model from its syncs, and a held points log of any model stopped the
  pointing model at a connect.
- What the reviews of the four parts left was mended in one last round on the whole branch: 13 points, two of them tests
  only. Among them: a set kept apart is compared with every one kept before, and its warning comes only once it is known
  to be kept; a held curve is waited for when a set is brought forward; a refused link is told in its own words; a
  damaged settings file of a newer version is left where it is.
- In the same round, syncs not yet recorded when the mount connects again are said to be lost, with how many. What is
  still so is in the design's list.
- That round was re-checked: no serious finding, four small ones. The ordinary path, from 0.1.13 through both installers
  and a deleted folder, was walked again and left no mark behind.
- A further round took what was left on the design's list and in the re-check. What could be mended was, such as copies
  kept at each failed try, sets lost for a damaged manifest, and syncs lost unsaid while the model was starting.
- What is on the list now is limits, and the design's section is called "Known limits".
- The further round was re-checked: no serious finding, with a kill tried at each of 58 steps of bringing a set forward,
  and the ordinary path the same line for line. Two small mends followed: the warning of a damaged newer backup says how
  to save changes again, and is one alert; and a damaged newer copy from before an upgrade no longer stops saving.
- The check of those two found the new advice untrue in one case, with a backup of a newer version in use. That was
  mended and checked again.

## Global Constraints

- Work on a local branch `settings-backups`. Push nothing, open no pull request, tag nothing: the owner's hold on
  CI stands until they ask for a version.
- Tests use folders of their own (`TempDirectory`) and a clock they control. Never read, write or list
  `%ProgramData%\GreenSwampMounts`. Never open a serial port or start the server program. Nothing on the network.
- No fixed sleep followed by a check, no tight upper limit on real time (CLAUDE.md). Waits poll for about 30 s.
- Each new or changed test is seen to fail with the behaviour it covers broken, before it is seen to pass.
- Plain English in code comments, test names (sentences with underscores), commit messages and documents. Lines
  of 120 characters at most in code and new markdown. Each file keeps its own line endings and BOM; new files in
  a folder of CRLF files are CRLF.
- Folder name: `GSMounts-` then the version (`GSMounts-0.1.14`, `GSMounts-0.1.14-dev`). Earlier sets: `Earlier\<n>`,
  the number alone, no padding. Five earlier sets kept. A folder's first set is number 1.
- The version line is `"appVersion"` at the top level of settings.json and sites.json. `schemaVersion` does not
  move for it.
- A Debug build is `<three parts>-dev`, newer than the release of the same parts and older than the next.
- Commit with `git -c core.safecrlf=false commit`. Never commit `.claude/`.
- CHANGELOG.md gets only what a user would notice.

## Review Focus

Inputs the spec implies and a user will meet. Each has its test in the task named.

- A folder someone copied or renamed in BackupSettings (`GSMounts-0.1.14 - Copy`, `gsmounts-0.1.14`, `0.1.14`):
  ignored unless the name is exactly `GSMounts-` and a version, whatever its case. Task 1.
- A version line that is not a version (`"v0.1.14"`, `"0.1.14.0"`, `""`, a number): counts as none, and the live
  file is then never replaced. Tasks 1 and 7.
- A set's file held open by another program (antivirus, a backup) while it is put in place: the live files are
  left exactly as they were, and the start goes on with them. Task 6.
- A points file being added to while the set is copied: the copy is taken without stopping the writer, and a
  torn last line in the copy is no error. Task 4.
- A set with no sites.json, or a live folder with no Pec or PointingModels folder: nothing is deleted for the
  lack of it. Tasks 4 and 6.

## Departure from the design

- The alert is not sent to the phone at all. The spec says "once, when first raised", but an alert reaches the
  phone only if its key is in `AlertGroups`, and what was sent is remembered in memory only, so "once" would need
  a second mechanism. `settings.file` is not sent either. Task 13 corrects the spec's sentence.

## File map

- Create `src/GS.Mounts.Infrastructure/Support/BuildVersion.cs`: a version and its folder name.
- Create `src/GS.Mounts.Infrastructure/Support/SetContents.cs`: what differs between two sets (moved out of
  `SnapshotService`), and the manifest.
- Create `src/GS.Mounts.Infrastructure/Support/VersionFolders.cs`: the BackupSettings folder.
- Create `src/GS.Mounts.Infrastructure/Support/VersionChange.cs`: the decision at a change of version.
- Create `src/GS.Mounts.Infrastructure/Support/VersionChangeNote.cs`: what is still to be said, kept in a file.
- Create `src/GS.Mounts.Infrastructure/Support/FormatSteps.cs`: a file's format number and the steps to a newer.
- Create `src/GS.Mounts.LocalServer/Hosting/VersionChangeAlert.cs`: raises the note until it is acknowledged.
- Modify `JsonStore.cs`, `SettingsService.cs`, `SiteManager.cs`, `SnapshotService.cs`, `ServerData.cs`,
  `Server.cs`, `AlertCatalog.cs`, `PointingModelLibrary.cs`, `PointingModelStorage.cs`, `PointingModelService.cs`,
  `PecModel.cs`, `PecEngine.cs`, `installer/GreenSwampMountsSetup.iss`, the five `Help*.razor`, the five
  `Strings*.resx`.
- Tests: new `BuildVersionTests`, `VersionFoldersTests`, `VersionChangeTests`, `VersionChangeNoteTests`,
  `FormatStepsTests` in `tests/GS.Mounts.Infrastructure.Tests`; new `VersionChangeAtStartTests`,
  `VersionChangeAlertTests`, `PecFormatTests` in `tests/GS.Mounts.LocalServer.Tests`; changed
  `SnapshotAndBackupTests`, `PointingModelLibraryTests`, `PointingModelStorageTests`, `InstallerTests`,
  `AlertCatalogTests`.

---

### Task 1: A version and its folder name

**Files:**
- Create: `src/GS.Mounts.Infrastructure/Support/BuildVersion.cs`
- Test: `tests/GS.Mounts.Infrastructure.Tests/BuildVersionTests.cs`

**Interfaces:**
- Produces:
  `public readonly record struct BuildVersion(int Major, int Minor, int Patch, bool Development = false)
  : IComparable<BuildVersion>`, with
  `static bool TryParse(string? text, out BuildVersion version)`,
  `static bool TryFromFolderName(string? name, out BuildVersion version)`,
  `static BuildVersion Of(Version? assembly, bool debugBuild)`,
  `string FolderName { get; }`, `override string ToString()`, and the comparison operators.

- [ ] **Step 1: Write the failing tests**

```csharp
[Theory]
[InlineData("0.1.14", 0, 1, 14, false)]
[InlineData("0.1.14-dev", 0, 1, 14, true)]
[InlineData("12.0.3", 12, 0, 3, false)]
public void A_version_is_read_from_its_text(string text, int major, int minor, int patch, bool dev)
{
    BuildVersion.TryParse(text, out var version).ShouldBeTrue();
    version.ShouldBe(new BuildVersion(major, minor, patch, dev));
    version.ToString().ShouldBe(text);
}

[Theory]
[InlineData(null)] [InlineData("")] [InlineData("v0.1.14")] [InlineData("0.1.14.0")] [InlineData("0.1")]
[InlineData("0.1.14-DEV ")] [InlineData("0.1.14-beta")] [InlineData("0.-1.14")] [InlineData("0.1.x")]
public void Text_that_is_not_a_version_is_none(string? text) =>
    BuildVersion.TryParse(text, out _).ShouldBeFalse();

[Fact]
public void Versions_are_ordered_by_their_numbers_and_a_development_build_follows_its_release()
{
    string[] ordered = ["0.1.9", "0.1.10", "0.1.14", "0.1.14-dev", "0.1.15", "0.2.0", "1.0.0"];
    var versions = ordered.Select(t => { BuildVersion.TryParse(t, out var v).ShouldBeTrue(); return v; }).ToList();
    versions.OrderByDescending(v => v).Reverse().ShouldBe(versions);
}

[Theory]
[InlineData("GSMounts-0.1.14", "0.1.14")]
[InlineData("gsmounts-0.1.14-dev", "0.1.14-dev")]
public void A_folder_is_named_for_its_version(string folder, string version) { /* TryFromFolderName, FolderName */ }

[Theory]
[InlineData("GSMounts-0.1.14 - Copy")] [InlineData("0.1.14")] [InlineData("GSMounts-")] [InlineData("GSMounts0.1.14")]
public void A_folder_named_otherwise_is_no_version_s(string folder) =>
    BuildVersion.TryFromFolderName(folder, out _).ShouldBeFalse();

[Fact]
public void A_debug_build_is_the_development_version_of_its_number() =>
    BuildVersion.Of(new Version(0, 1, 14, 0), debugBuild: true).ToString().ShouldBe("0.1.14-dev");
```

- [ ] **Step 2: Run them and see them fail**

Run: `dotnet test tests/GS.Mounts.Infrastructure.Tests --filter "FullyQualifiedName~BuildVersionTests"`
Expected: does not build, `BuildVersion` is not defined.

- [ ] **Step 3: Write `BuildVersion`**

`TryParse` accepts exactly three non-negative whole numbers joined by dots, with an optional `-dev` in lower
case and nothing else. `TryFromFolderName` ignores the case of the `GSMounts-` prefix only. `FolderName` always
writes `GSMounts-`. `Of(null, ...)` is `0.0.0`.

- [ ] **Step 4: Run them and see them pass**

- [ ] **Step 5: Commit** `git add` the two files; message "A version of GS.Mounts and the folder it is named by".

---

### Task 2: The version line in settings.json and sites.json

**Files:**
- Modify: `src/GS.Mounts.Infrastructure/Settings/JsonStore.cs` (constructor, `Write`, `Load`)
- Modify: `src/GS.Mounts.Infrastructure/Settings/SettingsService.cs`, `src/GS.Mounts.Infrastructure/Sites/SiteManager.cs`
- Test: `tests/GS.Mounts.Infrastructure.Tests/SnapshotAndBackupTests.cs` (the settings backup tests are there)

**Interfaces:**
- Produces: a last optional parameter `string? appVersion = null` on the `JsonStore<T>` constructor, on both
  constructors of `SettingsService` and on both of `SiteManager`. Null writes no line and changes nothing, so
  every existing caller and test is unaffected.

- [ ] **Step 1: Write the failing tests**

```csharp
[Fact]
public void A_save_writes_the_running_version_beside_the_format_number()
{
    using var settings = new SettingsService(_data.Path, appVersion: "0.1.14");
    settings.UpdateServer(settings.Server with { KestrelPort = 5051 });
    Json(_data.Path, "settings.json")["appVersion"]!.GetValue<string>().ShouldBe("0.1.14");
    Json(_data.Path, "settings.json")["schemaVersion"]!.GetValue<int>().ShouldBe(SettingsService.CurrentVersion);
}

[Fact]
public void A_file_that_carries_another_version_carries_this_one_after_a_start()   // and one with no line
[Fact]
public void A_file_that_already_carries_this_version_is_not_written_at_a_start()   // last write time unchanged
[Fact]
public void A_file_in_a_newer_format_keeps_the_version_line_it_has()               // read-only: not written
[Fact]
public void With_no_version_given_no_line_is_written()
[Fact]
public void The_sites_file_carries_the_line_too()
```

- [ ] **Step 2: Run them and see them fail** (`--filter "FullyQualifiedName~SnapshotAndBackupTests"`).

- [ ] **Step 3: Write it**

In `JsonStore.Write`, after `file["schemaVersion"] = _version;`, set `file["appVersion"]` when a version was
given. In `Load`, after a file of the current or an older format has been adopted and the store is not
memory-only or read-only, save once if the file's line is not the given version (the existing `TrySave` path;
`KeepBeforeUpgrade` is not called for this alone).

- [ ] **Step 4: Run them and the whole Infrastructure test project, and see them pass.**

- [ ] **Step 5: Commit** "Settings and sites files say which version wrote them".

---

### Task 3: Writing a version's set

**Files:**
- Create: `src/GS.Mounts.Infrastructure/Support/SetContents.cs`, `src/GS.Mounts.Infrastructure/Support/VersionFolders.cs`
- Modify: `src/GS.Mounts.Infrastructure/Support/SnapshotService.cs` (its `Altered`, `Bookkeeping`,
  `WithoutBookkeeping`, `Strip`, `Quieten` and the manifest of `Fill` move to `SetContents`; behaviour unchanged)
- Test: `tests/GS.Mounts.Infrastructure.Tests/VersionFoldersTests.cs`

**Interfaces:**
- Produces, in `SetContents` (internal static):
  `enum Altered { Nothing, Bookkeeping, Settings }`,
  `Altered Compare(JsonObject? now, JsonObject? before)` (ignores `appVersion`),
  `void Strip(JsonNode? node)`,
  `JsonObject Manifest(SnapshotEnvironment environment, TimeProvider time, string trigger, JsonObject? settings,
  JsonObject? sites, string appVersion, int? sequence)`.
- Produces, in `VersionFolders`:
  `public sealed class VersionFolders(string dataFolder, SnapshotEnvironment environment, int settingsSchema,
  int sitesSchema, Action<bool, string> log, TimeProvider? time = null)`,
  `public const string Name = "BackupSettings"; public const int KeptEarlier = 5;`
  `public string Root { get; }`, `public string FolderOf(BuildVersion version)`,
  `public bool Write(BuildVersion version, string trigger, bool own = true)` (true when a set was written or
  brought up to date; never throws),
  `public int? NewestNumber(BuildVersion version)`,
  `public bool WasWritten(BuildVersion version)` (the folder's name is in `BackupSettings\written.txt`).

- [ ] **Step 1: Write the failing tests** (a `Live(...)` helper writes settings.json and sites.json into the
  test's data folder; `Set(version)` reads the newest set back)

```csharp
[Fact]
public void The_first_set_of_a_version_is_number_one_and_is_complete()
{
    Live("""{ "schemaVersion": 3, "server": { "lanEnabled": true, "accessCodeHash": "HASH",
              "phoneAlerts": { "on": true, "ntfy": { "topic": "my-topic" } } }, "slots": [] }""");
    Folders().Write(V("0.1.14"), "startup").ShouldBeTrue();

    var folder = Path.Combine(_data.Path, "BackupSettings", "GSMounts-0.1.14");
    Json(folder, "manifest.json")["sequence"]!.GetValue<int>().ShouldBe(1);
    Json(folder, "manifest.json")["appVersion"]!.GetValue<string>().ShouldBe("0.1.14");
    var server = Json(folder, "settings.json")["server"]!;
    server["accessCodeHash"]!.GetValue<string>().ShouldBe("HASH");                 // nothing cleared
    server["phoneAlerts"]!["ntfy"]!["topic"]!.GetValue<string>().ShouldBe("my-topic");
    Json(folder, "settings.json")["appVersion"]!.GetValue<string>().ShouldBe("0.1.14");
    File.ReadAllLines(Path.Combine(_data.Path, "BackupSettings", "written.txt")).ShouldContain("GSMounts-0.1.14");
}

[Fact]
public void A_changed_setting_moves_the_set_before_it_to_Earlier_under_its_number()
// write, change kestrelPort, write: Earlier\1 holds the old port, newest is sequence 2

[Fact]
public void The_same_settings_written_again_keep_their_number()

[Theory] [InlineData("atPark")] [InlineData("lineage")] [InlineData("stepOffset")] [InlineData("lineagesEnded")]
public void The_server_s_own_notes_bring_the_newest_set_up_to_date_in_place(string what)
// number unchanged, no Earlier folder, the newest set holds the new note

[Fact]
public void Five_earlier_sets_are_kept_and_numbers_are_never_used_again()
// eight changed writes: Earlier holds exactly 3,4,5,6,7; newest is 8; one more change gives 4..8 and newest 9

[Fact]
public void A_set_is_stamped_with_its_folder_s_version_whatever_the_live_file_says()
// live appVersion "0.1.13-dev", Write(V("0.1.14")): the set's settings.json and sites.json say "0.1.14"

[Fact]
public void A_live_file_that_cannot_be_read_writes_nothing_and_is_logged()
```

- [ ] **Step 2: Run them and see them fail** (`--filter "FullyQualifiedName~VersionFoldersTests"`).

- [ ] **Step 3: Move the shared pieces into `SetContents`** and have `SnapshotService` call them. Run
  `SnapshotAndBackupTests`: all pass unchanged.

- [ ] **Step 4: Write `VersionFolders.Write`**

The set is built in `.tmp-<guid>` inside the version folder and only then swapped in, so a failure leaves the
newest set as it was. The number comes from the newest set's manifest. `written.txt` gains the folder's name
when its first set is written. Everything is under one lock; every failure is caught, logged through `log(true,
...)` and returns false.

- [ ] **Step 5: Run them and see them pass.**

- [ ] **Step 6: Commit** "Sets of settings kept by version, numbered, five earlier ones kept".

---

### Task 4: Curves and models in a set, and the sets that are not written

**Files:**
- Modify: `src/GS.Mounts.Infrastructure/Support/VersionFolders.cs`
- Test: `tests/GS.Mounts.Infrastructure.Tests/VersionFoldersTests.cs`

**Interfaces:**
- Consumes: Task 3.
- Produces: no new members. `Write` now also mirrors the live `Pec` and `PointingModels` folders into the set.

- [ ] **Step 1: Write the failing tests**

```csharp
[Fact] public void A_set_holds_the_curves_and_models_as_they_are()
// Pec\Mount1Logs\a.json, PointingModels\Mount1\m.json, m.points.jsonl, frame.json, deleted\x\old.json all copied

[Fact] public void A_new_curve_or_new_points_bring_the_newest_set_up_to_date_and_keep_its_number()

[Fact] public void An_earlier_set_keeps_the_curves_and_models_it_had()
// curve a; write; change a setting and replace curve a's text; write: Earlier\1\Pec\...\a.json has the old text

[Fact] public void Files_being_written_are_left_out()             // x.json.tmp and .write-123 are not copied

[Fact] public void A_points_file_open_for_adding_to_is_still_copied()
// the test holds it open with FileShare.ReadWrite and FileAccess.Write while Write runs

[Fact] public void A_curve_removed_from_the_live_folder_is_removed_from_the_newest_set()

[Fact] public void With_no_curves_or_models_folder_the_set_has_none_and_nothing_fails()

[Fact] public void A_newest_set_that_cannot_be_read_is_set_aside_and_a_new_one_follows_it()
// newest settings.json overwritten with "{ not json": after Write, Earlier\1 holds the damaged file, newest is 2

[Fact] public void A_newest_set_with_another_version_s_line_is_set_aside_in_the_same_way()

[Fact] public void With_no_number_to_go_by_the_next_follows_the_highest_in_Earlier()
// manifest.json deleted, Earlier holds 4 and 6: the damaged set becomes 7 and the new one 8

[Fact] public void Nothing_is_written_while_the_live_file_is_in_a_format_this_build_cannot_save()
// live schemaVersion 4 with settingsSchema 3: Write is false and no folder is made

[Fact] public void A_folder_deleted_while_the_server_runs_is_not_made_again()
// write; delete GSMounts-0.1.14; change a setting; Write is false and the folder is still gone

[Fact] public void Filing_to_another_version_does_not_judge_its_set()
// newest set of 0.1.15 has schemaVersion 4; Write(V("0.1.15"), "version-change", own: false) with the same
// content keeps number 1 and makes no Earlier folder; with other content it moves to Earlier as any set does
```

- [ ] **Step 2: Run them and see them fail.**

- [ ] **Step 3: Write it**

Mirror by copying a file when its length or last write time differs, opening the source with
`FileShare.ReadWrite | FileShare.Delete`, and deleting from the set what the live folder no longer has. A
changed curve or model alone never moves the number. `own: false` skips the two "not written" rules and the
other-version's-line test, and still sets aside a set that cannot be read at all.

- [ ] **Step 4: Run them and see them pass.**

- [ ] **Step 5: Commit** "Curves and models are kept in each version's set".

---

### Task 5: The copies are made by version, and the dated folders go

**Files:**
- Modify: `src/GS.Mounts.Infrastructure/Support/SnapshotService.cs`
- Test: `tests/GS.Mounts.Infrastructure.Tests/SnapshotAndBackupTests.cs`

**Interfaces:**
- Consumes: `VersionFolders.Write`.
- Produces: two last optional constructor parameters on `SnapshotService`:
  `VersionFolders? versions = null, BuildVersion? version = null`, and the properties
  `public VersionFolders? Versions { get; }`, `public BuildVersion? Version { get; }`.
  `Take(trigger)` now returns the `LatestSettings` folder, or null if it failed. `Kept` and `Snapshots` are removed.

- [ ] **Step 1: Change and add tests**

Rewrite the tests that look for dated folders (`Taken()` and its users, lines 77 to 360) to look in the
version folder; delete `The_last_twenty_are_kept_and_other_folders_are_left`,
`Copies_kept_under_the_earlier_folder_name_are_moved_to_the_new_one` and `Two_in_one_second_are_both_kept`, whose
subject is gone. Add:

```csharp
[Theory] [InlineData("startup")] [InlineData("save")] [InlineData("migration")] [InlineData("shutdown")]
[InlineData("support")]
public void Whenever_Latest_is_written_the_version_s_set_is_written_too(string trigger)

[Fact] public void Latest_is_still_cleared_and_the_version_s_set_is_not()

[Fact] public void A_save_of_the_server_s_own_notes_reaches_the_version_s_set()

[Fact] public void The_old_dated_folders_are_deleted_once_a_set_is_written_and_other_things_are_left()
// BackupSettings\2026-12-25_193243_startup and Snapshots\2026-11-01_101010_save go; BackupSettings\mine.txt stays,
// and so does the folder that holds it; an empty BackupSettings folder is removed

[Fact] public void The_old_dated_folders_are_deleted_again_at_a_later_take()

[Fact] public void The_old_dated_folders_stay_if_no_set_could_be_written()

[Fact] public void A_package_is_as_before_and_holds_no_curves_or_models()
```

- [ ] **Step 2: Run and see the new ones fail.**

- [ ] **Step 3: Write it**

`Take` fills a temporary folder with the cleared copy, replaces `LatestSettings` from it and calls
`versions.Write(version, trigger)`. `NothingToGoBackFrom` calls it too, with "save". After a write that returns
true, folders named `yyyy-MM-dd_HHmmss_*` in `<root>\BackupSettings` and `<root>\Snapshots` are deleted and each
of the two folders is removed if empty.

- [ ] **Step 4: Run the whole Infrastructure test project and see it pass.**

- [ ] **Step 5: Commit** "Copies of the settings are kept by version; the dated folders are removed".

---

### Task 6: Choosing a set and putting it in place

**Files:**
- Modify: `src/GS.Mounts.Infrastructure/Support/VersionFolders.cs`
- Test: `tests/GS.Mounts.Infrastructure.Tests/VersionFoldersTests.cs`

**Interfaces:**
- Produces:
  `public sealed record KeptSet(BuildVersion Version, string Folder, int Number, DateTimeOffset SavedUtc)`,
  `public KeptSet? Usable(BuildVersion version, out string? why)` (null with the reason when there is a folder
  whose set cannot be used; null with no reason when there is no folder),
  `public KeptSet? Nearest(BuildVersion now)` (highest version below now with a usable set, else lowest above),
  `public bool PutInPlace(KeptSet set)` (false, with the live files exactly as they were, if anything fails),
  `public string? BeginAgain(BuildVersion version, KeptSet from)` (the live files become `Earlier\1` of a fresh
  folder for `version` and `from` becomes its newest set, number 2; returns the `Earlier\1` path, or null),
  `public void Forget(BuildVersion version)` (takes the name out of written.txt).

- [ ] **Step 1: Write the failing tests**

```csharp
[Fact] public void A_set_can_be_used_when_it_reads_carries_its_folder_s_version_and_is_no_newer_in_format()
[Theory]
[InlineData("{ not json", "cannot be read")]
[InlineData("""{ "schemaVersion": 3, "appVersion": "0.1.15", "server": {}, "slots": [] }""", "0.1.15")]
[InlineData("""{ "schemaVersion": 4, "appVersion": "0.1.14", "server": {}, "slots": [] }""", "format")]
public void A_set_that_cannot_be_used_says_why(string settings, string said)
[Fact] public void A_sites_file_in_a_newer_format_makes_the_set_unusable()
[Fact] public void A_set_with_no_sites_file_can_be_used()

[Fact] public void The_nearest_set_is_the_highest_version_below()          // 0.1.12, 0.1.13-dev, 0.1.15 -> for 0.1.14
[Fact] public void With_none_below_the_nearest_is_the_lowest_above()       // 0.1.15, 0.1.16 -> 0.1.15 for 0.1.14
[Fact] public void A_folder_whose_set_cannot_be_used_is_passed_over()
[Fact] public void A_folder_named_otherwise_is_passed_over()               // "GSMounts-0.1.13 - Copy"

[Fact] public void A_set_put_in_place_replaces_the_settings_sites_curves_and_models()
[Fact] public void A_file_the_set_does_not_hold_is_left_as_it_is()          // set without sites.json or Pec
[Fact] public void A_set_that_cannot_be_put_in_place_leaves_everything_as_it_was()
// the test holds the live settings.json open with FileShare.None: PutInPlace is false, and settings.json,
// sites.json, Pec and PointingModels hold what they held

[Fact] public void Beginning_again_keeps_what_was_live_as_set_one_and_the_set_brought_forward_as_two()
```

- [ ] **Step 2: Run them and see them fail.**

- [ ] **Step 3: Write it**

`PutInPlace` copies the set's two folders beside the live ones under temporary names first, then replaces
settings.json and sites.json with `File.Replace` keeping `.bak`, then swaps the folders by renaming; any failure
undoes the steps already taken. The held-file retry of `JsonStore.Patiently` (ten tries, 100 ms apart) is
followed for the two files.

- [ ] **Step 4: Run them and see them pass.**

- [ ] **Step 5: Commit** "A kept set can be chosen and put back in place whole".

---

### Task 7: What is done at a change of version

**Files:**
- Create: `src/GS.Mounts.Infrastructure/Support/VersionChange.cs`
- Test: `tests/GS.Mounts.Infrastructure.Tests/VersionChangeTests.cs`

**Interfaces:**
- Consumes: `VersionFolders` (Tasks 3, 4, 6), `BuildVersion`.
- Produces:
  `public enum VersionChangeKind { Nothing, KeptLive, PutBack, BroughtForward, ReadOnly }`,
  `public sealed record VersionChangeResult(VersionChangeKind Kind, string? Message = null,
  bool NtfyServerChanged = false, IReadOnlyList<string>? Warnings = null)` with `static readonly Nothing`,
  `public static VersionChangeResult VersionChange.Apply(VersionFolders folders, string dataFolder,
  BuildVersion now, TimeProvider? time = null)`. It never throws.

- [ ] **Step 1: Write the failing tests** (each builds the folders by running `Write` for the versions named)

```csharp
[Fact] public void The_same_version_does_nothing()
[Fact] public void A_live_file_with_no_version_line_is_kept_and_not_filed()         // 0.1.13 then 0.1.14
[Fact] public void A_live_file_with_no_version_line_is_kept_even_when_this_version_has_a_folder()
[Fact] public void A_version_new_to_the_computer_files_what_is_there_and_carries_on_with_it()
// 0.1.14 then 0.1.15: GSMounts-0.1.14 holds the live settings, live is unchanged, Kind is KeptLive, no message

[Fact]
public void A_version_that_has_run_before_gets_its_own_set_back_whichever_way_it_came()
{
    // 0.1.14 saves port 5050; 0.1.15 carries on and saves port 5051; 0.1.14 starts again
    var result = VersionChange.Apply(Folders(), _data.Path, V("0.1.14"), _time);

    result.Kind.ShouldBe(VersionChangeKind.PutBack);
    Live()["server"]!["kestrelPort"]!.GetValue<int>().ShouldBe(5050);
    Set("0.1.15")["server"]!["kestrelPort"]!.GetValue<int>().ShouldBe(5051);       // filed first
    result.Message.ShouldBe("The settings of GS.Mounts 0.1.14, last saved 28 November 2026 10:00, were put back. "
        + "The settings 0.1.15 had are in BackupSettings\\GSMounts-0.1.15. "
        + "Check where each mount stands before moving it.");
}

[Fact] public void Going_up_again_gives_the_higher_version_its_own_set()            // ... then 0.1.15 again: 5051
[Fact] public void A_development_build_and_its_release_each_have_their_own()        // 0.1.14, 0.1.14-dev, 0.1.14
[Fact] public void The_curves_and_models_go_and_come_with_the_settings()
[Fact] public void If_what_is_there_cannot_be_filed_nothing_is_replaced()
// GSMounts-0.1.15 is a file, not a folder: Kind is KeptLive, a warning says so, live is unchanged

[Fact] public void A_newer_format_with_no_folder_of_its_own_takes_the_nearest_set_below()
[Fact] public void A_newer_format_with_none_below_takes_the_lowest_above_that_it_can_use()
[Fact] public void A_newer_format_with_no_set_it_can_use_is_left_to_be_read_and_not_written()   // ReadOnly
[Fact] public void A_newer_format_is_never_carried_on_with_as_this_version_s_own()
[Fact] public void An_own_folder_whose_set_cannot_be_used_is_said_and_treated_as_not_there()

[Fact] public void A_folder_the_user_deleted_brings_the_version_below_s_set_forward()
// 0.1.14, 0.1.15, delete GSMounts-0.1.15, 0.1.15 starts: live is 0.1.14's; GSMounts-0.1.15\Earlier\1 holds what
// was live; newest is number 2; the message ends "...are in BackupSettings\GSMounts-0.1.15\Earlier\1. Check ..."
[Fact] public void A_folder_the_user_deleted_with_no_other_version_s_keeps_the_live_files_and_begins_again()
[Fact] public void A_folder_that_never_could_be_written_is_not_taken_for_a_deleted_one()
// no written.txt entry for now: Kind is Nothing and live is unchanged
[Fact] public void With_written_txt_gone_nothing_is_taken_for_deleted()

[Theory]
[InlineData("https://ntfy.sh", "https://ntfy.sh", false)]
[InlineData("https://ntfy.sh", "HTTPS://NTFY.SH", false)]
[InlineData("https://ntfy.sh", "https://other.example", true)]
public void A_set_put_back_says_whether_the_ntfy_server_is_another(string was, string put, bool changed)
[Fact] public void If_the_ntfy_server_cannot_be_told_it_counts_as_another()

[Theory] [InlineData("v0.1.15")] [InlineData("0.1.15.0")] [InlineData("")]
public void A_version_line_that_is_not_a_version_counts_as_none(string line)

[Fact] public void A_live_settings_file_that_is_missing_or_damaged_is_left_to_the_loader()   // Kind Nothing
```

- [ ] **Step 2: Run them and see them fail** (`--filter "FullyQualifiedName~VersionChangeTests"`).

- [ ] **Step 3: Write `VersionChange.Apply`** in the spec's order: the same version (with the deleted folder
  case, told by `WasWritten` and the folder not being there); otherwise file with
  `Write(was, "version-change", own: false)`, then the first of own folder, newer format, otherwise. The date in
  the message is the set's `SavedUtc` in local time, formatted `d MMMM yyyy HH:mm` with the invariant culture.
  The path in the message is relative to the data folder. When the deleted folder has no other version's set,
  call `Forget(now)` so the next write begins the folder again.

- [ ] **Step 4: Run them and see them pass.**

- [ ] **Step 5: Commit** "At a change of version each version starts from a set it can use".

---

### Task 8: The server does it when it starts

**Files:**
- Modify: `src/GS.Mounts.LocalServer/Hosting/ServerData.cs` (`Open`), `src/GS.Mounts.LocalServer/Hosting/Server.cs`
  (lines 220 to 226 and after line 376)
- Test: `tests/GS.Mounts.LocalServer.Tests/VersionChangeAtStartTests.cs`

**Interfaces:**
- Consumes: `SnapshotService.Versions`, `SnapshotService.Version`, `VersionChange.Apply`, the `appVersion`
  parameters of Task 2.
- Produces: `public VersionChangeResult Change { get; }` on `ServerData` (`Nothing` when no copies are taken).

- [ ] **Step 1: Write the failing tests** (they call `ServerData.Open` twice over one temporary data folder,
  with a `SnapshotService` made for the version named, as `DataFolderTests` makes one)

```csharp
[Fact] public void A_start_stamps_the_files_and_writes_the_version_s_set()
[Fact] public void A_second_version_carries_the_first_one_s_settings_on()
[Fact] public void Going_back_puts_the_first_version_s_settings_in_place_before_they_are_loaded()
// data.Settings.Server.KestrelPort is the first version's, and data.Change.Kind is PutBack
[Fact] public void A_mount_parked_in_the_set_put_back_is_still_taken_to_be_parked()
[Fact] public void With_the_data_folder_given_on_the_command_line_nothing_is_put_back_or_stamped()
[Fact] public void With_every_mount_simulated_nothing_is_put_back_or_written()
[Fact] public void A_first_start_with_no_files_is_still_a_first_start()   // mount 1 set up, set number 1 written
```

- [ ] **Step 2: Run them and see them fail.**

- [ ] **Step 3: Write it**

In `Open`, when `taking` has both `Versions` and `Version`, call `VersionChange.Apply` before `SettingsService`
is made and pass `Version.ToString()` as `appVersion` to it and to `SiteManager`. In `Server.Run`, make the
`VersionFolders` and pass it and `BuildVersion.Of(typeof(Server).Assembly.GetName().Version, debug)` to
`SnapshotService`, where `debug` is a new `#if DEBUG` constant (not `DeveloperBuild`, which is also true under a
debugger). Add the result's warnings to `early` so they reach the log. After `secrets` is made, remove the saved
token if `data.Change.NtfyServerChanged`: `secrets.Set(SecretNames.NtfyToken, null)`.

- [ ] **Step 4: Run them, `DataFolderTests` and `FirstStartTests`, and see them pass.**

- [ ] **Step 5: Commit** "The server puts a version's own settings in place when it starts".

---

### Task 9: The alert that stays until it is acknowledged

**Files:**
- Create: `src/GS.Mounts.Infrastructure/Support/VersionChangeNote.cs`,
  `src/GS.Mounts.LocalServer/Hosting/VersionChangeAlert.cs`
- Modify: `src/GS.Mounts.Abstractions/Monitoring/AlertCatalog.cs`, `src/GS.Mounts.LocalServer/Hosting/Server.cs`
- Test: `tests/GS.Mounts.Infrastructure.Tests/VersionChangeNoteTests.cs`,
  `tests/GS.Mounts.LocalServer.Tests/VersionChangeAlertTests.cs`, `AlertCatalogTests.cs`

**Interfaces:**
- Produces:
  `public sealed class VersionChangeNote(string? dataFolder)` over `version-change.json`, with
  `string? Pending { get; }`, `void Set(string message)`, `void Clear()`; a null folder holds nothing and writes
  nothing; a file that cannot be read is no note.
  `AlertCatalog.SettingsVersionChange => "settings.version.changed"` with the definition
  `new("settings.version.changed", AlertSeverity.Warning, Condition, None)`. No entry in `AlertGroups`.
  `public static void VersionChangeAlert.Watch(IAlertService alerts, VersionChangeNote note, string? fresh)`.

- [ ] **Step 1: Write the failing tests**

```csharp
// VersionChangeNoteTests
[Fact] public void What_is_to_be_said_is_kept_until_it_is_cleared()          // a second object over the folder reads it
[Fact] public void A_second_note_replaces_the_first()
[Fact] public void A_file_that_cannot_be_read_is_no_note_and_can_be_written_over()

// VersionChangeAlertTests (AlertService with a FakeTimeProvider and a file, as NoticeFileTests makes one)
[Fact] public void A_change_of_version_raises_one_warning_with_what_was_done()
[Fact] public void Not_acknowledged_it_is_raised_again_at_the_next_start()
// a new AlertService and a new note over the same folder, Watch with fresh: null: one open alert of the key
[Fact] public void Acknowledged_it_is_not_raised_at_the_next_start()
[Fact] public void Acknowledged_with_all_the_others_it_is_not_raised_at_the_next_start()   // AcknowledgeAll
[Fact] public void A_second_change_before_it_is_acknowledged_says_the_second()
[Fact] public void It_has_no_group_and_so_is_never_sent_to_a_phone()       // AlertGroups.Of(key) is null
```

- [ ] **Step 2: Run them and see them fail.**

- [ ] **Step 3: Write it**

`Watch` sets the note when `fresh` is given; if a note is pending it raises the alert (category "Settings") and
listens to `alerts.Changed`; when the alert it raised is found acknowledged in `All()`, it clears the note and
resolves the key. An alert that is no longer in `All()` is not taken as acknowledged. In `Server.Run`, call it
after `data.RaiseLoadWarnings(alerts)` with `data.Change.Message`, with the note made over
`location.SimulateAll || location.Overridden ? null : location.DataFolder`.

- [ ] **Step 4: Run them, `AlertCatalogTests` and `NoticeFileTests`, and see them pass.**

- [ ] **Step 5: Commit** "A change of version is said until it is acknowledged".

---

### Task 10: A file's format number and the steps to a newer one

**Files:**
- Create: `src/GS.Mounts.Infrastructure/Support/FormatSteps.cs`
- Test: `tests/GS.Mounts.Infrastructure.Tests/FormatStepsTests.cs`

**Interfaces:**
- Produces:
  `public enum FormatOf { Missing, Unreadable, Older, Current, Newer }`,
  `public static FormatOf FormatSteps.Of(string path, string property, int current, out int found)` (a file with
  no such property is format 1),
  `public static void FormatSteps.BringUpToDate(string path, string property, int current,
  IReadOnlyList<ISettingsMigration> steps)`: keeps the file as `{name}.v{n}.bak`, runs the steps one at a time,
  writes the result through a temporary file. Throws `SettingsException` and leaves the file untouched if a step
  is missing or fails.

- [ ] **Step 1: Write the failing tests**

```csharp
[Theory]
[InlineData("""{ "schemaVersion": 1 }""", FormatOf.Current, 1)]
[InlineData("""{ }""", FormatOf.Current, 1)]
[InlineData("""{ "schemaVersion": 2, "shape": ["changed"] }""", FormatOf.Newer, 2)]
[InlineData("""{ not json""", FormatOf.Unreadable, 0)]
public void A_file_s_format_is_told_without_reading_the_rest(string text, FormatOf expected, int found)

[Fact] public void A_file_that_is_not_there_is_missing()
[Fact] public void An_older_file_is_brought_up_to_date_and_the_file_from_before_is_kept()
// current 3, steps 1->2 and 2->3 each add a property: the file has both and schemaVersion 3; x.v1.bak is the old text
[Fact] public void A_step_that_fails_leaves_the_file_as_it_was()
[Fact] public void A_missing_step_leaves_the_file_as_it_was()
```

- [ ] **Step 2: Run them and see them fail. Step 3: write it** (reuse `Migration.Run` from `JsonStore.cs`).
  **Step 4: see them pass. Step 5: commit** "A file's format number, and the place for steps to a newer one".

---

### Task 11: A pointing model or frame in a newer format is left alone

**Files:**
- Modify: `src/GS.Mounts.Infrastructure/PointingModel/PointingModelLibrary.cs` (`Read`, `Entries`, `Import`),
  `PointingModelStorage.cs` (`LoadFrame`, `SaveFrame`), `PointingModelService.cs` (near line 1120, and `Load`)
- Test: `tests/GS.Mounts.Infrastructure.Tests/PointingModelLibraryTests.cs`, `PointingModelStorageTests.cs`,
  `PointingModelServiceConnectTests.cs`

**Interfaces:**
- Consumes: `FormatSteps`.
- Produces: `internal const int PointingModelLibrary.CurrentFormat = 1;`
  `internal static IReadOnlyList<ISettingsMigration> PointingModelLibrary.Steps { get; set; } = [];` (a test
  seam; empty in the product), the same pair on `PointingModelStorage` for frame.json, and
  `public bool PointingModelStorage.FrameIsNewer { get; }`.

- [ ] **Step 1: Change and add tests**

Change `A_frame_file_that_is_not_a_valid_frame_is_moved_aside_and_nothing_loads` to use a frame of format 1
with an empty `FrameId` (it used format 7, which is now a newer file). Add:

```csharp
// PointingModelLibraryTests
[Fact] public void A_model_file_in_a_newer_format_is_left_where_it_is_and_said()
// List(problems): the file's bytes and last write time are unchanged, there is no corrupt folder, it is not in the
// list, and problems holds "The pointing model file Model 1a.json was written by a newer version of GS.Mounts
// and is left as it is"
[Fact] public void A_newer_model_file_is_not_replaced_from_its_older_backup()
[Fact] public void A_new_model_does_not_take_the_name_of_a_newer_file()
[Fact] public void A_damaged_model_file_is_still_moved_to_corrupt()
[Fact] public void An_older_model_file_is_brought_up_to_date_when_there_is_a_step()   // Steps and format 2 seamed

// PointingModelStorageTests
[Fact] public void A_frame_file_in_a_newer_format_is_left_where_it_is_and_nothing_is_saved_over_it()
// LoadFrame is null with a problem naming a newer version; FrameIsNewer; SaveFrame returns false; bytes unchanged

// PointingModelServiceConnectTests
[Fact] public void With_a_frame_file_in_a_newer_format_the_mount_connects_without_the_model()
```

- [ ] **Step 2: Run and see the new ones fail.**

- [ ] **Step 3: Write it**

`Entries` asks `FormatSteps.Of(path, "schemaVersion", CurrentFormat, ...)` before `Read`: `Newer` adds the
problem and goes to the next file; `Older` calls `BringUpToDate` then reads. `Import` keeps its own refusal.
`LoadFrame` does the same for frame.json and its .bak, setting `FrameIsNewer`; `SaveFrame` returns false while
it is set. In `PointingModelService`'s connect, a newer frame throws the `IOException` that a folder still
being written throws ("The pointing frame was written by a newer version of GS.Mounts and is left as it is"),
so the mount connects without the model. `Load` also sends the newer-file problems through `StorageWarning`, so
that `MountConnection` raises `slot{n}.pointingmodel.files`.

- [ ] **Step 4: Run every `PointingModel*` test class in both test projects and see them pass.**

- [ ] **Step 5: Commit** "A pointing model written by a newer version is left alone and said".

---

### Task 12: PEC curve files carry a format number

**Files:**
- Modify: `src/GS.Mounts.Core/Pec/PecModel.cs`, `src/GS.Mounts.LocalServer/Sessions/PecEngine.cs` (`Load`,
  `Unique`, `Rename`, `Import`), `src/GS.Mounts.Abstractions/Monitoring/AlertCatalog.cs`
- Test: `tests/GS.Mounts.LocalServer.Tests/PecFormatTests.cs`, `AlertCatalogTests.cs`

**Interfaces:**
- Consumes: `FormatSteps`.
- Produces: `public const int PecModel.CurrentFormat = 1;` `public int FormatVersion { get; init; } = 1;` (written
  as `formatVersion`); `internal static IReadOnlyList<ISettingsMigration> PecEngine.Steps { get; set; } = [];`
  `AlertCatalog.PecFiles(int slot) => $"slot{slot}.pec.files"` with the definition
  `new("slot{n}.pec.files", AlertSeverity.Warning, Event, None)`.

- [ ] **Step 1: Write the failing tests** (`SessionHarness(withAlerts: true)`; files are written to
  `Path.Combine(_h.Services.PecFolder!, LogFiles.FolderOf(1))`; a fresh read is a new `SlotManager`)

```csharp
[Fact] public void A_saved_curve_says_its_format()                           // "formatVersion": 1 in the file
[Fact] public void A_curve_file_with_no_format_number_is_the_first_format()  // PecReviewTests.Curve("a") loads
[Fact] public void A_curve_file_in_a_newer_format_is_left_where_it_is_and_said()
// not in Read().Models; bytes and last write time unchanged; a warning alert of key slot1.pec.files says
// "The PEC curve file a.json was written by a newer version of GS.Mounts and is left as it is"
[Fact] public void A_new_curve_does_not_take_the_name_of_a_newer_file()      // Import of a curve named "a" -> "a (2)"
[Fact] public void A_curve_cannot_be_renamed_onto_a_newer_file()
[Fact] public void A_curve_file_in_a_newer_format_is_refused_at_import()
[Fact] public void An_older_curve_file_is_brought_up_to_date_when_there_is_a_step()   // Steps seamed
```

- [ ] **Step 2: Run them and see them fail. Step 3: write it.** `Load` remembers the names of newer files in a
  set that ignores case; `Unique` and `Rename`'s clash test look in it as well as in `_models`.
  **Step 4: run every `Pec*` test class and `PPecTests` and see them pass. Step 5: commit** "PEC curve files say
  their format, and a newer one is left alone".

---

### Task 13: The installer, the help, the tour and the documents

**Files:**
- Modify: `installer/GreenSwampMountsSetup.iss`, `tests/GS.Mounts.LocalServer.Tests/InstallerTests.cs`
- Modify: `src/GS.Mounts.WebUI/Help/HelpEn.razor` (line 622) and `HelpDe`, `HelpFr`, `HelpIt`, `HelpZh`
- Modify: `src/GS.Mounts.Localization/Strings.resx` (`TourLogSettingsBody`) and the four other languages
- Modify: `docs/specs/settings-backups.md`, `docs/specs/settings.md`, `docs/specs/pec.md`,
  `docs/specs/pointing-model.md`, `CHANGELOG.md`, `docs/mount-tests-to-run.md`, `docs/OPEN-ITEMS.md`

- [ ] **Step 1: Change the installer tests, and see them fail**

```csharp
[Fact]
public void Uninstalling_never_removes_the_settings()
{
    Section("Tasks").ShouldNotContain("removesettings");
    Section("Registry").ShouldNotContain("RemoveSettings");
    Section("Code").ShouldNotContain("DelTree");
    Section("Code").ShouldNotContain("InitializeUninstall");
    File.ReadAllText(Script).ShouldNotContain("RemoveSettings=");
}
```

In `It_leaves_the_users_settings_alone` drop the last assertion; in
`An_upgrade_tells_the_old_uninstaller_to_keep_the_settings` keep only the `/KEEPSETTINGS` argument assertion and
say in its comment that it is for an uninstaller of 0.1.13 or earlier; in
`A_desktop_shortcut_is_offered_ticked_and_made_only_if_it_stays_ticked` drop the `removesettings` line.

- [ ] **Step 2: Take the box out of the script:** the `removesettings` task, the five `RemoveSettings=` messages,
  the HKLM registry line, the `RemoveSettings` variable, `InitializeUninstall` and `CurUninstallStepChanged`.
  The `Exec` with `/KEEPSETTINGS` stays. Run `InstallerTests` and see them pass.

- [ ] **Step 3: Help.** Replace the paragraph at `HelpEn.razor:622` with these three, and write the same in the
  other four languages:

```html
<p>A copy of the settings and sites is kept there too, in <code>LatestSettings</code>, for looking at and for support. <strong>Create support package</strong>, on the Settings page, the tray menu and the head of this help’s contents, takes a fresh copy and zips it with two days of logs. The copy and the package hold your site locations, never the access code.</p>
<p>The copies that can be put back are kept beside the settings themselves, in <code>C:\ProgramData\GreenSwampMounts\BackupSettings</code>. There is one folder for each version of GS.Mounts that has run on this computer, such as <code>GSMounts-0.1.14</code>, with that version’s settings, sites, PEC curves and pointing models, and the five sets before it in <code>Earlier</code>, numbered: the higher the number, the newer. A version that has run here before starts again from its own folder, and says so; a version new to this computer carries on with what the last one left. Send a support package, never this folder: it holds the access code’s line and the alert topic.</p>
<p>To put a set back by hand, stop GS.Mounts, copy the files and the two folders of a set in the running version’s folder into <code>C:\ProgramData\GreenSwampMounts</code>, and start it. To have the settings of the version before instead of this version’s own, stop GS.Mounts, delete this version’s folder in <code>BackupSettings</code>, and start it. To start over with new settings, or after uninstalling to remove everything, stop GS.Mounts and delete everything inside <code>C:\ProgramData\GreenSwampMounts</code>; the logs are in <code>Documents\GS.Mounts</code>.</p>
```

- [ ] **Step 4: Tour.** `TourLogSettingsBody` in English becomes: "LatestSettings holds the newest copy of your
  settings and sites, for looking at and for support. The copies that can be put back are kept beside the
  settings, in the BackupSettings folder of C:\ProgramData\GreenSwampMounts, one folder for each version of
  GS.Mounts. They hold your site locations." Write the same in the other four. Run `HelpTests`,
  `GuidedTourTests` and the localization tests and see them pass.

- [ ] **Step 5: Documents.** In settings-backups.md change "it goes to the phone once, when first raised" to say
  it is not sent to the phone, with the reason from "Departure from the design", and change "Not yet built" to
  the date built. settings.md: the installer line (no box), the parked rule's exception for a set put back at a
  change of version, a pointer to settings-backups.md. pec.md: the folder is `Pec\Mount{N}Logs`, the format
  number, and that a set put back brings the lineage with it. pointing-model.md section 10.3: what the code now
  does for a newer file. CHANGELOG `## [Unreleased]`: Changed (where the copies are and what they hold; a
  version's own settings come back; the uninstaller no longer offers to remove settings) and Fixed (a model or
  curve written by a newer version is no longer put aside as damaged). mount-tests-to-run.md: the two-installer
  test as four entries, and the count at the top. OPEN-ITEMS.md: "restore from the Settings page" and "curves and
  models in the support package" as suggested and not built.

- [ ] **Step 6: Commit** "The installer no longer offers to remove settings; help, tour and documents for the
  copies by version".

---

### Task 14: The whole suite, and the owner's two installers

- [ ] **Step 1: Run every test project** (`dotnet test`) and see 0 failed. Run the new classes that use threads
  or held files once more held to two cores. Any failure is traced to its cause before anything is changed.

- [ ] **Step 2: Check each new test against its behaviour broken**, for any not already seen failing in its task.

- [ ] **Step 3: Build the two installers**, in the scratchpad, not in the repository, and release nothing:

```
dotnet publish src/GS.Mounts.LocalServer -c Release -o out/server -p:Version=0.1.14
dotnet publish src/GS.Mounts.Desktop     -c Release -o out/server -p:Version=0.1.14
"C:\Program Files (x86)\Inno Setup 6\ISCC.exe" /DMyAppVersion=0.1.14 installer\GreenSwampMountsSetup.iss
```

  and the same with 0.1.15, emptying `out/server` between the two. Copy `out\installer\GSMounts-0.1.14Setup.exe`
  and `GSMounts-0.1.15Setup.exe` to a folder the owner names. They are unsigned.

- [ ] **Step 4: Give the owner the four steps of their test** from the spec, and wait for the result.

## Execution

Recommended: subagent-driven, one task at a time with a review between tasks. Tasks 3 to 8 depend on each
other's interfaces and guard the user's settings, where a mistake that ships would swap or lose them.
