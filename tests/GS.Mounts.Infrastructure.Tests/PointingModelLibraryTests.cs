using GS.Mounts.Infrastructure.PointingModel;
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
    public void A_mount_with_no_model_gets_a_first_one()
    {
        var model = Library().Active(null);

        model.Name.ShouldBe("Model 1");
        Library().List().ShouldHaveSingleItem().Id.ShouldBe(model.Id);
        File.Exists(In("Model 1.json")).ShouldBeTrue();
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
}
