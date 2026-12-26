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

    private PointingModelService Connected(Action? wait = null, Guid? active = null)
    {
        var service = new PointingModelService(new PointingModelOptions
        {
            Slot = 1, Folder = _folder, Geometry = _geometry, StepsPerRevolution = [Steps, Steps], ActiveModel = active,
        }, TimeProvider.System) { HeldWait = wait ?? (() => { }), AnswerWait = TimeSpan.FromMinutes(5) };
        service.StorageWarning += (_, text) => _warnings.Add(text);
        service.StorageLost += (_, text) => _lost.Add(text);
        service.StorageMended += (_, still) => _mended.Add(still);
        _services.Add(service);
        service.Connect(new AxisPosition(10, 20), false);
        return service;
    }

    private static Task Done(PointingModelService service) => service.Drain().WaitAsync(Limit);

    private static void End(PointingModelService service)
    {
        service.Disconnect(orderly: true);
        service.Dispose();
        service.WorkerEnded(Limit).ShouldBeTrue();
    }

    // As the pointing layer tells of a sync: both counters written, and then the capture.
    private async Task Sync(PointingModelService service, int count = 1)
    {
        for (var i = 0; i < count; i++)
        {
            var at = new AxisPosition(10 + _syncs * 3, 20 + _syncs * 2);
            _syncs++;
            var there = _geometry.ToEquatorial(_geometry.MountToApp(at), 6);
            service.OnCounterWritten(null, Unmoved(Axis.Axis1, at.Axis1Degrees));
            service.OnCounterWritten(null, Unmoved(Axis.Axis2, at.Axis2Degrees));
            service.OnSyncCaptured(null, new SyncCapture(
                DateTimeOffset.UtcNow, 6, there, there, at, at, PierSide.East, false, 0, 0, 0, 0));
        }

        await Done(service);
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
