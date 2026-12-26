/* Copyright(C) 2019-2026 Rob Morgan (robert.morgan.e@gmail.com)

    This program is free software: you can redistribute it and/or modify
    it under the terms of the GNU General Public License as published
    by the Free Software Foundation, either version 3 of the License, or
    (at your option) any later version.

    This program is distributed in the hope that it will be useful,
    but WITHOUT ANY WARRANTY; without even the implied warranty of
    MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
    GNU General Public License for more details.

    You should have received a copy of the GNU General Public License
    along with this program.  If not, see <https://www.gnu.org/licenses/>.
 */
using System.Text.Json;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Pointing;
using GS.Mounts.Infrastructure.PointingModel;
using GS.Mounts.Infrastructure.Tests.Fakes;
using Shouldly;

namespace GS.Mounts.Infrastructure.Tests;

/// <summary>
/// What the pointing model's service does and says when a file of its own cannot be read or written just now, or is
/// in a newer format (spec section 10.3). Each file is held by the test, and let go by it; no test waits for a time.
/// </summary>
public sealed class PointingModelHeldFilesTests : IDisposable
{
    private const string Newer = """{ "SchemaVersion": 2, "Name": 5 }""";
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "gs-pmh-" + Guid.NewGuid().ToString("N"));
    private readonly List<PointingModelService> _services = [];
    private readonly AxisPosition _park = new(10, 20);
    private readonly List<string> _warnings = [];
    private readonly List<string> _lost = [];
    private readonly List<string?> _mended = [];
    private readonly List<string> _log = [];

    public void Dispose()
    {
        foreach (var service in _services)
        {
            service.Dispose();
            service.WorkerEnded(Limit);
        }

        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    private PointingModelService Service(Guid? active = null, Action? wait = null)
    {
        var service = new PointingModelService(new PointingModelOptions
        {
            Slot = 1,
            Folder = _folder,
            Geometry = new AxisGeometry(new GeometryOptions(AlignmentMode.GermanPolar, 51.5)),
            StepsPerRevolution = [9_000_000, 9_000_000],
            ActiveModel = active,
        }, TimeProvider.System) { HeldWait = wait ?? (() => { }), AnswerWait = TimeSpan.FromMinutes(5) };
        service.StorageWarning += (_, text) => _warnings.Add(text);
        service.StorageLost += (_, text) => _lost.Add(text);
        service.StorageMended += (_, still) => _mended.Add(still);
        service.Detail += (_, text) => _log.Add(text);
        _services.Add(service);
        return service;
    }

    private PointingModelService Connected()
    {
        var service = Service();
        service.Connect(_park, false);
        _warnings.ShouldBeEmpty();
        return service;
    }

    private static Task Done(PointingModelService service) => service.Drain().WaitAsync(Limit);

    // Everything the service does as it ends has been done when this returns.
    private static void End(PointingModelService service)
    {
        service.Disconnect(orderly: true);
        service.Dispose();
        service.WorkerEnded(Limit).ShouldBeTrue();
    }

    private string In(string name) => Path.Combine(_folder, name);

    private FileStream Hold(string name, FileShare share = FileShare.None) =>
        new(In(name), FileMode.Open, FileAccess.Read, share);

    private JsonElement Saved(string name) => JsonDocument.Parse(File.ReadAllText(In(name))).RootElement.Clone();

    private string Telescope(string name) => Saved(name).GetProperty("Telescope").GetString()!;

    private PointingModelInfo Put(string name, string telescope)
    {
        var library = new PointingModelLibrary(_folder, TimeProvider.System);
        return library.Create(name, telescope);
    }

    // None lets nobody else open the file; Read lets it be read and not replaced.
    [Theory]
    [InlineData(FileShare.None)]
    [InlineData(FileShare.Read)]
    public async Task An_edit_to_a_held_model_stays_in_use_is_told_of_once_and_is_saved_at_the_next_change(FileShare share)
    {
        var service = Connected();
        var id = service.Result!.ModelId;

        using (Hold("Model 1a.json", share))
        {
            _ = service.ChangeModel(id, "Model 1a", "Esprit", "");
            await Done(service);
            service.Result!.Models.ShouldHaveSingleItem().Telescope.ShouldBe("Esprit");
            _warnings.ShouldHaveSingleItem().ShouldBe(
                "The change to the pointing model Model 1a is in use but could not be saved yet: another program "
                + "holds Model 1a.json. It is tried again at the next change and when the mount disconnects");

            _ = service.ChangeModel(id, "Model 1a", "Esprit", "with flattener");
            await Done(service);
            service.Result!.Models.ShouldHaveSingleItem().Note.ShouldBe("with flattener");
            _warnings.Count.ShouldBe(1);
        }

        Telescope("Model 1a.json").ShouldBe("");
        service.SetModelSite(id, 4);
        await Done(service);

        var saved = Saved("Model 1a.json");
        saved.GetProperty("Telescope").GetString().ShouldBe("Esprit");
        saved.GetProperty("Note").GetString().ShouldBe("with flattener");
        saved.GetProperty("DefaultSiteId").GetInt32().ShouldBe(4);
        _warnings.Count.ShouldBe(1);
    }

    // With no further edit: the frame is saved from time to time as the mount tracks, and the change with it.
    [Fact]
    public async Task An_edit_that_could_not_be_saved_is_saved_with_the_mounts_next_saved_position()
    {
        var service = Connected();
        using (Hold("Model 1a.json"))
        {
            _ = service.ChangeModel(service.Result!.ModelId, "Model 1a", "Esprit", "");
            await Done(service);
        }

        service.Observe(new AxisPosition(10.1, 20));
        await Done(service);

        Telescope("Model 1a.json").ShouldBe("Esprit");
        service.Result!.Unsaved.ShouldBeFalse();
    }

    [Fact]
    public async Task An_edit_that_could_not_be_saved_is_saved_when_the_mount_disconnects()
    {
        var service = Connected();
        using (Hold("Model 1a.json"))
        {
            _ = service.ChangeModel(service.Result!.ModelId, "Model 1a", "Esprit", "");
            await Done(service);
        }

        End(service);

        Telescope("Model 1a.json").ShouldBe("Esprit");
        _warnings.Count.ShouldBe(1);
    }

    [Fact]
    public async Task An_edit_that_cannot_be_saved_even_at_the_end_is_said_to_be_lost_with_its_file_named_in_the_log()
    {
        var service = Connected();
        string[] before;
        using (Hold("Model 1a.json", FileShare.Read))
        {
            before = FolderState.Of(_folder, name => name.StartsWith("Model 1a", StringComparison.Ordinal));
            _ = service.ChangeModel(service.Result!.ModelId, "Model 1a", "Esprit", "");
            await Done(service);
            End(service);
        }

        _warnings.Count.ShouldBe(1);
        _mended.ShouldBe([null], "it is no longer to be saved later");
        _lost.ShouldHaveSingleItem().ShouldBe(
            "The last change to the pointing model Model 1a could not be saved and is lost: another "
                              + "program holds Model 1a.json");
        _log.ShouldContain(l => l.StartsWith("file|unsaved|file=Model 1a.json|"));
        FolderState.Of(_folder, name => name.StartsWith("Model 1a", StringComparison.Ordinal)).ShouldBe(before);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_model_saved_beside_a_backup_that_is_newer_or_held_says_once_that_no_backup_was_kept(bool newer)
    {
        var service = Connected();
        var id = service.Result!.ModelId;
        FolderState.Put(In("Model 1a.json.bak"), Newer);
        var before = FolderState.Of(_folder, name => name == "Model 1a.json.bak");

        using (newer ? null : Hold("Model 1a.json.bak"))
        {
            _ = service.ChangeModel(id, "Model 1a", "Esprit", "");
            await Done(service);
            _ = service.ChangeModel(id, "Model 1a", "Reflector", "");
            await Done(service);
        }

        _warnings.ShouldBe([
            "The pointing model Model 1a was saved, but no new backup of it was kept: "
            + (newer
                ? "Model 1a.json.bak was written by a newer version of GS.Mounts and is left as it is"
                : "another program holds Model 1a.json.bak, which is left as it is"),
        ]);
        Telescope("Model 1a.json").ShouldBe("Reflector");
        FolderState.Of(_folder, name => name == "Model 1a.json.bak").ShouldBe(before);
    }

    [Theory]
    [InlineData(FileShare.None)]
    [InlineData(FileShare.Delete)]
    public void With_the_only_model_held_the_mount_connects_without_one_and_makes_no_other(FileShare share)
    {
        var made = Put("Model 1a", "Esprit");
        var before = FolderState.Of(_folder);
        var service = Service();

        using (Hold("Model 1a.json", share))
        {
            Should.Throw<AggregateException>(() => service.Connect(_park, false));
            service.Dispose();
            service.WorkerEnded(Limit).ShouldBeTrue();
        }

        _warnings.ShouldBe([
            "The pointing model file Model 1a.json could not be read just now and is left as it is. No pointing model "
            + "is in use: the mount is connected without one. Connect it again once no other program holds the file",
        ]);
        FolderState.Of(_folder).ShouldBe(before);
        var next = Service();
        next.Connect(_park, false);
        next.Result!.ModelId.ShouldBe(made.Id);
    }

    [Fact]
    public void With_the_chosen_model_held_the_warning_names_the_one_in_use_and_the_next_connect_has_the_chosen_one()
    {
        var chosen = Put("Mine", "Esprit");
        var other = Put("Other", "");
        var before = FolderState.Of(_folder, name => name.StartsWith("Mine", StringComparison.Ordinal));
        var service = Service(chosen.Id);

        using (Hold("Mine.json"))
        {
            service.Connect(_park, false);
            service.Result!.ModelId.ShouldBe(other.Id);
            End(service);
        }

        _warnings.ShouldBe([
            "The pointing model file Mine.json could not be read just now and is left as it is. "
            + "The pointing model in use is Other. Choose the other one again once no other program holds the file",
        ]);
        FolderState.Of(_folder, name => name.StartsWith("Mine", StringComparison.Ordinal)).ShouldBe(before);
        var next = Service(chosen.Id);
        next.Connect(_park, false);
        next.Result!.ModelId.ShouldBe(chosen.Id);
    }

    [Fact]
    public void A_model_let_go_while_the_connect_waits_for_it_is_used_and_nothing_is_said()
    {
        var chosen = Put("Mine", "Esprit");
        Put("Other", "");
        var holder = Hold("Mine.json");
        var service = Service(chosen.Id, () => holder.Dispose());

        service.Connect(_park, false);

        service.Result!.ModelId.ShouldBe(chosen.Id);
        _warnings.ShouldBeEmpty();
    }

    [Fact]
    public void A_points_log_let_go_while_the_connect_waits_for_it_is_read()
    {
        Put("Mine", "Esprit");
        FolderState.Put(In("Mine.points.jsonl"), "");
        var holder = Hold("Mine.points.jsonl");
        var service = Service(wait: () => holder.Dispose());

        service.Connect(_park, false);

        service.Result!.Models.ShouldHaveSingleItem().Name.ShouldBe("Mine");
    }

    // One who asked is told that the worker is busy, and later, by the alert, that it was refused after all.
    [Fact]
    public async Task A_refusal_that_comes_after_the_one_who_asked_has_stopped_waiting_is_told_by_the_warning()
    {
        var service = Connected();
        service.AnswerWait = TimeSpan.Zero;
        using var free = new ManualResetEventSlim();
        service.Configure(options =>
        {
            free.Wait(TimeSpan.FromSeconds(60));
            return options;
        });

        using (Hold("Model 1a.json"))
        {
            (await Should.ThrowAsync<TimeoutException>(() => service.DeleteModel(service.Result!.ModelId)))
                .Message.ShouldBe("The pointing model is busy with a fit: what was asked is done after it");
            _warnings.ShouldBeEmpty();
            free.Set();
            await Done(service);
        }

        _warnings.ShouldBe(["The pointing model Model 1a was not deleted: another program holds Model 1a.json"]);
        service.Result!.Models.ShouldHaveSingleItem();
    }

    [Fact]
    public void Many_held_models_cost_a_connect_the_wait_of_one()
    {
        foreach (var name in new[] { "A", "B", "C" }) Put(name, "");
        Put("Free", "");
        var waits = 0;
        var service = Service(wait: () => waits++);

        using (Hold("A.json"))
        using (Hold("B.json"))
        using (Hold("C.json")) service.Connect(_park, false);

        waits.ShouldBe(9);
        service.Result!.Models.ShouldHaveSingleItem().Name.ShouldBe("Free");
    }

    [Fact]
    public async Task A_frame_first_found_to_be_newer_at_a_save_is_said_once_and_not_written()
    {
        var service = Connected();
        FolderState.Put(In("frame.json"), Newer);
        var before = FolderState.Of(_folder, name => name.StartsWith("frame.json", StringComparison.Ordinal));

        service.NewSetup();
        await Done(service);
        service.NewSetup();
        await Done(service);
        End(service);

        _warnings.ShouldBe(["The pointing frame was written by a newer version of GS.Mounts and is left as it is. "
                            + "The mount's pointing frame is not saved until it connects again"]);
        FolderState.Of(_folder, name => name.StartsWith("frame.json", StringComparison.Ordinal)).ShouldBe(before);
    }

    // The frame proves to be newer only when it is let go, part way through the tries at writing it.
    [Fact]
    public async Task A_held_frame_that_proves_to_be_newer_when_it_is_let_go_is_not_written_over()
    {
        FileStream? holder = null;
        var service = Service(wait: () => holder?.Dispose());
        service.Connect(_park, false);
        FolderState.Put(In("frame.json"), Newer);
        var before = FolderState.Of(_folder, name => name == "frame.json");
        holder = Hold("frame.json");

        service.NewSetup();
        await Done(service);

        FolderState.Of(_folder, name => name == "frame.json").ShouldBe(before);
        _warnings.ShouldHaveSingleItem().ShouldContain("newer version");
    }

    [Fact]
    public async Task A_frame_held_at_a_save_is_said_once_and_saved_when_it_is_let_go()
    {
        var service = Connected();
        using (Hold("frame.json"))
        {
            for (var i = 0; i < 5; i++)
            {
                service.NewSetup();
                await Done(service);
            }
        }

        _warnings.ShouldBe(["The pointing frame could not be saved just now: another program holds frame.json"]);
        service.NewSetup();
        await Done(service);
        Saved("frame.json").GetProperty("FrameId").GetGuid().ShouldBe(service.Result!.FrameId);
        _warnings.Count.ShouldBe(1);
    }

    private const string Line = "not a sync\n";

    // Another model's log is read only to score it beside the one in use.
    [Fact]
    public async Task A_held_points_log_of_another_model_stops_nothing_and_its_syncs_are_unknown_until_it_is_let_go()
    {
        var mine = Put("Mine", "");
        var other = Put("Other", "");
        FolderState.Put(In("Other.points.jsonl"), Line);
        var service = Service(mine.Id);

        using (Hold("Other.points.jsonl"))
        {
            service.Connect(_park, false);
            service.Result!.ModelId.ShouldBe(mine.Id);
            service.Result.Models.Count.ShouldBe(2);
            service.Result.Summaries.ShouldNotContainKey(other.Id);

            await service.ChangeModel(mine.Id, "Renamed", "", "");
            service.Result.Models.ShouldContain(m => m.Name == "Renamed");
        }

        _warnings.ShouldBeEmpty();
        service.Observe(new AxisPosition(10.1, 20));
        await Done(service);
        service.Result!.Summaries.ShouldContainKey(other.Id);
    }

    [Fact]
    public void A_held_points_log_of_a_deleted_model_stops_nothing_and_its_count_is_unknown()
    {
        var mine = Put("Mine", "");
        var gone = Put("Gone", "");
        FolderState.Put(In("Gone.points.jsonl"), Line);
        new PointingModelLibrary(_folder, TimeProvider.System).Delete(gone.Id);
        var log = Directory.GetFiles(In("deleted"), "*.points.jsonl", SearchOption.AllDirectories)
            .ShouldHaveSingleItem();
        var service = Service(mine.Id);

        using (Hold(log)) service.Connect(_park, false);

        var deleted = service.Result!.DeletedModels.ShouldHaveSingleItem();
        deleted.Model.Id.ShouldBe(gone.Id);
        deleted.Measurements.ShouldBeNull();
        _warnings.ShouldBeEmpty();
    }

    [Fact]
    public void With_the_points_log_of_the_model_in_use_held_the_mount_connects_without_it_and_says_so_plainly()
    {
        var mine = Put("Mine", "");
        Put("Other", "");
        FolderState.Put(In("Mine.points.jsonl"), Line);
        var before = FolderState.Of(_folder);
        var service = Service(mine.Id);

        using (Hold("Mine.points.jsonl"))
        {
            Should.Throw<AggregateException>(() => service.Connect(_park, false))
                .GetBaseException().ShouldBeOfType<PointingModelFilesLeftException>();
            service.Dispose();
            service.WorkerEnded(Limit).ShouldBeTrue();
        }

        _warnings.ShouldBe([
            "The syncs of the pointing model Mine could not be read: another program holds Mine.points.jsonl. No "
            + "pointing model is in use: the mount is connected without one. Connect it again once no other program "
            + "holds the file",
        ]);
        FolderState.Of(_folder).ShouldBe(before);
    }

    [Fact]
    public async Task Choosing_a_model_whose_points_log_is_held_is_refused_and_the_one_in_use_stays_whole()
    {
        var mine = Put("Mine", "");
        var other = Put("Other", "");
        FolderState.Put(In("Other.points.jsonl"), Line);
        var service = Service(mine.Id);
        service.Connect(_park, false);
        var chosen = new List<Guid>();
        service.ModelChanged += (_, id) => chosen.Add(id);
        const string refused = "The pointing model Other was not chosen, and Mine is still in use: The syncs of the "
                               + "pointing model Other could not be read: another program holds Other.points.jsonl";

        using (Hold("Other.points.jsonl"))
            (await Should.ThrowAsync<InvalidOperationException>(() => service.SelectModel(other.Id))).Message
                .ShouldBe(refused);

        service.Result!.ModelId.ShouldBe(mine.Id);
        chosen.ShouldBeEmpty();
        _warnings.ShouldBe([refused + ". Choose it again once no other program holds the file"]);
        _mended.ShouldBeEmpty();
        await service.SelectModel(other.Id);
        service.Result!.ModelId.ShouldBe(other.Id);
        chosen.ShouldBe([other.Id]);
        _mended.ShouldBe([null]);
    }

    // The model left in use would otherwise be one that is deleted, whose syncs go nowhere.
    [Fact]
    public async Task The_model_in_use_is_not_deleted_while_no_other_can_be_read_to_take_its_place()
    {
        var mine = Put("Mine", "");
        Put("Other", "");
        FolderState.Put(In("Other.points.jsonl"), Line);
        var service = Service(mine.Id);
        service.Connect(_park, false);

        using (Hold("Other.points.jsonl"))
            (await Should.ThrowAsync<InvalidOperationException>(() => service.DeleteModel(mine.Id))).Message.ShouldBe(
                "The pointing model Mine was not deleted: The syncs of the pointing model Other could not be read: "
                + "another program holds Other.points.jsonl");

        service.Result!.ModelId.ShouldBe(mine.Id);
        File.Exists(In("Mine.json")).ShouldBeTrue();
        await service.DeleteModel(mine.Id);
        service.Result!.Models.ShouldHaveSingleItem().Name.ShouldBe("Other");
    }

    [Fact]
    public async Task The_model_in_use_is_deleted_when_any_other_can_be_read_to_take_its_place()
    {
        var mine = Put("Mine", "");
        Put("Other", "");
        var third = Put("Third", "");
        FolderState.Put(In("Other.points.jsonl"), Line);
        var service = Service(mine.Id);
        service.Connect(_park, false);

        using (Hold("Other.points.jsonl")) await service.DeleteModel(mine.Id);

        service.Result!.ModelId.ShouldBe(third.Id);
        service.Result.Models.Count.ShouldBe(2);
    }

    // It is in the list again without a new connect, and choosing it ends the alert.
    [Fact]
    public async Task A_model_that_was_held_at_the_connect_can_be_chosen_once_let_go_and_that_ends_the_warning()
    {
        var chosen = Put("Mine", "");
        Put("Other", "");
        var service = Service(chosen.Id);
        using (Hold("Mine.json")) service.Connect(_park, false);
        service.Result!.Models.ShouldHaveSingleItem().Name.ShouldBe("Other");

        service.Observe(new AxisPosition(10.1, 20));
        await Done(service);
        service.Result!.Models.Count.ShouldBe(2);
        _mended.ShouldBeEmpty();
        await service.SelectModel(chosen.Id);

        service.Result!.ModelId.ShouldBe(chosen.Id);
        _mended.ShouldBe([null]);
        _warnings.Count.ShouldBe(1);
    }

    [Fact]
    public async Task A_frame_held_for_one_save_only_is_not_told_of()
    {
        var service = Connected();
        using (Hold("frame.json"))
        {
            service.NewSetup();
            await Done(service);
        }

        service.NewSetup();
        await Done(service);

        _warnings.ShouldBeEmpty();
        Saved("frame.json").GetProperty("FrameId").GetGuid().ShouldBe(service.Result!.FrameId);
    }

    [Fact]
    public void A_frame_that_cannot_be_saved_at_the_disconnect_is_told_of_at_once()
    {
        var service = Connected();

        using (Hold("frame.json")) End(service);

        _warnings.ShouldBe(["The pointing frame could not be saved just now: another program holds frame.json"]);
    }

    [Fact]
    public async Task That_no_backup_was_kept_is_not_said_again_when_something_else_is_mended()
    {
        var service = Connected();
        var id = service.Result!.ModelId;
        FolderState.Put(In("Model 1a.json.bak"), Newer);
        await service.ChangeModel(id, "Model 1a", "Esprit", "");
        _warnings.ShouldHaveSingleItem().ShouldContain("no new backup");

        using (Hold("Model 1a.json"))
        {
            await service.ChangeModel(id, "Model 1a", "Reflector", "");
            await Done(service);
        }

        await service.ChangeModel(id, "Model 1a", "Reflector", "a note");

        _warnings.Count.ShouldBe(2);
        _warnings[1].ShouldNotContain("no new backup");
        _mended.ShouldBe([null]);
    }

    [Fact]
    public async Task The_reason_given_for_a_change_not_saved_follows_the_reason_there_is()
    {
        var service = Connected();
        var id = service.Result!.ModelId;
        using (Hold("Model 1a.json"))
        {
            await service.ChangeModel(id, "Model 1a", "Esprit", "");
            // The worker tries once more after it has answered, and is not to find the file let go and not yet newer.
            await Done(service);
        }

        FolderState.Put(In("Model 1a.json"), Newer);

        service.Observe(new AxisPosition(10.1, 20));
        await Done(service);

        _warnings.ShouldHaveSingleItem().ShouldContain("another program holds Model 1a.json");
        _mended.ShouldHaveSingleItem().ShouldNotBeNull()
            .ShouldContain("Model 1a.json was written by a newer version of GS.Mounts");
    }

    private static ManualResetEventSlim Busy(PointingModelService service)
    {
        var free = new ManualResetEventSlim();
        var busy = new ManualResetEventSlim();
        service.Configure(options =>
        {
            busy.Set();
            free.Wait(TimeSpan.FromMinutes(2));
            return options;
        });
        busy.Wait(Limit).ShouldBeTrue();
        return free;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task What_was_asked_and_not_done_before_the_next_connection_took_the_files_is_told_to_be_so(bool late)
    {
        var service = Connected();
        var id = service.Result!.ModelId;
        var free = Busy(service);
        if (late) service.AnswerWait = TimeSpan.Zero;
        var asked = service.ChangeModel(id, "Model 1a", "Esprit", "");
        if (late) await Should.ThrowAsync<TimeoutException>(() => asked);

        var next = Service();
        next.Connect(_park, false);
        free.Set();
        service.WorkerEnded(Limit).ShouldBeTrue();

        if (late)
        {
            _lost.ShouldBe([
                "What was last asked of the pointing model was not done: the mount had connected again. Ask for it "
                + "again",
            ]);
        }
        else
        {
            (await Should.ThrowAsync<InvalidOperationException>(() => asked.WaitAsync(Limit))).Message
                .ShouldBe("The mount has connected again, and what was asked was not done. Ask for it again");
            _lost.ShouldBeEmpty();
        }

        next.Result!.Models.ShouldHaveSingleItem().Telescope.ShouldBe("");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_connect_that_goes_on_past_its_limit_says_so_and_then_how_it_ended(bool ends)
    {
        var made = Put("Mine", "");
        FolderState.Put(In("Mine.points.jsonl"), Line);
        using var free = new ManualResetEventSlim();
        using var said = new ManualResetEventSlim();
        var service = Service(made.Id, () => free.Wait(TimeSpan.FromMinutes(2)));
        service.ConnectWait = TimeSpan.Zero;
        service.StorageWarning += (_, _) => said.Set();

        var holder = Hold("Mine.points.jsonl");
        service.Connect(_park, false);

        said.IsSet.ShouldBeTrue();
        service.Result.ShouldBeNull();
        _warnings.ShouldBe(["The pointing model is not ready yet: its files take longer than usual to read. It starts "
                            + "by itself when they are read, and has the syncs taken until then"]);
        if (ends) holder.Dispose();
        free.Set();
        await Done(service);
        holder.Dispose();
        if (ends)
        {
            service.Result!.ModelId.ShouldBe(made.Id);
            _mended.ShouldBe([null]);
            return;
        }

        service.Result.ShouldBeNull();
        _mended.ShouldBeEmpty();
        _warnings[^1].ShouldContain("No pointing model is in use");
        _warnings[^1].ShouldEndWith(NotKept);
    }

    private const string NotKept = ". Syncs taken since the mount connected were not recorded, and none is until the "
                                   + "model has started";

    [Fact]
    public async Task A_late_start_that_fails_for_another_reason_says_that_the_syncs_taken_since_were_not_recorded()
    {
        var service = Service();
        service.ConnectWait = TimeSpan.Zero;
        // With the worker at something else the connect is always past its limit when it fails.
        var free = Busy(service);
        service.Configure(options => options with { Site = () => throw new InvalidOperationException("no site") });
        service.Connect(_park, false);
        free.Set();
        await Done(service);

        _warnings.Count.ShouldBe(2);
        _warnings[1].ShouldBe("The pointing model could not start: no site. The mount is connected without it. "
                              + "Connect it again" + NotKept);
    }
}
