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
        }, TimeProvider.System) { HeldWait = wait ?? (() => { }) };
        service.StorageWarning += (_, text) => _warnings.Add(text);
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

        _warnings.Count.ShouldBe(2);
        _warnings[1].ShouldBe("The last change to the pointing model Model 1a could not be saved and is lost: another "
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
            + "The pointing model in use is Other",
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
}
