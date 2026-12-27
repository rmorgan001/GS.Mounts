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
using System.Text.Json.Nodes;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Core.Domain;
using GS.Mounts.Infrastructure.PointingModel;
using GS.Mounts.Infrastructure.Tests.Fakes;
using Shouldly;

namespace GS.Mounts.Infrastructure.Tests;

/// <summary>The files of the pointing model (spec section 10): atomic frame state and an append-only points log.</summary>
public sealed class PointingModelStorageTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "gs-pm-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
            else if (File.Exists(_folder)) File.Delete(_folder);
        }
        catch (IOException)
        {
        }
    }

    private static FrameState State(long raw = 5) => new()
    {
        FrameId = Guid.NewGuid(),
        Raw = [raw, 6],
        LastCount = [7, 8],
        StepsPerRevolution = [9_000_000, 9_000_000],
        Modulus = [1 << 24, 1 << 24],
        StartedUtc = DateTimeOffset.UnixEpoch,
    };

    private static MeasurementRecord Record(Guid frame, double h = 0.5) => new()
    {
        Id = Guid.NewGuid(),
        FrameId = frame,
        Utc = DateTimeOffset.UnixEpoch,
        HourAngle = h,
        Declination = 0.3,
        DeltaHourAngle = 1e-5,
        DeltaDeclination = -2e-5,
        UncertaintyArcsec = 10,
        Client = new EquatorialCoordinates(5, 20),
        Topocentric = new EquatorialCoordinates(5.1, 20.1),
    };

    [Fact]
    public void A_frame_saved_is_loaded_the_same()
    {
        var storage = new PointingModelStorage(_folder);
        var state = State();

        storage.SaveFrame(state).ShouldBeTrue();

        var loaded = new PointingModelStorage(_folder).LoadFrame(out var problem);
        problem.ShouldBeNull();
        loaded.ShouldNotBeNull();
        loaded.FrameId.ShouldBe(state.FrameId);
        loaded.Raw.ShouldBe([5, 6]);
    }

    [Fact]
    public void A_second_save_keeps_the_first_as_a_backup()
    {
        var storage = new PointingModelStorage(_folder);
        storage.SaveFrame(State(1));
        storage.SaveFrame(State(2));

        File.Exists(Path.Combine(_folder, "frame.json.bak")).ShouldBeTrue();
        File.Exists(Path.Combine(_folder, "frame.json.tmp")).ShouldBeFalse();
    }

    [Fact]
    public void A_truncated_frame_file_loads_from_the_backup_and_the_damaged_one_is_kept()
    {
        var storage = new PointingModelStorage(_folder);
        var first = State(1);
        storage.SaveFrame(first);
        storage.SaveFrame(State(2));
        File.WriteAllText(Path.Combine(_folder, "frame.json"), "{\"SchemaVersion\":1,\"FrameId\":\"abc");

        var loaded = new PointingModelStorage(_folder).LoadFrame(out var problem);

        loaded.ShouldNotBeNull();
        loaded.FrameId.ShouldBe(first.FrameId);
        problem.ShouldNotBeNull();
        Directory.GetFiles(Path.Combine(_folder, "corrupt")).Length.ShouldBe(1);
    }

    [Fact]
    public void A_frame_file_that_is_not_a_valid_frame_is_moved_aside_and_nothing_loads()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(Path.Combine(_folder, "frame.json"), "{\"SchemaVersion\":1,\"FrameId\":\"\"}");

        var loaded = new PointingModelStorage(_folder).LoadFrame(out var problem);

        loaded.ShouldBeNull();
        problem.ShouldNotBeNull();
        File.Exists(Path.Combine(_folder, "frame.json")).ShouldBeFalse();
        Directory.GetFiles(Path.Combine(_folder, "corrupt")).ShouldHaveSingleItem();
    }

    [Fact]
    public void No_files_is_no_frame_and_no_problem()
    {
        new PointingModelStorage(_folder).LoadFrame(out var problem).ShouldBeNull();
        problem.ShouldBeNull();
    }

    [Fact]
    public void Appended_measurements_are_read_back_in_order()
    {
        var storage = new PointingModelStorage(_folder);
        var frame = Guid.NewGuid();
        storage.Append(Record(frame, 0.1));
        storage.Append(Record(frame, 0.2));

        var notes = new List<string>();
        var back = new PointingModelStorage(_folder).LoadPoints(notes);

        back.Select(r => r.HourAngle).ShouldBe([0.1, 0.2]);
        back[0].Topocentric.ShouldBe(new EquatorialCoordinates(5.1, 20.1));
        notes.ShouldBeEmpty();
    }

    [Fact]
    public void The_settings_on_the_cards_back_become_the_options_the_service_runs_on()
    {
        var options = PointingModelSettingsMap.Apply(
            new PointingModelOptions { Slot = 1, Folder = _folder, Geometry = null!, StepsPerRevolution = [1, 1] },
            new GS.Mounts.Abstractions.Settings.PointingModelSettings
            {
                RecordMeasurements = false, UncertaintyArcsec = 25, SystematicFloorArcsec = 30, PriorWidthArcmin = 20, GrossLimitArcmin = 5, OutlierScales = 3,
                PolarMeasurements = 8, PolarHourAngleHours = 2, PolarPredictionArcsec = 90,
                MeasurementCount = 15, MeasurementPerSide = 4, MeasurementHourAngleHours = 5, MeasurementDeclinationDegrees = 50,
                MeasurementResidualArcsec = 80, MeasurementPredictionArcsec = 70,
            });

        options.RecordMeasurements.ShouldBeFalse();
        options.DefaultSigmaArcsec.ShouldBe(25);
        options.Fit.SystematicFloorArcsec.ShouldBe(30);
        options.Fit.PriorCh.SigmaArcsec.ShouldBe(1200);
        options.Fit.PriorNp.SigmaArcsec.ShouldBe(1200);
        options.Outliers.GrossArcsec.ShouldBe(300);
        options.Outliers.OutlierScales.ShouldBe(3);
        (options.PolarTrust.MinMeasurements, options.PolarTrust.MinHourAngleSpan, options.PolarTrust.MaxPredictionRmsArcsec)
            .ShouldBe((8, 2 * Math.PI / 12, 90));
        (options.MeasurementTrust.MinMeasurements, options.MeasurementTrust.MinPerPierSide, options.MeasurementTrust.MinDeclinationSpan)
            .ShouldBe((15, 4, 50));
        (options.MeasurementTrust.MinHourAngleSpan, options.MeasurementTrust.MaxRmsArcsec, options.MeasurementTrust.MaxPredictionRmsArcsec)
            .ShouldBe((5 * Math.PI / 12, 80, 70));
    }

    [Fact]
    public void A_later_line_that_changes_an_earlier_one_is_folded_into_it_and_the_last_change_wins()
    {
        var storage = new PointingModelStorage(_folder);
        var frame = Guid.NewGuid();
        var first = Record(frame, 0.1);
        var second = Record(frame, 0.2);
        storage.Append(first);
        storage.Append(second);
        storage.Append(new MeasurementRecord { Id = Guid.NewGuid(), FrameId = frame, Changes = first.Id, Inclusion = Inclusion.Gross });
        storage.Append(new MeasurementRecord { Id = Guid.NewGuid(), FrameId = frame, Changes = first.Id, Inclusion = Inclusion.Included, Pinned = true });
        storage.Append(new MeasurementRecord { Id = Guid.NewGuid(), FrameId = frame, Changes = Guid.NewGuid(), Inclusion = Inclusion.User });

        var back = new PointingModelStorage(_folder).LoadPoints([]);

        back.Count.ShouldBe(2, "a change is not a measurement, and one for a record that is not there is dropped");
        back[0].Inclusion.ShouldBe(Inclusion.Included);
        back[0].Pinned.ShouldBeTrue();
        back[1].Pinned.ShouldBeFalse();
    }

    [Fact]
    public void A_last_line_cut_short_by_a_crash_is_dropped_with_a_note()
    {
        var storage = new PointingModelStorage(_folder);
        storage.Append(Record(Guid.NewGuid()));
        File.AppendAllText(Path.Combine(_folder, "points.jsonl"), "{\"Id\":\"3f2a");

        var notes = new List<string>();
        var back = new PointingModelStorage(_folder).LoadPoints(notes);

        back.Count.ShouldBe(1);
        notes.ShouldHaveSingleItem().ShouldContain("last line");
    }

    [Fact]
    public void The_sync_after_a_line_cut_short_is_not_lost_with_it()
    {
        new PointingModelStorage(_folder).Append(Record(Guid.NewGuid()));
        File.AppendAllText(Path.Combine(_folder, "points.jsonl"), "{\"Id\":\"3f2a");
        var next = Record(Guid.NewGuid());

        new PointingModelStorage(_folder).Append(next);
        var back = new PointingModelStorage(_folder).LoadPoints([]);

        back.Count.ShouldBe(2);
        back[1].Id.ShouldBe(next.Id);
    }

    [Fact]
    public void A_record_with_a_number_that_is_not_finite_is_dropped()
    {
        var storage = new PointingModelStorage(_folder);
        storage.Append(Record(Guid.NewGuid()));
        storage.Append(Record(Guid.NewGuid(), double.NaN)).ShouldBeFalse();
        File.AppendAllText(Path.Combine(_folder, "points.jsonl"), "{\"Id\":\"3f2a8c1e-0000-0000-0000-000000000001\",\"HourAngle\":\"NaN\"}\n");

        var notes = new List<string>();
        var back = new PointingModelStorage(_folder).LoadPoints(notes);

        back.Count.ShouldBe(1);
        notes.Count.ShouldBe(1);
    }

    [Fact]
    public void A_write_that_fails_keeps_its_line_for_the_next_append_and_counts_the_failures()
    {
        File.WriteAllText(_folder, "in the way"); // the folder cannot be created over a file
        var storage = new PointingModelStorage(_folder);
        var frame = Guid.NewGuid();

        storage.Append(Record(frame, 0.1)).ShouldBeFalse();
        storage.Append(Record(frame, 0.2)).ShouldBeFalse();
        storage.Failures.ShouldBe(2);
        storage.LastError.ShouldNotBeNull();

        File.Delete(_folder);
        storage.Append(Record(frame, 0.3)).ShouldBeTrue();

        storage.Failures.ShouldBe(0);
        new PointingModelStorage(_folder).LoadPoints([]).Select(r => r.HourAngle).ShouldBe([0.1, 0.2, 0.3]);
    }

    [Fact]
    public void A_failed_frame_save_leaves_the_previous_file_alone()
    {
        var storage = new PointingModelStorage(_folder);
        var first = State(1);
        storage.SaveFrame(first);
        File.SetAttributes(Path.Combine(_folder, "frame.json"), FileAttributes.ReadOnly);
        try
        {
            storage.SaveFrame(State(2)).ShouldBeFalse();

            new PointingModelStorage(_folder).LoadFrame(out _)!.FrameId.ShouldBe(first.FrameId);
        }
        finally
        {
            File.SetAttributes(Path.Combine(_folder, "frame.json"), FileAttributes.Normal);
        }
    }

    private const string NewerFrame = """{ "SchemaVersion": 2, "FrameId": "another shape", "Raw": { "ra": 1 } }""";
    private const string LeftFrame =
        "The pointing frame was written by a newer version of GS.Mounts and is left as it is";

    private string Frame => Path.Combine(_folder, "frame.json");

    private sealed class Step(Action<JsonObject> apply) : ISettingsMigration
    {
        public int From => 1;
        public void Apply(JsonObject root) => apply(root);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)] // a backup this build could read
    public void A_frame_file_in_a_newer_format_is_left_where_it_is_and_nothing_is_saved_over_it(bool olderBackup)
    {
        if (olderBackup)
        {
            new PointingModelStorage(_folder).SaveFrame(State(1));
            File.Move(Frame, Frame + ".bak");
        }

        FolderState.Put(Frame, NewerFrame);
        var before = FolderState.Of(_folder);
        var storage = new PointingModelStorage(_folder);

        storage.LoadFrame(out var problem).ShouldBeNull();
        problem.ShouldBe(LeftFrame);
        storage.FrameIsNewer.ShouldBeTrue();
        storage.SaveFrame(State(2)).ShouldBeFalse();

        FolderState.Of(_folder).ShouldBe(before);
    }

    [Fact]
    public void A_newer_backup_of_a_damaged_frame_is_left_where_it_is_and_no_frame_is_saved()
    {
        FolderState.Put(Frame, "{ not json");
        FolderState.Put(Frame + ".bak", NewerFrame);
        var before = FolderState.Of(_folder, name => name == "frame.json.bak");
        var storage = new PointingModelStorage(_folder);

        storage.LoadFrame(out _).ShouldBeNull();
        storage.FrameIsNewer.ShouldBeTrue();
        storage.SaveFrame(State()).ShouldBeFalse();

        File.Exists(Frame).ShouldBeFalse();
        FolderState.Of(_folder, name => name.StartsWith("frame", StringComparison.Ordinal)).ShouldBe(before);
    }

    [Theory]
    [InlineData(false)] // gone
    [InlineData(true)]  // one this build can read in its place
    public void Frames_are_saved_again_only_after_a_load_finds_no_newer_frame(bool replaced)
    {
        FolderState.Put(Frame, NewerFrame);
        var storage = new PointingModelStorage(_folder);
        storage.LoadFrame(out _);
        File.Delete(Frame);
        if (replaced) new PointingModelStorage(_folder).SaveFrame(State(1)).ShouldBeTrue();

        storage.SaveFrame(State(2)).ShouldBeFalse("nothing has been loaded since");
        storage.FrameIsNewer.ShouldBeTrue();
        (storage.LoadFrame(out var problem) is not null).ShouldBe(replaced);

        problem.ShouldBeNull();
        storage.FrameIsNewer.ShouldBeFalse();
        storage.SaveFrame(State(3)).ShouldBeTrue();
    }

    [Fact]
    public void A_newer_frame_no_load_has_seen_is_not_saved_over()
    {
        FolderState.Put(Frame, NewerFrame);
        var before = FolderState.Of(_folder);
        var storage = new PointingModelStorage(_folder);

        storage.SaveFrame(State()).ShouldBeFalse();

        storage.FrameIsNewer.ShouldBeTrue();
        FolderState.Of(_folder).ShouldBe(before);
    }

    [Fact]
    public void A_newer_backup_beside_a_frame_in_use_is_not_written_over()
    {
        var storage = new PointingModelStorage(_folder);
        storage.SaveFrame(State(1));
        FolderState.Put(Frame + ".bak", NewerFrame);
        var before = FolderState.Of(_folder, name => name == "frame.json.bak");

        storage.SaveFrame(State(2)).ShouldBeTrue();

        storage.LoadFrame(out _)!.Raw.ShouldBe([2, 6]);
        FolderState.Of(_folder, name => name == "frame.json.bak").ShouldBe(before);
    }

    [Fact]
    public void An_older_frame_is_brought_up_to_date_when_there_is_a_step()
    {
        new PointingModelStorage(_folder).SaveFrame(State());
        var before = File.ReadAllBytes(Frame);
        var storage = new PointingModelStorage(_folder)
        {
            Format = 2, Steps = [new Step(root => root["StartReason"] = "stepped")],
        };

        var loaded = storage.LoadFrame(out var problem);

        problem.ShouldBeNull();
        (loaded!.SchemaVersion, loaded.StartReason).ShouldBe((2, "stepped"));
        File.ReadAllBytes(Frame + ".v1.bak").ShouldBe(before);
        storage.SaveFrame(State(9)).ShouldBeTrue();
        JsonNode.Parse(File.ReadAllText(Frame))!["SchemaVersion"]!.GetValue<int>().ShouldBe(2);
        storage.LoadFrame(out _)!.Raw.ShouldBe([9, 6]);
    }

    [Fact]
    public void An_older_frame_with_no_step_is_left_where_it_is_and_nothing_is_saved_over_it()
    {
        new PointingModelStorage(_folder).SaveFrame(State());
        var before = FolderState.Of(_folder);
        var storage = new PointingModelStorage(_folder) { Format = 2 };

        storage.LoadFrame(out var problem).ShouldBeNull();
        problem.ShouldBe("The pointing frame could not be brought up to date and is left as it is");
        storage.FrameIsNewer.ShouldBeFalse();
        storage.SaveFrame(State(2)).ShouldBeFalse();

        FolderState.Of(_folder).ShouldBe(before);
    }

    [Theory]
    [InlineData(FileShare.None, false)]
    [InlineData(FileShare.Delete, false)] // one that lets the file be moved
    [InlineData(FileShare.None, true)]
    [InlineData(FileShare.Delete, true)]
    public void A_frame_another_program_holds_is_left_where_it_is_and_is_read_when_let_go(FileShare share, bool backup)
    {
        // Either the frame, with a backup of another beside it, or the backup alone.
        var saved = State(2);
        new PointingModelStorage(_folder).SaveFrame(State(1));
        new PointingModelStorage(_folder).SaveFrame(saved);
        if (backup) File.Move(Frame, Frame + ".bak", overwrite: true);
        var before = FolderState.Of(_folder);
        var waits = 0;
        var storage = new PointingModelStorage(_folder) { Wait = () => waits++ };

        using (new FileStream(backup ? Frame + ".bak" : Frame, FileMode.Open, FileAccess.Read, share))
        {
            storage.LoadFrame(out var problem).ShouldBeNull("the backup is not to be used in its place");
            problem.ShouldBe("The pointing frame could not be read just now and is left as it is");
            storage.FrameLeft.ShouldBe(problem);
            storage.FrameIsNewer.ShouldBeFalse("it is not known to be");
            storage.SaveFrame(State(3)).ShouldBeFalse();
        }

        waits.ShouldBe(9);
        storage.SaveFrame(State(3)).ShouldBeFalse("nothing has been loaded since");
        FolderState.Of(_folder).ShouldBe(before);
        storage.LoadFrame(out var none)!.FrameId.ShouldBe(saved.FrameId);
        none.ShouldBeNull();
        storage.SaveFrame(State(4)).ShouldBeTrue();
    }

    [Fact]
    public void Why_a_step_for_the_frame_failed_is_in_the_log()
    {
        new PointingModelStorage(_folder).SaveFrame(State());
        var lines = new List<string>();
        var storage = new PointingModelStorage(_folder)
        {
            Format = 2, Steps = [new Step(_ => throw new InvalidOperationException("no such axis"))],
        };
        storage.Report += lines.Add;

        storage.LoadFrame(out _).ShouldBeNull();

        lines.ShouldHaveSingleItem().ShouldContain("no such axis");
        lines[0].ShouldStartWith("file|left|file=frame.json|error=");
    }

    [Fact]
    public void A_sync_that_is_in_the_log_twice_counts_once_and_a_change_made_to_it_stands()
    {
        const string log = "points.jsonl";
        var storage = new PointingModelStorage(_folder);
        var (first, second) = (Sync(), Sync());
        storage.Append(first).ShouldBeTrue();
        var line = File.ReadAllText(Path.Combine(_folder, log));
        storage.Append(first with { Id = Guid.NewGuid(), Changes = first.Id, Pinned = true }).ShouldBeTrue();
        storage.Append(second).ShouldBeTrue();
        File.AppendAllText(Path.Combine(_folder, log), line);

        var read = storage.LoadPoints([]);

        read.Select(r => (r.Id, r.Pinned)).ShouldBe([(first.Id, true), (second.Id, false)]);

        static MeasurementRecord Sync() => new() { Id = Guid.NewGuid(), FrameId = Guid.NewGuid() };
    }
}
