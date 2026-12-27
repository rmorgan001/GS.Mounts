using System.Text.Json.Nodes;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Infrastructure.PointingModel;
using GS.Mounts.Infrastructure.Tests.Fakes;
using Shouldly;

namespace GS.Mounts.Infrastructure.Tests;

/// <summary>The models of one mount (spec sections 10.1, 11.2 and 11.4): their files and names, delete and Undo.</summary>
public sealed class PointingModelLibraryTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "gs-pml-" + Guid.NewGuid().ToString("N"));
    private readonly Clock _clock = new();

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = new(2026, 12, 22, 21, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private PointingModelLibrary Library() => new(_folder, _clock);

    private string In(string file) => Path.Combine(_folder, file);

    [Fact]
    public void Default_names_are_lettered_and_a_deleted_models_letter_is_left_for_its_return()
    {
        var library = Library();
        library.Active(null).Name.ShouldBe("Model 1a");
        var second = library.Create(library.NextName(), "");
        second.Name.ShouldBe("Model 1b");

        library.Delete(second.Id);

        library.NextName().ShouldBe("Model 1c");
    }

    [Fact]
    public void After_model_1z_comes_2a()
    {
        var library = Library();
        for (var letter = 'a'; letter <= 'z'; letter++) library.Create($"Model 1{letter}", "");

        library.NextName().ShouldBe("Model 2a");
    }

    [Fact]
    public void A_mount_with_no_model_gets_a_first_one()
    {
        var model = Library().Active(null);

        model.Name.ShouldBe("Model 1a");
        Library().List().ShouldHaveSingleItem().Id.ShouldBe(model.Id);
        File.Exists(In("Model 1a.json")).ShouldBeTrue();
    }

    [Fact]
    public void The_points_log_from_before_models_becomes_the_first_models()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(In("points.jsonl"), "old line\n");
        var library = Library();

        var model = library.Active(null);

        File.Exists(In("points.jsonl")).ShouldBeFalse();
        File.ReadAllText(In(library.PointsFile(model.Id))).ShouldBe("old line\n");
    }

    [Fact]
    public void The_active_model_is_the_one_named_by_id_and_the_oldest_when_that_one_is_gone()
    {
        var library = Library();
        var first = library.Active(null);
        _clock.Now = _clock.Now.AddMinutes(1);
        var second = library.Create("Esprit 100", "Esprit");

        library.Active(second.Id).Id.ShouldBe(second.Id);
        library.Active(Guid.NewGuid()).Id.ShouldBe(first.Id);
    }

    [Theory]
    [InlineData("A/B:C", "A_B_C")]
    [InlineData("CON", "CON_")]
    [InlineData("frame", "frame_")]
    [InlineData("  spaced.  ", "spaced")]
    [InlineData("", "Model")]
    public void A_name_is_made_safe_for_a_file_name(string name, string file)
    {
        var library = Library();

        var model = library.Create(name, "");

        library.PointsFile(model.Id).ShouldBe(file + ".points.jsonl");
        File.Exists(In(file + ".json")).ShouldBeTrue();
    }

    [Fact]
    public void A_name_that_would_clash_gets_a_number()
    {
        var library = Library();
        library.Create("Esprit", "");

        var second = library.Create("esprit", "");

        second.Name.ShouldBe("esprit (2)");
        library.List().Count.ShouldBe(2);
    }

    [Fact]
    public void Renaming_a_model_renames_its_files_and_keeps_its_id()
    {
        var library = Library();
        var model = library.Create("Old", "");
        File.WriteAllText(In(library.PointsFile(model.Id)), "a line\n");

        var renamed = library.Change(model.Id, "New", "Esprit 100", "with flattener");

        renamed.ShouldNotBeNull();
        renamed.Id.ShouldBe(model.Id);
        File.Exists(In("Old.json")).ShouldBeFalse();
        File.ReadAllText(In("New.points.jsonl")).ShouldBe("a line\n");
        var read = Library().List().ShouldHaveSingleItem();
        (read.Name, read.Telescope, read.Note).ShouldBe(("New", "Esprit 100", "with flattener"));
    }

    [Fact]
    public void A_copy_has_its_own_id_and_the_same_measurements()
    {
        var library = Library();
        var model = library.Create("A", "Esprit");
        File.WriteAllText(In(library.PointsFile(model.Id)), "a line\n");

        var copy = library.Copy(model.Id, "B");

        copy.ShouldNotBeNull();
        copy.Id.ShouldNotBe(model.Id);
        copy.Telescope.ShouldBe("Esprit");
        File.ReadAllText(In(library.PointsFile(copy.Id))).ShouldBe("a line\n");
    }

    [Fact]
    public void The_log_kept_from_before_older_series_were_deleted_goes_with_its_model()
    {
        var library = Library();
        var model = library.Create("A", "Esprit");
        var points = library.PointsFile(model.Id);
        File.WriteAllText(In(points), "one\n");
        File.WriteAllText(In(points + ".bak"), "one\ntwo\n");

        library.Delete(model.Id).ShouldBeTrue();

        File.Exists(In(points + ".bak")).ShouldBeFalse();
        library.Undo(model.Id).ShouldBeTrue();
        File.ReadAllText(In(points + ".bak")).ShouldBe("one\ntwo\n");
    }

    [Fact]
    public void A_deleted_model_can_be_brought_back()
    {
        var library = Library();
        var model = library.Create("A", "Esprit");
        File.WriteAllText(In(library.PointsFile(model.Id)), "one\ntwo\n");

        library.Delete(model.Id).ShouldBeTrue();

        library.List().ShouldBeEmpty();
        var deleted = library.Deleted().ShouldHaveSingleItem();
        (deleted.Model.Name, deleted.Measurements, deleted.DeletedUtc).ShouldBe(("A", 2, _clock.Now));
        library.Undo(model.Id).ShouldBeTrue();
        library.List().ShouldHaveSingleItem().Id.ShouldBe(model.Id);
        File.ReadAllText(In(library.PointsFile(model.Id))).ShouldBe("one\ntwo\n");
        library.Deleted().ShouldBeEmpty();
    }

    [Fact]
    public void Undo_after_the_name_was_taken_again_keeps_both()
    {
        var library = Library();
        var old = library.Create("A", "");
        library.Delete(old.Id);
        library.Create("A", "");

        library.Undo(old.Id).ShouldBeTrue();

        library.List().Select(m => m.Name).Order().ShouldBe(["A", "A (2)"]);
    }

    [Fact]
    public void A_deleted_model_is_gone_after_thirty_days()
    {
        var library = Library();
        var model = library.Create("A", "");
        library.Delete(model.Id);

        _clock.Now = _clock.Now.AddDays(31);

        library.Deleted().ShouldBeEmpty();
        library.Undo(model.Id).ShouldBeFalse();
    }

    [Fact]
    public void A_damaged_model_file_is_read_from_its_backup()
    {
        var library = Library();
        var model = library.Create("A", "");
        library.Change(model.Id, "A", "Esprit", "");
        File.WriteAllText(In("A.json"), "{ not json");

        Library().List().ShouldHaveSingleItem().Id.ShouldBe(model.Id);
    }

    [Fact]
    public void A_model_file_damaged_past_reading_is_kept_in_corrupt()
    {
        var library = Library();
        library.Create("A", "");
        File.WriteAllText(In("A.json"), "{ not json");
        var problems = new List<string>();

        Library().List(problems).ShouldBeEmpty();

        problems.ShouldNotBeEmpty();
        Directory.GetFiles(In("corrupt")).ShouldHaveSingleItem();
    }

    private static MeasurementRecord Record(double hourAngle = 0.5) => new()
    {
        Id = Guid.NewGuid(), FrameId = Guid.NewGuid(), Utc = new DateTimeOffset(2026, 12, 1, 22, 0, 0, TimeSpan.Zero),
        HourAngle = hourAngle, Declination = 0.3, DeltaHourAngle = 0.001, DeltaDeclination = -0.002, UncertaintyArcsec = 10,
    };

    [Fact]
    public void An_exported_model_imports_with_its_details_and_measurements()
    {
        var library = Library();
        var model = library.Create("Esprit", "Esprit 100");
        library.Change(model.Id, "Esprit", "Esprit 100", "flat", permanentPier: true);
        var storage = new PointingModelStorage(_folder) { PointsFile = library.PointsFile(model.Id) };
        var records = new[] { Record(), Record(1.0) };
        foreach (var record in records) storage.Append(record);

        var file = library.Export(model.Id)!.Value;
        var elsewhere = new PointingModelLibrary(Path.Combine(_folder, "other"), _clock);
        var imported = elsewhere.Import(file.Contents);

        file.Name.ShouldBe("Esprit.gspm.json");
        (imported.Id, imported.Name, imported.Telescope, imported.Note, imported.PermanentPier).ShouldBe((model.Id, "Esprit", "Esprit 100", "flat", true));
        var read = new PointingModelStorage(Path.Combine(_folder, "other")) { PointsFile = elsewhere.PointsFile(imported.Id) }.LoadPoints([]);
        read.Select(r => (r.Id, r.FrameId, r.HourAngle, r.DeltaDeclination)).ShouldBe(records.Select(r => (r.Id, r.FrameId, r.HourAngle, r.DeltaDeclination)));
    }

    [Fact]
    public void Importing_a_model_that_is_already_here_makes_a_second_one()
    {
        var library = Library();
        var model = library.Create("A", "");
        var file = library.Export(model.Id)!.Value;

        var second = library.Import(file.Contents);

        second.Id.ShouldNotBe(model.Id);
        second.Name.ShouldBe("A (2)");
        library.List().Count.ShouldBe(2);
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("{}")]
    [InlineData("{\"SchemaVersion\":2,\"Id\":\"3f2a8c1e-0000-0000-0000-000000000001\",\"Name\":\"A\",\"Measurements\":[]}")]
    [InlineData("{\"SchemaVersion\":1,\"Id\":\"3f2a8c1e-0000-0000-0000-000000000001\",\"Name\":\"A\",\"Measurements\":[null]}")]
    [InlineData("{\"SchemaVersion\":1,\"Id\":\"3f2a8c1e-0000-0000-0000-000000000001\",\"Name\":\"A\",\"Measurements\":[{\"HourAngle\":1}]}")]
    public void A_file_that_is_not_a_sound_model_is_refused_and_nothing_is_written(string contents)
    {
        var library = Library();

        Should.Throw<InvalidDataException>(() => library.Import(contents));

        library.List().ShouldBeEmpty();
    }

    // As a later version might write it: the number higher, and the rest of another shape.
    private const string NewerModel = """
        { "SchemaVersion": 2, "Id": "3f2a8c1e-0000-0000-0000-000000000001", "Name": { "shown": "Model 1a" } }
        """;

    private const string LeftModel =
        "The pointing model file Model 1a.json was written by a newer version of GS.Mounts and is left as it is";

    private const string NotUpToDate =
        "The pointing model file Model 1a.json could not be brought up to date and is left as it is";

    private sealed class Step(Action<JsonObject> apply) : ISettingsMigration
    {
        public int From => 1;
        public void Apply(JsonObject root) => apply(root);
    }

    // A newer model with all a library keeps beside one, its backup being of the format this build knows.
    private void PutNewerModel()
    {
        var library = Library();
        var old = library.Create("Model 1a", "Old");
        library.Change(old.Id, "Model 1a", "Older", "");
        var backup = File.ReadAllText(In("Model 1a.json"));
        FolderState.Put(In("Model 1a.json"), NewerModel);
        FolderState.Put(In("Model 1a.json.bak"), backup);
        FolderState.Put(In("Model 1a.json.v1.bak"), backup);
        FolderState.Put(In("Model 1a.points.jsonl"), "a newer line\n");
        FolderState.Put(In("Model 1a.points.jsonl.bak"), "a newer line before\n");
    }

    private string[] NewerFiles() =>
        FolderState.Of(_folder, name => name.StartsWith("Model 1a.", StringComparison.Ordinal));

    [Fact]
    public void A_model_file_in_a_newer_format_is_left_where_it_is_and_said()
    {
        FolderState.Put(In("Model 1a.json"), NewerModel);
        FolderState.Put(In("Model 1a.points.jsonl"), "a newer line\n");
        var before = FolderState.Of(_folder);
        var problems = new List<string>();
        var left = new List<string>();

        Library().List(problems, left).ShouldBeEmpty();

        problems.ShouldBe([LeftModel]);
        left.ShouldBe([LeftModel]);
        FolderState.Of(_folder).ShouldBe(before);
    }

    [Fact]
    public void A_newer_model_file_is_not_replaced_from_its_older_backup()
    {
        PutNewerModel();
        var before = FolderState.Of(_folder);

        Library().List().ShouldBeEmpty("the backup holds a model this build can read, but not the one there is");

        FolderState.Of(_folder).ShouldBe(before);
    }

    [Fact]
    public void A_newer_backup_of_a_damaged_model_file_is_left_where_it_is_and_said()
    {
        FolderState.Put(In("Model 1a.json"), "{ not json");
        FolderState.Put(In("Model 1a.json.bak"), NewerModel);
        var before = NewerFiles()[1];
        var problems = new List<string>();

        Library().List(problems).ShouldBeEmpty();

        problems.Count.ShouldBe(2);
        problems[1].ShouldBe(LeftModel.Replace("1a.json", "1a.json.bak"));
        NewerFiles().ShouldBe([before]);
        Directory.GetFiles(In("corrupt")).ShouldHaveSingleItem().ShouldEndWith("-Model 1a.json");
    }

    [Fact]
    public void A_new_model_does_not_take_the_name_of_a_newer_file()
    {
        PutNewerModel();
        var before = NewerFiles();
        var library = Library();

        library.Active(null).Name.ShouldBe("Model 1b", "the first free name is the next letter");
        library.Create("model 1A", "").Name.ShouldBe("model 1A (2)");

        NewerFiles().ShouldBe(before);
    }

    [Fact]
    public void A_rename_a_copy_an_import_and_an_undo_do_not_take_the_name_of_a_newer_file()
    {
        var library = Library();
        var deleted = library.Create("Model 1a", "");
        var exported = library.Export(deleted.Id)!.Value.Contents;
        library.Delete(deleted.Id);
        PutNewerModel();
        var before = NewerFiles();
        var other = library.Create("Other", "");

        library.Change(other.Id, "Model 1a", "", "")!.Name.ShouldBe("Model 1a (2)");
        library.Copy(other.Id, "Model 1a")!.Name.ShouldBe("Model 1a (3)");
        library.Import(exported).Name.ShouldBe("Model 1a (4)");
        library.Undo(deleted.Id).ShouldBeTrue();

        library.List().Select(m => m.Name).Order()
            .ShouldBe(["Model 1a (2)", "Model 1a (3)", "Model 1a (4)", "Model 1a (5)"]);
        NewerFiles().ShouldBe(before);
    }

    [Fact]
    public void A_newer_model_cannot_be_reached_by_its_id()
    {
        PutNewerModel();
        var before = FolderState.Of(_folder);
        var id = Guid.Parse("3f2a8c1e-0000-0000-0000-000000000001");
        var library = Library();

        library.Delete(id).ShouldBeFalse();
        library.Change(id, "Other", "", "").ShouldBeNull();
        library.Copy(id, "Other").ShouldBeNull();
        library.Export(id).ShouldBeNull();
        library.AtSite(id, 1).ShouldBeNull();

        FolderState.Of(_folder).ShouldBe(before);
    }

    [Fact]
    public void An_import_beside_a_newer_file_gets_an_id_of_its_own()
    {
        // The newer file may be the same model, brought up to date since it was exported: two with one id would not do.
        var library = Library();
        var exported = library.Create("A", "");
        var contents = library.Export(exported.Id)!.Value.Contents;
        library.Delete(exported.Id);
        FolderState.Put(In("Model 1a.json"), NewerModel);

        library.Import(contents).Id.ShouldNotBe(exported.Id);
    }

    [Fact]
    public void A_damaged_model_file_is_still_moved_to_corrupt()
    {
        FolderState.Put(In("A.json"), "{ not json");
        FolderState.Put(In("B.json"), """{ "SchemaVersion": 1, "Name": "no id" }""");
        var problems = new List<string>();
        var left = new List<string>();

        Library().List(problems, left).ShouldBeEmpty();

        problems.Count.ShouldBe(2);
        problems.ShouldAllBe(p => p.EndsWith("could not be read and was moved to corrupt"));
        left.ShouldBeEmpty();
        Directory.GetFiles(_folder).ShouldBeEmpty();
        Directory.GetFiles(In("corrupt")).Length.ShouldBe(2);
    }

    [Fact]
    public void A_model_file_with_no_format_number_is_read_as_format_1()
    {
        FolderState.Put(In("A.json"), """{ "Id": "3f2a8c1e-0000-0000-0000-000000000001", "Name": "A" }""");
        var before = FolderState.Of(_folder);

        Library().List().ShouldHaveSingleItem().Name.ShouldBe("A");

        FolderState.Of(_folder).ShouldBe(before);
    }

    [Fact]
    public void An_older_model_file_is_brought_up_to_date_when_there_is_a_step()
    {
        var made = Library().Create("Model 1a", "Esprit");
        var before = File.ReadAllBytes(In("Model 1a.json"));
        var library = new PointingModelLibrary(_folder, _clock)
        {
            Format = 2, Steps = [new Step(root => root["Note"] = "stepped")],
        };
        var problems = new List<string>();

        var model = library.List(problems).ShouldHaveSingleItem();

        (model.Id, model.SchemaVersion, model.Telescope, model.Note).ShouldBe((made.Id, 2, "Esprit", "stepped"));
        problems.ShouldBeEmpty();
        File.ReadAllBytes(In("Model 1a.json.v1.bak")).ShouldBe(before);
        library.Create("New", "").SchemaVersion.ShouldBe(2);
        library.List().Count.ShouldBe(2);
        Directory.Exists(In("corrupt")).ShouldBeFalse();
    }

    [Fact]
    public void The_file_kept_from_before_a_model_was_brought_up_to_date_goes_with_it()
    {
        Library().Create("Old", "");
        var before = File.ReadAllBytes(In("Old.json"));
        var library = new PointingModelLibrary(_folder, _clock) { Format = 2, Steps = [new Step(_ => { })] };
        var model = library.List().ShouldHaveSingleItem();

        library.Change(model.Id, "New", "", "");
        File.ReadAllBytes(In("New.json.v1.bak")).ShouldBe(before);
        library.Delete(model.Id).ShouldBeTrue();
        File.Exists(In("New.json.v1.bak")).ShouldBeFalse();
        library.Undo(model.Id).ShouldBeTrue();

        File.ReadAllBytes(In("New.json.v1.bak")).ShouldBe(before);
        File.Move(In("New.json.v1.bak"), In("Lone.json.v1.bak"));
        library.Create("Lone", "").Name
            .ShouldBe("Lone (2)", "a kept file has the name too, and is not to be written over");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void An_older_model_file_with_no_step_that_works_is_left_where_it_is_and_said(bool failing)
    {
        var made = Library().Create("Model 1a", "");
        Library().Change(made.Id, "Model 1a", "Esprit", "");
        var before = FolderState.Of(_folder);
        var library = new PointingModelLibrary(_folder, _clock)
        {
            Format = 2, Steps = failing ? [new Step(_ => throw new InvalidOperationException("no"))] : [],
        };
        var problems = new List<string>();
        var left = new List<string>();

        library.List(problems, left).ShouldBeEmpty();

        problems.ShouldBe([NotUpToDate]);
        left.ShouldBe([NotUpToDate]);
        library.NextName().ShouldBe("Model 1b");
        FolderState.Of(_folder).ShouldBe(before);
    }

    [Fact]
    public void A_model_a_newer_version_deleted_is_not_removed_after_thirty_days()
    {
        var folder = $"{_clock.Now.UtcDateTime:yyyyMMddHHmmss}-3f2a8c1e000000000000000000000001";
        FolderState.Put(In(Path.Combine("deleted", folder, "Model 1a.json")), NewerModel);
        FolderState.Put(In(Path.Combine("deleted", folder, "Model 1a.points.jsonl")), "a newer line\n");
        var before = FolderState.Of(_folder);

        Library().Deleted().ShouldBeEmpty();
        _clock.Now = _clock.Now.AddDays(31);
        Library().Deleted().ShouldBeEmpty();

        FolderState.Of(_folder).ShouldBe(before);
    }

    [Fact]
    public void A_newer_backup_beside_a_model_in_use_is_not_written_over_moved_or_removed()
    {
        var library = Library();
        var model = library.Create("Model 1a", "");
        FolderState.Put(In("Model 1a.json.bak"), NewerModel);
        string[] Backup() => FolderState.Of(_folder, name => name == "Model 1a.json.bak");
        var before = Backup().ShouldHaveSingleItem();

        library.Change(model.Id, "Model 1a", "Esprit", "");
        library.List().ShouldHaveSingleItem().Telescope.ShouldBe("Esprit");
        Backup().ShouldBe([before]);
        library.Change(model.Id, "Renamed", "Esprit", "");
        Backup().ShouldBe([before]);
        File.Exists(In("Renamed.json")).ShouldBeTrue();

        FolderState.Put(In("Renamed.json.bak"), NewerModel);
        library.Delete(model.Id).ShouldBeTrue();
        File.Exists(In("Renamed.json.bak")).ShouldBeTrue();
    }

    [Fact]
    public void A_newer_backup_in_the_folder_of_a_deleted_model_outlasts_the_undo()
    {
        var library = Library();
        var model = library.Create("A", "");
        library.Delete(model.Id);
        var folder = Directory.GetDirectories(In("deleted")).ShouldHaveSingleItem();
        FolderState.Put(Path.Combine(folder, "A.json.bak"), NewerModel);
        var before = FolderState.Of(folder, name => name == "A.json.bak").ShouldHaveSingleItem();

        library.Undo(model.Id).ShouldBeTrue();

        library.List().ShouldHaveSingleItem().Id.ShouldBe(model.Id);
        FolderState.Of(folder).ShouldBe([before]);
    }

    // The tries at a file another program holds, less the first: what the waits between them are counted as.
    private const int Waits = 9;

    private static FileStream HeldOpen(string path, FileShare share) =>
        new(path, FileMode.Open, FileAccess.Read, share);

    [Theory]
    [InlineData(FileShare.None)]
    [InlineData(FileShare.Delete)] // one that lets the file be moved
    public void A_model_file_another_program_holds_is_left_where_it_is_and_said_and_is_read_when_let_go(FileShare share)
    {
        var made = Library().Create("Model 1a", "Before");
        Library().Change(made.Id, "Model 1a", "Now", "");
        FolderState.Put(In("Model 1a.points.jsonl"), "a line\n");
        var before = NewerFiles();
        var waits = 0;
        var library = new PointingModelLibrary(_folder, _clock) { Wait = () => waits++ };
        var problems = new List<string>();
        var left = new List<string>();

        using (HeldOpen(In("Model 1a.json"), share))
        {
            library.List(problems, left).ShouldBeEmpty("the backup is not to be used in its place");
            library.NextName().ShouldBe("Model 1b");
            library.Create("Model 1a", "").Name.ShouldBe("Model 1a (2)");
            library.Delete(made.Id).ShouldBeFalse();
        }

        string[] said = ["The pointing model file Model 1a.json could not be read just now and is left as it is"];
        problems.ShouldBe(said);
        left.ShouldBe(said);
        waits.ShouldBe(Waits, "a file found held is not waited for again at every look");
        NewerFiles().ShouldBe(before);
        Directory.Exists(In("corrupt")).ShouldBeFalse();
        library.List().Single(m => m.Id == made.Id).Telescope.ShouldBe("Now");
    }

    [Theory]
    [InlineData(FileShare.None)]
    [InlineData(FileShare.Delete)]
    public void A_held_backup_of_a_missing_model_file_is_left_where_it_is_and_said(FileShare share)
    {
        var made = Library().Create("Model 1a", "");
        File.Move(In("Model 1a.json"), In("Model 1a.json.bak"));
        var before = FolderState.Of(_folder);
        var library = new PointingModelLibrary(_folder, _clock) { Wait = () => { } };
        var problems = new List<string>();

        using (HeldOpen(In("Model 1a.json.bak"), share)) library.List(problems).ShouldBeEmpty();

        problems.ShouldBe(
            ["The pointing model file Model 1a.json.bak could not be read just now and is left as it is"]);
        FolderState.Of(_folder).ShouldBe(before);
        library.List().ShouldHaveSingleItem().Id.ShouldBe(made.Id);
    }

    [Theory]
    [InlineData(FileShare.None)]
    [InlineData(FileShare.Delete)] // one that lets the folder be removed
    public void An_old_deleted_folder_with_a_file_another_program_holds_is_not_removed(FileShare share)
    {
        var folder = Path.Combine(
            "deleted", $"{_clock.Now.UtcDateTime:yyyyMMddHHmmss}-3f2a8c1e000000000000000000000001");
        var file = In(Path.Combine(folder, "Model 1a.json"));
        FolderState.Put(file, NewerModel);
        FolderState.Put(In(Path.Combine(folder, "Model 1a.points.jsonl")), "a newer line\n");
        var before = FolderState.Of(_folder);
        _clock.Now = _clock.Now.AddDays(31);
        var library = new PointingModelLibrary(_folder, _clock) { Wait = () => { } };

        using (HeldOpen(file, share)) library.Deleted().ShouldBeEmpty();

        FolderState.Of(_folder).ShouldBe(before);
    }

    // One that lets the file be read and not replaced, as this program's own copier does.
    [Theory]
    [InlineData("Model 1a.json")]
    [InlineData("Model 1a.json.bak")]
    public void An_edit_to_a_model_whose_file_is_being_read_waits_for_it_and_is_not_lost(string name)
    {
        var made = Library().Create("Model 1a", "Before");
        Library().Change(made.Id, "Model 1a", "Between", "");
        using var reader = HeldOpen(In(name), FileShare.Read);
        var waits = 0;
        var library = new PointingModelLibrary(_folder, _clock)
        {
            Wait = () =>
            {
                waits++;
                reader.Dispose();
            }
        };

        library.Change(made.Id, "Model 1a", "Now", "")!.Telescope.ShouldBe("Now");

        waits.ShouldBeGreaterThan(0);
        Library().List().ShouldHaveSingleItem().Telescope.ShouldBe("Now");
        File.Exists(In("Model 1a.json.tmp")).ShouldBeFalse();
    }

    [Fact]
    public void An_edit_to_a_model_whose_file_stays_open_elsewhere_is_kept_and_saved_when_it_is_tried_again()
    {
        var made = Library().Create("Model 1a", "Before");
        var waits = 0;
        var library = new PointingModelLibrary(_folder, _clock) { Wait = () => waits++ };

        using (HeldOpen(In("Model 1a.json"), FileShare.Read))
        {
            library.Change(made.Id, "Model 1a", "Now", "")!.Telescope.ShouldBe("Now");
            waits.ShouldBe(Waits);
            library.List().ShouldHaveSingleItem().Telescope.ShouldBe("Now");
            library.Unsaved.ShouldHaveSingleItem().Why.ShouldBe("another program holds Model 1a.json");
        }

        Library().List().ShouldHaveSingleItem().Telescope.ShouldBe("Before");
        File.Exists(In("Model 1a.json.tmp")).ShouldBeFalse();
        library.SaveUnsaved(patient: false);
        library.Unsaved.ShouldBeEmpty();
        Library().List().ShouldHaveSingleItem().Telescope.ShouldBe("Now");
    }

    [Theory]
    [InlineData(NewerModel)]
    [InlineData("""{ "SchemaVersion": 1, "Id": "3f2a8c1e-0000-0000-0000-000000000009", "Name": "Another" }""")]
    public void A_change_not_yet_saved_is_not_written_over_a_file_that_is_no_longer_the_models(string there)
    {
        var library = new PointingModelLibrary(_folder, _clock) { Wait = () => { } };
        var model = library.Create("Model 1a", "");
        using (HeldOpen(In("Model 1a.json"), FileShare.None)) library.Change(model.Id, "Model 1a", "Now", "");
        FolderState.Put(In("Model 1a.json"), there);
        var before = FolderState.Of(_folder);

        library.SaveUnsaved(patient: true);

        library.Unsaved.ShouldHaveSingleItem();
        FolderState.Of(_folder).ShouldBe(before);
    }

    [Fact]
    public void A_change_not_yet_saved_goes_with_the_model_when_it_is_deleted_and_brought_back()
    {
        var library = new PointingModelLibrary(_folder, _clock) { Wait = () => { } };
        var model = library.Create("Model 1a", "");
        using (HeldOpen(In("Model 1a.json"), FileShare.None)) library.Change(model.Id, "Model 1a", "Now", "");

        library.Delete(model.Id).ShouldBeTrue();
        library.Unsaved.ShouldBeEmpty();
        library.Undo(model.Id).ShouldBeTrue();

        Library().List().ShouldHaveSingleItem().Telescope.ShouldBe("Now");
    }

    [Fact]
    public void A_model_whose_file_is_taken_away_before_a_change_is_saved_is_written_again()
    {
        var library = new PointingModelLibrary(_folder, _clock) { Wait = () => { } };
        var model = library.Create("Model 1a", "");
        using (HeldOpen(In("Model 1a.json"), FileShare.None)) library.Change(model.Id, "Model 1a", "Now", "");
        File.Delete(In("Model 1a.json"));

        library.List().ShouldHaveSingleItem().Id.ShouldBe(model.Id);
        library.SaveUnsaved(patient: false);

        Library().List().ShouldHaveSingleItem().Telescope.ShouldBe("Now");
    }

    [Fact]
    public void A_model_whose_backup_another_program_holds_is_saved_but_not_moved()
    {
        var library = new PointingModelLibrary(_folder, _clock) { Wait = () => { } };
        var model = library.Create("Model 1a", "");
        // Newer, which cannot be known while it is held.
        FolderState.Put(In("Model 1a.json.bak"), NewerModel);
        FolderState.Put(In("Model 1a.points.jsonl"), "a line\n");
        string[] before;

        using (HeldOpen(In("Model 1a.json.bak"), FileShare.Delete))
        {
            library.Change(model.Id, "Model 1a", "Esprit", "")!.Telescope.ShouldBe("Esprit");
            before = [.. Directory.GetFileSystemEntries(_folder).Order()];
            Should.Throw<IOException>(() => library.Change(model.Id, "Other", "", ""));
            Should.Throw<IOException>(() => library.Delete(model.Id));
        }

        Directory.GetFiles(_folder).Order().ShouldBe(before.Where(File.Exists));
        File.ReadAllText(In("Model 1a.json.bak")).ShouldBe(NewerModel);
        library.List().ShouldHaveSingleItem().Telescope.ShouldBe("Esprit");
    }

    // One that lets a file be read lets the look at it succeed, and stops it only at the move itself.
    [Theory]
    [InlineData("Model 1a.json", true)]
    [InlineData("Model 1a.json", false)]
    [InlineData("Model 1a.points.jsonl", true)]
    [InlineData("Model 1a.points.jsonl", false)]
    public void A_rename_or_delete_refused_part_way_leaves_every_file_where_it_was(string held, bool rename)
    {
        var library = new PointingModelLibrary(_folder, _clock) { Wait = () => { } };
        var model = library.Create("Model 1a", "");
        library.Change(model.Id, "Model 1a", "Esprit", "");
        FolderState.Put(In("Model 1a.points.jsonl"), "a night's work\n");
        var before = Directory.GetFiles(_folder).Order().ToArray();

        using (HeldOpen(In(held), FileShare.Read))
        {
            if (rename) Should.Throw<IOException>(() => library.Change(model.Id, "Other", "", ""));
            else Should.Throw<IOException>(() => library.Delete(model.Id));
        }

        Directory.GetFiles(_folder).Order().ShouldBe(before);
        library.Deleted().ShouldBeEmpty();
        library.List().ShouldHaveSingleItem().Name.ShouldBe("Model 1a");
        library.Delete(model.Id).ShouldBeTrue();
        library.Undo(model.Id).ShouldBeTrue();
        File.ReadAllText(In("Model 1a.points.jsonl")).ShouldBe("a night's work\n");
    }

    [Fact]
    public void An_undo_refused_part_way_leaves_the_deleted_model_whole()
    {
        var library = new PointingModelLibrary(_folder, _clock) { Wait = () => { } };
        var model = library.Create("A", "");
        FolderState.Put(In("A.points.jsonl"), "a night's work\n");
        library.Delete(model.Id);
        var folder = Directory.GetDirectories(In("deleted")).ShouldHaveSingleItem();
        var before = FolderState.Of(_folder);

        using (HeldOpen(Path.Combine(folder, "A.json"), FileShare.Read))
            Should.Throw<IOException>(() => library.Undo(model.Id));

        FolderState.Of(_folder).ShouldBe(before);
        library.Undo(model.Id).ShouldBeTrue();
        File.ReadAllText(In("A.points.jsonl")).ShouldBe("a night's work\n");
    }

    // As the computer going off does it: nothing after it runs, and nothing is put back.
    private sealed class Stopped : Exception;

    private const string Night = "a night's work\n";

    // A model with every kind of file a model can have.
    private PointingModelInfo Whole(string name)
    {
        var library = Library();
        var model = library.Create(name, "");
        library.Change(model.Id, name, "Esprit", "");
        FolderState.Put(In(name + ".json.v1.bak"), "kept");
        FolderState.Put(In(name + ".points.jsonl"), Night);
        FolderState.Put(In(name + ".points.jsonl.bak"), "before a series was deleted\n");
        return model;
    }

    // A library that is stopped after so many steps of a move. False when the move had fewer.
    private bool StoppedAfter(int steps, Action<PointingModelLibrary> act)
    {
        var library = Library();
        var stopped = false;
        library.Moved = () =>
        {
            if (steps-- > 0) return;
            stopped = true;
            throw new Stopped();
        };
        try
        {
            act(library);
        }
        catch (Stopped)
        {
        }

        return stopped;
    }

    // What the next start makes of it: the model is there once, in use or to be brought back, with its syncs.
    private void IsWhole(Guid id, int step)
    {
        var library = Library();
        var listed = library.List();
        var deleted = library.Deleted();
        (listed.Count + deleted.Count).ShouldBe(1, $"stopped after step {step}");
        if (listed.Count == 1)
        {
            listed[0].Id.ShouldBe(id);
            listed[0].Telescope.ShouldBe("Esprit");
            File.ReadAllText(In(library.PointsFile(id))).ShouldBe(Night, $"stopped after step {step}");
            return;
        }

        var there = Path.Combine(
            Directory.GetFiles(In("deleted"), "*.json", SearchOption.AllDirectories).ShouldHaveSingleItem()[..^5]
            + ".points.jsonl");
        File.ReadAllText(there).ShouldBe(Night, $"stopped after step {step}");
    }

    [Fact]
    public void A_rename_stopped_at_any_step_leaves_the_model_with_all_its_syncs_and_can_be_made_again()
    {
        var step = 0;
        for (; ; step++)
        {
            var model = Whole("Mine");
            if (!StoppedAfter(step, l => l.Change(model.Id, "Renamed", "Esprit", ""))) break;

            IsWhole(model.Id, step);
            var library = Library();
            library.Change(model.Id, "Renamed", "Esprit", "")!.Name.ShouldBe("Renamed");
            File.ReadAllText(In("Renamed.points.jsonl")).ShouldBe(Night);
            IsWhole(model.Id, step);
            Directory.Delete(_folder, recursive: true);
        }

        step.ShouldBeGreaterThanOrEqualTo(6);
    }

    [Fact]
    public void A_delete_stopped_at_any_step_leaves_the_model_with_all_its_syncs_and_it_can_be_brought_back()
    {
        var step = 0;
        for (; ; step++)
        {
            var model = Whole("Mine");
            if (!StoppedAfter(step, l => l.Delete(model.Id))) break;

            IsWhole(model.Id, step);
            var library = Library();
            if (library.List().Count == 1) library.Delete(model.Id).ShouldBeTrue();
            library.Undo(model.Id).ShouldBeTrue();
            library.List().ShouldHaveSingleItem().Name.ShouldBe("Mine");
            IsWhole(model.Id, step);
            Directory.Delete(_folder, recursive: true);
        }

        step.ShouldBeGreaterThanOrEqualTo(6);
    }

    [Fact]
    public void An_undo_stopped_at_any_step_leaves_the_model_with_all_its_syncs_and_can_be_made_again()
    {
        var step = 0;
        for (; ; step++)
        {
            var model = Whole("Mine");
            Library().Delete(model.Id);
            if (!StoppedAfter(step, l => l.Undo(model.Id))) break;

            IsWhole(model.Id, step);
            var library = Library();
            if (library.List().Count == 0) library.Undo(model.Id).ShouldBeTrue();
            library.List().ShouldHaveSingleItem().Name.ShouldBe("Mine");
            IsWhole(model.Id, step);
            Directory.Delete(_folder, recursive: true);
        }

        step.ShouldBeGreaterThanOrEqualTo(6);
    }

    // As a build before 2026-12-26 could leave it, which moved the log first.
    [Fact]
    public void An_undo_that_finds_only_the_points_log_already_back_takes_its_own_name_and_the_log()
    {
        var model = Whole("Mine");
        Library().Delete(model.Id);
        var folder = Directory.GetDirectories(In("deleted")).ShouldHaveSingleItem();
        File.Move(Path.Combine(folder, "Mine.points.jsonl"), In("Mine.points.jsonl"));
        var library = Library();
        var lines = new List<string>();
        library.Report += lines.Add;

        library.Undo(model.Id).ShouldBeTrue();

        lines.ShouldBeEmpty();

        Library().List().ShouldHaveSingleItem().Name.ShouldBe("Mine");
        IsWhole(model.Id, 0);
    }

    [Fact]
    public void An_undo_does_not_take_the_spare_points_log_of_a_model_that_is_there()
    {
        var library = Library();
        var empty = library.Create("Mine", "");
        library.Delete(empty.Id);
        _clock.Now = _clock.Now.AddMinutes(1);
        var full = Whole("Mine");
        library.Change(full.Id, "Renamed", "Esprit", "");
        // As the rename leaves it when it is stopped before its last step.
        FolderState.Put(In("Mine.points.jsonl"), Night);
        var lines = new List<string>();
        library.Report += lines.Add;

        library.Undo(empty.Id).ShouldBeTrue();

        // Should it have been the model's own after all, the log says where it is.
        lines.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            l => l.ShouldStartWith("file|left|file=Mine.points.jsonl|"), l => l.ShouldContain("Renamed.points.jsonl"));
        library.List().Single(m => m.Id == empty.Id).Name.ShouldBe("Mine (2)");
        File.Exists(In(library.PointsFile(empty.Id))).ShouldBeFalse();
        File.ReadAllText(In(library.PointsFile(full.Id))).ShouldBe(Night);
    }

    [Fact]
    public void An_undo_takes_no_points_log_that_is_not_its_own()
    {
        var library = Library();
        var empty = library.Create("Mine", "");
        library.Delete(empty.Id);
        _clock.Now = _clock.Now.AddMinutes(1);
        var full = Whole("Mine");
        library.Delete(full.Id);
        // A spare copy, as a delete stopped before its last step leaves it.
        FolderState.Put(In("Mine.points.jsonl"), Night);

        library.Undo(empty.Id).ShouldBeTrue();

        var back = library.List().ShouldHaveSingleItem();
        back.Name.ShouldBe("Mine (2)");
        File.Exists(In(library.PointsFile(back.Id))).ShouldBeFalse();
        library.Undo(full.Id).ShouldBeTrue();
        File.ReadAllText(In(library.PointsFile(full.Id))).ShouldBe(Night);
    }

    [Fact]
    public void A_rename_does_not_write_over_a_points_log_with_other_syncs_in_it()
    {
        var model = Whole("Mine");
        FolderState.Put(In("Renamed.points.jsonl"), "another night\n");

        Library().Change(model.Id, "Renamed", "Esprit", "")!.Name.ShouldBe("Renamed (2)");

        File.ReadAllText(In("Renamed.points.jsonl")).ShouldBe("another night\n");
        IsWhole(model.Id, 0);
    }

    [Fact]
    public void A_rename_that_changes_only_capitals_keeps_the_points_log()
    {
        var model = Whole("Mine");

        Library().Change(model.Id, "MINE", "Esprit", "")!.Name.ShouldBe("MINE");

        IsWhole(model.Id, 0);
    }

    [Fact]
    public void A_deleted_folder_with_a_points_log_and_no_model_is_not_cleared_after_thirty_days()
    {
        var model = Whole("Mine");
        Library().Delete(model.Id);
        var folder = Directory.GetDirectories(In("deleted")).ShouldHaveSingleItem();
        File.Delete(Path.Combine(folder, "Mine.json"));
        _clock.Now = _clock.Now.AddDays(31);

        Library().Deleted().ShouldBeEmpty();

        File.ReadAllText(Path.Combine(folder, "Mine.points.jsonl")).ShouldBe(Night);
    }

    [Fact]
    public void A_copy_of_a_model_whose_points_log_cannot_be_read_is_refused_and_leaves_nothing()
    {
        var model = Whole("Mine");
        var before = FolderState.Of(_folder);
        var library = new PointingModelLibrary(_folder, _clock) { Wait = () => { } };

        using (HeldOpen(In("Mine.points.jsonl"), FileShare.None))
            Should.Throw<IOException>(() => library.Copy(model.Id, "Copy")).Message
                .ShouldBe("another program holds Mine.points.jsonl");

        FolderState.Of(_folder).ShouldBe(before);
        var copy = library.Copy(model.Id, "Copy")!;
        copy.Telescope.ShouldBe("Esprit");
        copy.Id.ShouldNotBe(model.Id);
        File.ReadAllText(In("Copy.points.jsonl")).ShouldBe(Night);
    }

    // A scanner that takes a file away puts it back: it was not read, so nothing is known against it.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_file_missing_at_the_look_and_back_a_moment_later_is_read_and_not_taken_for_damaged(bool saving)
    {
        var library = new PointingModelLibrary(_folder, _clock) { Wait = () => { } };
        var model = library.Create("Model 1a", "Older");
        // Its backup is not to be used in its place either.
        library.Change(model.Id, "Model 1a", "Before", "");
        if (saving)
            using (HeldOpen(In("Model 1a.json"), FileShare.None)) library.Change(model.Id, "Model 1a", "Now", "");
        File.Move(In("Model 1a.json"), In("away"));
        library.Looked = () =>
        {
            library.Looked = null;
            File.Move(In("away"), In("Model 1a.json"));
        };

        if (saving) library.SaveUnsaved(patient: false);
        else library.List();

        Directory.Exists(In("corrupt")).ShouldBeFalse();
        Library().List().ShouldHaveSingleItem().Telescope.ShouldBe(saving ? "Now" : "Before");
    }

    [Fact]
    public void Why_a_step_failed_is_in_the_log_once_for_each_load()
    {
        Library().Create("Model 1a", "");
        var lines = new List<string>();
        var library = new PointingModelLibrary(_folder, _clock)
        {
            Format = 2, Steps = [new Step(_ => throw new InvalidOperationException("the note is too long"))],
        };
        library.Report += lines.Add;

        library.List([]);
        library.NextName();

        lines.ShouldHaveSingleItem().ShouldContain("the note is too long");
        lines[0].ShouldStartWith("file|left|file=Model 1a.json|error=");
    }
}
