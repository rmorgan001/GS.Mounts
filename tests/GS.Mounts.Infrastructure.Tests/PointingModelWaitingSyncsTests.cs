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
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Pointing;
using GS.Mounts.Infrastructure.PointingModel;
using GS.Mounts.Infrastructure.Tests.Fakes;
using Shouldly;

namespace GS.Mounts.Infrastructure.Tests;

/// <summary>
/// What becomes of the syncs taken while another program holds the points log (spec section 10.3). They are the night's
/// work: each is written later, to the log of its own model, or is said to be lost. The log is held by the test and let
/// go by it; no test waits for a time.
/// </summary>
public sealed class PointingModelWaitingSyncsTests : IDisposable
{
    private const string Log = "Model 1a.points.jsonl";
    private const long Steps = 9_000_000;
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "gs-pmw-" + Guid.NewGuid().ToString("N"));
    private readonly List<PointingModelService> _services = [];
    private readonly AxisGeometry _geometry = new(new GeometryOptions(AlignmentMode.GermanPolar, 51.5));
    private readonly List<string> _warnings = [];
    private readonly List<string> _lost = [];
    private readonly List<string?> _mended = [];
    private FileStream? _holder;

    public void Dispose()
    {
        _holder?.Dispose();
        foreach (var service in _services)
        {
            service.Dispose();
            service.WorkerEnded(Limit);
        }

        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    private PointingModelService Connected(Action? wait = null, Guid? active = null, string? driver = null)
    {
        var service = Made(wait, active, driver);
        service.Connect(new AxisPosition(10, 20), false);
        return service;
    }

    private PointingModelService Made(Action? wait = null, Guid? active = null, string? driver = null)
    {
        var service = new PointingModelService(new PointingModelOptions
        {
            Slot = 1, Folder = _folder, Geometry = _geometry, StepsPerRevolution = [Steps, Steps], ActiveModel = active,
            DriverId = driver,
        }, TimeProvider.System) { HeldWait = wait ?? (() => { }), AnswerWait = TimeSpan.FromMinutes(5) };
        service.StorageWarning += (_, text) => _warnings.Add(text);
        service.StorageLost += (_, text) => _lost.Add(text);
        service.StorageMended += (_, still) => _mended.Add(still);
        _services.Add(service);
        return service;
    }

    private static Task Done(PointingModelService service) => service.Drain().WaitAsync(Limit);

    private static void End(PointingModelService service)
    {
        service.Disconnect(orderly: true);
        service.Dispose();
        service.WorkerEnded(Limit).ShouldBeTrue();
    }

    private async Task Sync(PointingModelService service, int count = 1)
    {
        Tell(service, count);
        await Done(service);
    }

    // As the pointing layer tells of a sync: both counters written, and then the capture.
    private void Tell(PointingModelService service, int count)
    {
        for (var i = 0; i < count; i++)
        {
            var at = new AxisPosition(10 + _syncs * 3, 20 + _syncs * 2);
            _syncs++;
            service.OnCounterWritten(null, Unmoved(Axis.Axis1, at.Axis1Degrees));
            service.OnCounterWritten(null, Unmoved(Axis.Axis2, at.Axis2Degrees));
            Capture(service, at);
        }
    }

    private void Capture(PointingModelService service, AxisPosition at)
    {
        var there = _geometry.ToEquatorial(_geometry.MountToApp(at), 6);
        service.OnSyncCaptured(null, new SyncCapture(
            DateTimeOffset.UtcNow, 6, there, there, at, at, PierSide.East, false, 0, 0, 0, 0));
    }

    private int _syncs;

    private static CounterWrite Unmoved(Axis axis, double degrees)
    {
        var steps = (long)Math.Round(degrees / 360 * Steps);
        return new CounterWrite(axis, steps, steps);
    }

    private string In(string name) => Path.Combine(_folder, name);

    private void Hold(string name = Log, FileShare share = FileShare.None) =>
        _holder = new FileStream(In(name), FileMode.Open, FileAccess.Read, share);

    private void LetGo() => _holder?.Dispose();

    private int OnDisk(string name = Log) =>
        new PointingModelStorage(_folder) { PointsFile = name }.LoadPoints([]).Count;

    [Fact]
    public async Task The_last_sync_of_the_night_is_written_at_the_end_though_the_log_was_held_as_it_was_taken()
    {
        var service = Connected();
        await Sync(service, 3);
        Hold();
        await Sync(service);
        LetGo();

        End(service);

        OnDisk().ShouldBe(4);
        _warnings.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_log_let_go_only_while_the_disconnect_waits_for_it_gets_its_syncs()
    {
        var service = Connected(LetGo);
        await Sync(service, 3);
        Hold();
        await Sync(service);

        End(service);

        OnDisk().ShouldBe(4);
        _warnings.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_sync_that_waits_is_written_with_the_mounts_next_saved_position_and_needs_no_later_sync()
    {
        var service = Connected();
        await Sync(service);
        Hold();
        await Sync(service);
        LetGo();

        service.Observe(new AxisPosition(10.1, 20));
        await Done(service);

        OnDisk().ShouldBe(2);
    }

    [Fact]
    public async Task Syncs_that_cannot_be_written_even_at_the_end_are_said_to_be_lost_with_how_many_and_whose()
    {
        var service = Connected();
        await Sync(service);
        Hold();
        await Sync(service, 2);

        End(service);

        _warnings.ShouldBeEmpty();
        _lost.ShouldHaveSingleItem().ShouldBe(
            "The last 2 syncs of the pointing model Model 1a could not be saved and are lost: another program holds "
            + Log);
        LetGo();
        OnDisk().ShouldBe(1);
    }

    [Fact]
    public async Task A_model_renamed_with_a_sync_waiting_has_all_its_syncs_under_the_new_name()
    {
        var service = Connected(LetGo);
        await Sync(service, 3);
        Hold();
        await Sync(service);

        await service.ChangeModel(service.Result!.ModelId, "Esprit", "", "");
        await Sync(service);

        OnDisk("Esprit.points.jsonl").ShouldBe(5);
        File.Exists(In(Log)).ShouldBeFalse();
    }

    [Fact]
    public async Task A_model_deleted_and_brought_back_with_a_sync_waiting_has_all_its_syncs()
    {
        var service = Connected(LetGo);
        var model = service.Result!.ModelId;
        await Sync(service, 3);
        Hold();
        await Sync(service);

        await service.DeleteModel(model);
        await service.UndoDelete(model);

        OnDisk().ShouldBe(4);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_rename_or_delete_is_refused_while_a_waiting_sync_cannot_be_written_and_the_sync_is_kept(
        bool rename)
    {
        var service = Connected();
        var model = service.Result!.ModelId;
        await Sync(service);
        // One that lets everything be done to the log but writing: the log itself could be moved.
        Hold(share: FileShare.Read | FileShare.Delete);
        await Sync(service);

        (await Should.ThrowAsync<InvalidOperationException>(
                () => rename ? service.ChangeModel(model, "Esprit", "", "") : service.DeleteModel(model)))
            .Message.ShouldEndWith(": another program holds " + Log);

        service.Result!.Models.ShouldHaveSingleItem().Name.ShouldBe("Model 1a");
        LetGo();
        End(service);
        OnDisk().ShouldBe(2);
    }

    [Fact]
    public async Task An_edit_that_keeps_the_name_is_made_while_a_sync_waits()
    {
        var service = Connected();
        await Sync(service);
        Hold();
        await Sync(service);

        await service.ChangeModel(service.Result!.ModelId, "Model 1a", "Esprit", "");

        service.Result!.Models.ShouldHaveSingleItem().Telescope.ShouldBe("Esprit");
        service.Result.Measurements.ShouldBe(2);
    }

    [Fact]
    public async Task An_exported_model_and_a_copy_have_the_syncs_that_were_waiting()
    {
        var service = Connected(LetGo);
        var model = service.Result!.ModelId;
        await Sync(service);
        Hold();
        await Sync(service);

        var contents = (await service.Export(model))!.Value.Contents;
        Hold();
        await Sync(service);
        _ = service.CopyModel(model, "Copy");
        await Done(service);

        contents.Split("\"FrameId\"").Length.ShouldBe(3, "two measurements");
        OnDisk("Copy.points.jsonl").ShouldBe(3);
    }

    [Fact]
    public async Task A_model_left_with_a_sync_waiting_and_chosen_again_has_it_and_it_goes_to_that_models_log()
    {
        var service = Connected();
        var first = service.Result!.ModelId;
        await Sync(service);
        Hold(share: FileShare.Read);
        await Sync(service);

        _ = service.CreateModel("Second", "");
        await Sync(service);
        _ = service.SelectModel(first);
        await Done(service);

        service.Result!.ModelId.ShouldBe(first);
        service.Result.Measurements.ShouldBe(2);
        LetGo();
        End(service);
        OnDisk().ShouldBe(2);
        OnDisk("Second.points.jsonl").ShouldBe(1);
    }

    // The connection before, still at work, has no more to say of the files than what is lost: that something is mended
    // would end what the new connection has told of them.
    [Fact]
    public async Task Syncs_still_waiting_when_the_next_connection_takes_the_folder_are_said_to_be_lost()
    {
        var service = Connected();
        await Sync(service);
        Hold(share: FileShare.Read);
        for (var i = 0; i < 3; i++) await Sync(service);
        _warnings.ShouldHaveSingleItem().ShouldStartWith("The last syncs of the pointing model Model 1a are in use");

        var next = Connected();
        service.Observe(new AxisPosition(10.1, 20));
        service.WorkerEnded(Limit).ShouldBeTrue();

        _lost.ShouldHaveSingleItem().ShouldStartWith(
            "The last 3 syncs of the pointing model Model 1a could not be saved and are lost: ");
        _mended.ShouldBeEmpty();
        GC.KeepAlive(next);
    }

    // One alert carries what is lost, and a second text would take the place of the first there.
    [Fact]
    public async Task Syncs_lost_and_a_request_not_done_are_told_together()
    {
        var service = Connected();
        await Sync(service);
        Hold(share: FileShare.Read);
        await Sync(service, 2);
        var free = Busy(service);
        service.AnswerWait = TimeSpan.Zero;
        await Should.ThrowAsync<TimeoutException>(
            () => service.ChangeModel(service.Result!.ModelId, "Model 1a", "Esprit", ""));

        var next = Connected();
        free.Set();
        service.WorkerEnded(Limit).ShouldBeTrue();

        var said = _lost.ShouldHaveSingleItem();
        said.ShouldStartWith("The last 2 syncs of the pointing model Model 1a could not be saved and are lost: ");
        said.ShouldEndWith(". What was last asked of the pointing model was not done: the mount had connected again. "
                           + "Ask for it again");
        GC.KeepAlive(next);
    }

    // Taken behind a long fit, and never come to: the next connection has the folder. Those before the fit are on the
    // disk, or waiting for a log that is held.
    [Theory]
    [InlineData(1, false)]
    [InlineData(3, false)]
    [InlineData(3, true)]
    public async Task Syncs_still_queued_when_the_next_connection_takes_the_folder_are_said_to_be_lost(
        int queued, bool waiting)
    {
        var service = Connected();
        await Sync(service);
        if (waiting)
        {
            Hold(share: FileShare.Read);
            await Sync(service, 2);
        }
        var free = Busy(service);
        Tell(service, queued);

        var next = Connected();
        free.Set();
        service.WorkerEnded(Limit).ShouldBeTrue();

        var what = queued == 1 ? "1 sync" : $"{queued} syncs";
        var were = queued == 1 ? "was" : "were";
        var said = $"{what} taken while the pointing model Model 1a was still busy {were} not recorded and "
                   + $"{(queued == 1 ? "is" : "are")} lost: the mount had connected again";
        if (waiting)
            _lost.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
                l => l.ShouldStartWith("The last 2 syncs of the pointing model Model 1a could not be saved and are lost"),
                l => l.ShouldEndWith(". " + said));
        else _lost.ShouldHaveSingleItem().ShouldBe(said);
        LetGo();
        OnDisk().ShouldBe(1);
        GC.KeepAlive(next);
    }

    // The one the worker is at, held just before it is recorded or just after, with another behind it.
    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 1)]
    public async Task The_sync_being_dealt_with_is_said_to_be_lost_only_if_it_was_not_yet_recorded(
        bool recorded, int lost)
    {
        var service = Connected();
        await Sync(service);
        using var at = new ManualResetEventSlim();
        using var free = new ManualResetEventSlim();
        void Held()
        {
            if (at.IsSet) return;
            at.Set();
            free.Wait(TimeSpan.FromMinutes(2));
        }

        if (recorded) service.ResultChanged += (_, _) => Held();
        else service.Detail += (_, line) =>
        {
            if (line.StartsWith("measurement|id=", StringComparison.Ordinal)) Held();
        };
        Tell(service, 2);
        at.Wait(Limit).ShouldBeTrue();

        var next = Connected();
        free.Set();
        service.WorkerEnded(Limit).ShouldBeTrue();

        _lost.ShouldHaveSingleItem().ShouldStartWith(lost == 1 ? "1 sync taken" : $"{lost} syncs taken");
        OnDisk().ShouldBe(3 - lost);
        GC.KeepAlive(next);
    }

    // A sync that was dealt with is not counted, whatever became of it, and with none queued there is nothing to say.
    [Theory]
    [InlineData(true)]
    [InlineData(false)] // the user has asked that none be recorded
    public async Task With_no_sync_queued_that_would_be_recorded_none_is_said_to_be_lost(bool recording)
    {
        var service = Connected();
        await Sync(service, 2);
        service.Configure(options => options with { RecordMeasurements = recording });
        await Done(service);
        var free = Busy(service);
        if (recording) service.Observe(new AxisPosition(10.1, 20));
        else Tell(service, 2);

        var next = Connected();
        free.Set();
        service.WorkerEnded(Limit).ShouldBeTrue();

        _lost.ShouldBeEmpty();
        GC.KeepAlive(next);
    }

    // The files take so long to read that the mount is connected without waiting for them, and the start is still at
    // them when the next connection takes the folder. The alert of the first said that the model has these syncs.
    [Theory]
    [InlineData(true)]
    [InlineData(false)] // the user has asked that none be recorded
    public void Syncs_taken_while_the_model_was_still_starting_are_said_to_be_lost(bool recording)
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(In("frame.json"), "{ torn"); // said between two reads of the folder
        using var at = new ManualResetEventSlim();
        using var free = new ManualResetEventSlim();
        var service = Made();
        service.Configure(options => options with { RecordMeasurements = recording });
        service.ConnectWait = TimeSpan.Zero;
        service.Notice += (_, text) =>
        {
            if (!text.StartsWith("The saved pointing frame was not usable", StringComparison.Ordinal)) return;
            at.Set();
            free.Wait(TimeSpan.FromMinutes(2));
        };
        service.Connect(new AxisPosition(10, 20), false);
        _warnings.ShouldHaveSingleItem().ShouldContain("has the syncs taken until then");
        at.Wait(Limit).ShouldBeTrue();
        Tell(service, 3);

        var next = Connected();
        free.Set();
        service.WorkerEnded(Limit).ShouldBeTrue();

        if (recording)
            _lost.ShouldHaveSingleItem().ShouldBe("3 syncs taken while the pointing model was still starting were not "
                                                  + "recorded and are lost: the mount had connected again");
        else _lost.ShouldBeEmpty();
        service.Result.ShouldBeNull();
        GC.KeepAlive(next);
    }

    // As a sync at which one of the counters was not written, or was written unseen: it is never recorded.
    [Theory]
    [InlineData(false)]
    [InlineData(true)] // at the first one a write failed
    public async Task A_queued_sync_whose_counter_writes_were_not_seen_is_not_counted_as_lost(bool failed)
    {
        var service = Connected();
        await Sync(service);
        var free = Busy(service);
        if (failed)
        {
            service.OnCounterWritten(null, Unmoved(Axis.Axis1, 10));
            service.OnCounterWritten(null, Unmoved(Axis.Axis2, 20));
            service.OnCounterWriteFailed(null, Axis.Axis2);
        }
        Capture(service, new AxisPosition(10, 20));
        Tell(service, 2);

        var next = Connected();
        free.Set();
        service.WorkerEnded(Limit).ShouldBeTrue();

        _lost.ShouldHaveSingleItem().ShouldStartWith("2 syncs taken while the pointing model Model 1a was still busy");
        GC.KeepAlive(next);
    }

    // The recording is turned off or on behind the fit too, and syncs come before and after that.
    [Theory]
    [InlineData(true, "1 sync")]
    [InlineData(false, "2 syncs")]
    public async Task Queued_syncs_are_counted_by_the_recording_there_was_to_be_when_they_were_come_to(
        bool first, string said)
    {
        var service = Connected();
        service.Configure(options => options with { RecordMeasurements = first });
        await Done(service);
        var free = Busy(service);
        Tell(service, 1);
        service.Configure(options => options with { RecordMeasurements = !first });
        Tell(service, 2);

        var next = Connected();
        free.Set();
        service.WorkerEnded(Limit).ShouldBeTrue();

        _lost.ShouldHaveSingleItem().ShouldStartWith(said + " taken while the pointing model Model 1a was still busy");
        GC.KeepAlive(next);
    }

    // They would have gone to another model than the one in use, and which one is not known until it has been read.
    [Fact]
    public async Task Syncs_queued_behind_a_change_of_model_are_said_to_be_lost_with_no_model_named()
    {
        var service = Connected();
        await Sync(service);
        var free = Busy(service);
        var made = service.CreateModel("Other", "");
        Tell(service, 2);

        var next = Connected();
        free.Set();
        service.WorkerEnded(Limit).ShouldBeTrue();

        await Should.ThrowAsync<InvalidOperationException>(() => made);
        _lost.ShouldHaveSingleItem().ShouldBe("2 syncs taken while the pointing model was still busy were not recorded "
                                              + "and are lost: the mount had connected again");
        GC.KeepAlive(next);
    }

    // The model was made on another mount, so none is recorded until the user says that it is for this one too, or
    // chooses another.
    [Theory]
    [InlineData("nothing")]
    [InlineData("use with this mount")]
    [InlineData("another model")]
    public async Task Syncs_with_a_model_of_another_mount_are_lost_only_behind_what_would_have_had_them_recorded(
        string asked)
    {
        var first = Connected(driver: "One");
        await Sync(first);
        End(first);
        var service = Connected(driver: "Two");
        await Done(service);
        service.Result!.MountDiffers.ShouldNotBeEmpty();
        var free = Busy(service);
        Task? made = null;
        if (asked == "use with this mount") service.UseWithThisMount();
        if (asked == "another model") made = service.CreateModel("Other", "");
        Tell(service, 2);

        var next = Connected(driver: "Two");
        free.Set();
        service.WorkerEnded(Limit).ShouldBeTrue();

        if (made is not null) await Should.ThrowAsync<InvalidOperationException>(() => made);
        if (asked == "nothing") _lost.ShouldBeEmpty();
        else _lost.ShouldHaveSingleItem().ShouldStartWith("2 syncs taken while the pointing model "
            + (made is null ? "Model 1a was" : "was"));
        GC.KeepAlive(next);
    }

    // The worker held at a piece of work until it is let go, so that what is posted meanwhile is done as one run.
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

    // Takes a sync, with what comes before it, in one run: the log is then tried exactly once.
    private async Task OneTry(PointingModelService service, Action? before = null)
    {
        var free = Busy(service);
        before?.Invoke();
        var taken = Sync(service);
        free.Set();
        await taken;
    }

    [Fact]
    public async Task With_two_models_waiting_the_alert_names_each_from_its_own_third_try_until_it_is_written()
    {
        const string second = "Second.points.jsonl";
        var service = Connected();
        await Sync(service);
        Hold(share: FileShare.Read);
        await OneTry(service);
        await OneTry(service);
        _warnings.ShouldBeEmpty();
        // A folder with the name of its log keeps the second model's from being written, from the first sync on.
        Directory.CreateDirectory(In(second));

        await OneTry(service, () => _ = service.CreateModel("Second", ""));

        _warnings.ShouldHaveSingleItem().ShouldContain("Model 1a");
        _warnings[0].ShouldNotContain("Second", Case.Sensitive, "it has been tried once");

        await OneTry(service);
        await OneTry(service);
        _warnings.Count.ShouldBe(2);
        _warnings[1].ShouldContain("Model 1a");
        _warnings[1].ShouldContain("Second");
        _mended.ShouldBeEmpty();

        LetGo();
        await OneTry(service);
        var still = _mended.ShouldHaveSingleItem().ShouldNotBeNull();
        still.ShouldContain("Second");
        still.ShouldNotContain("Model 1a");
        _warnings.Count.ShouldBe(2);

        Directory.Delete(In(second));
        await OneTry(service);
        _mended[1].ShouldBeNull();
        End(service);
        OnDisk().ShouldBe(3);
        OnDisk(second).ShouldBe(5);
    }

    private sealed class Stopped : Exception;

    // A rename stopped as the computer went off, after the files were moved and before the name was saved: the file has
    // the new name and the model the old one. The next change of anything puts the file right, and so moves it.
    private Guid RenamedInPart()
    {
        var library = new PointingModelLibrary(_folder, TimeProvider.System) { Moved = () => throw new Stopped() };
        var model = library.Create("Mine", "");
        Should.Throw<Stopped>(() => library.Change(model.Id, "Renamed", "", ""));
        File.Exists(In("Renamed.json")).ShouldBeTrue();
        return model.Id;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_change_that_moves_a_models_files_though_its_name_is_kept_leaves_no_waiting_sync_behind(
        bool letGo)
    {
        const string log = "Renamed.points.jsonl";
        var model = RenamedInPart();
        var service = Connected(active: model);
        await Sync(service);
        Hold(log, FileShare.Read | FileShare.Delete);
        await Sync(service);
        _ = service.CreateModel("Second", "");
        await Done(service);

        if (letGo) LetGo();
        var change = service.ChangeModel(model, "Mine", "Esprit", "");
        if (letGo) await change;
        else
            (await Should.ThrowAsync<InvalidOperationException>(() => change)).Message
                .ShouldBe("The pointing model Mine was not changed: another program holds " + log);
        LetGo();
        End(service);

        OnDisk(letGo ? "Mine.points.jsonl" : log).ShouldBe(2);
        File.Exists(In(letGo ? log : "Mine.points.jsonl")).ShouldBeFalse();
    }

    // Whether or not it is the model in use, what waits follows its file.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_line_that_waits_goes_to_the_log_as_it_is_called_when_it_is_written(bool inUse)
    {
        var model = Guid.NewGuid();
        var storage = new PointingModelStorage(_folder) { Written = () => throw new IOException("The disk is full") };
        storage.Use(model, "Old.points.jsonl");
        storage.Append(Record(1)).ShouldBeFalse();
        storage.Written = null;

        if (inUse) storage.Use(model, "New.points.jsonl");
        else
        {
            storage.Use(Guid.NewGuid(), "Other.points.jsonl");
            storage.Renamed(model, "New.points.jsonl");
        }

        storage.Flush(patient: false).ShouldBeTrue();
        OnDisk("New.points.jsonl").ShouldBe(1);
        OnDisk("Old.points.jsonl").ShouldBe(0);
    }

    // A write refused part way, as by a full disk, is taken back: tried again, it would leave the syncs there twice.
    [Fact]
    public void Lines_written_in_part_are_not_there_twice_after_the_next_try()
    {
        var storage = new PointingModelStorage(_folder);
        var fail = true;
        storage.Written = () =>
        {
            if (fail) throw new IOException("The disk is full");
        };
        storage.Append(Record(1)).ShouldBeFalse();
        storage.Append(Record(2)).ShouldBeFalse();
        fail = false;

        storage.Flush(patient: false).ShouldBeTrue();

        new PointingModelStorage(_folder).LoadPoints([]).Select(r => r.HourAngle).ShouldBe([1, 2]);
    }

    private static MeasurementRecord Record(double hourAngle) =>
        new() { Id = Guid.NewGuid(), FrameId = Guid.NewGuid(), HourAngle = hourAngle };
}
