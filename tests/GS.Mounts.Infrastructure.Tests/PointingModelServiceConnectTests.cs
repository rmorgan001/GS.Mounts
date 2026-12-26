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

/// <summary>The connect rules of the pointing model's service (spec section 3.3) and the worker around them.</summary>
public sealed class PointingModelServiceConnectTests : IDisposable
{
    private const long Steps = 9_000_000;
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "gs-pms-" + Guid.NewGuid().ToString("N"));
    private readonly List<PointingModelService> _services = [];
    private readonly AxisPosition _park = new(10, 20);

    public void Dispose()
    {
        foreach (var service in _services) service.Dispose();
        try
        {
            if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private PointingModelService Service(bool permanent = false, long steps = Steps)
    {
        var service = new PointingModelService(new PointingModelOptions
        {
            Slot = 1,
            Folder = _folder,
            Geometry = new AxisGeometry(new GeometryOptions(AlignmentMode.GermanPolar, 51.5)),
            StepsPerRevolution = [steps, steps],
            PermanentPier = permanent,
        }, TimeProvider.System);
        _services.Add(service);
        return service;
    }

    private static FrameIntegrity Integrity(PointingModelService service) => service.Result!.Integrity;

    private string SavedFlag() => System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(_folder, "frame.json")))
        .RootElement.GetProperty("CleanExit").GetBoolean().ToString();

    [Fact]
    public void The_first_connect_starts_a_valid_frame_and_saves_it_with_the_clean_exit_flag_clear()
    {
        var service = Service();

        service.Connect(_park, controllerLostPower: false);

        service.Result.ShouldNotBeNull();
        Integrity(service).ShouldBe(FrameIntegrity.Valid);
        SavedFlag().ShouldBe("False");
    }

    [Fact]
    public void A_parked_powered_mount_reconnects_to_the_same_valid_frame()
    {
        var first = Service();
        first.Connect(_park, false);
        var id = first.Result!.FrameId;
        first.Disconnect(orderly: true);
        first.Dispose();

        var second = Service();
        second.Connect(_park, controllerLostPower: false);

        second.Result!.FrameId.ShouldBe(id);
        Integrity(second).ShouldBe(FrameIntegrity.Valid);
        SavedFlag().ShouldBe("False"); // cleared again before connect returned
    }

    [Theory]
    [InlineData(true, null, 0.0)]   // the driver does not say whether power was lost
    [InlineData(false, false, 0.0)] // the process was killed or the mount not left in order
    [InlineData(true, false, 1.0)]  // the counts moved while disconnected
    public void A_reconnect_that_cannot_be_shown_to_continue_is_uncertain(bool orderly, bool? lostPower, double movedDegrees)
    {
        var first = Service();
        first.Connect(_park, false);
        var id = first.Result!.FrameId;
        first.Disconnect(orderly);
        first.Dispose();

        var second = Service();
        second.Connect(new AxisPosition(_park.Axis1Degrees + movedDegrees, _park.Axis2Degrees), lostPower);

        second.Result!.FrameId.ShouldBe(id);
        Integrity(second).ShouldBe(FrameIntegrity.Uncertain);
    }

    [Fact]
    public void Power_lost_on_a_portable_setup_starts_a_new_frame()
    {
        var first = Service();
        first.Connect(_park, false);
        var id = first.Result!.FrameId;
        first.Disconnect(true);
        first.Dispose();

        var second = Service();
        var notices = new List<string>();
        second.Notice += (_, text) => notices.Add(text);
        second.Connect(new AxisPosition(0, 0), controllerLostPower: true);

        second.Result!.FrameId.ShouldNotBe(id);
        Integrity(second).ShouldBe(FrameIntegrity.Valid);
        notices.ShouldContain(n => n.Contains("powerLoss"));
    }

    [Fact]
    public void Power_lost_on_a_permanent_pier_keeps_the_frame_but_uncertain_and_adds_no_motion()
    {
        var first = Service(permanent: true);
        first.Connect(_park, false);
        var id = first.Result!.FrameId;
        first.Disconnect(true);
        first.Dispose();

        var second = Service(permanent: true);
        second.Connect(new AxisPosition(0, 0), controllerLostPower: true);

        second.Result!.FrameId.ShouldBe(id);
        Integrity(second).ShouldBe(FrameIntegrity.Uncertain);
        new PointingModelStorage(_folder).LoadFrame(out _)!.Raw.ShouldBe([(long)(10.0 / 360 * Steps), (long)(20.0 / 360 * Steps)]);
    }

    [Fact]
    public void A_change_of_steps_per_revolution_starts_a_new_frame()
    {
        var first = Service();
        first.Connect(_park, false);
        var id = first.Result!.FrameId;
        first.Disconnect(true);
        first.Dispose();

        var second = Service(steps: Steps * 2);
        second.Connect(_park, false);

        second.Result!.FrameId.ShouldNotBe(id);
    }

    [Fact]
    public async Task A_new_setup_starts_a_new_frame_and_a_configuration_change_does_too()
    {
        var service = Service();
        service.Connect(_park, false);
        var first = service.Result!.FrameId;

        service.NewSetup();
        await service.Drain().WaitAsync(TimeSpan.FromSeconds(30));
        var second = service.Result!.FrameId;
        service.ConfigurationChanged();
        await service.Drain().WaitAsync(TimeSpan.FromSeconds(30));

        second.ShouldNotBe(first);
        service.Result!.FrameId.ShouldNotBe(second);
    }

    [Fact]
    public void The_worker_runs_below_normal_priority_on_its_own_named_thread()
    {
        var service = Service();
        string? name = null;
        ThreadPriority? priority = null;
        service.Notice += (_, _) => { };
        service.ResultChanged += (_, _) =>
        {
            name = Thread.CurrentThread.Name;
            priority = Thread.CurrentThread.Priority;
        };

        service.Connect(_park, false);

        name.ShouldBe("PointingModel-1");
        priority.ShouldBe(ThreadPriority.BelowNormal);
    }

    [Fact]
    public async Task A_jump_in_the_position_that_no_counter_write_explains_makes_the_frame_uncertain_once()
    {
        var service = Service();
        var notices = new List<string>();
        service.Notice += (_, text) => notices.Add(text);
        service.Connect(_park, false);
        service.Observe(new AxisPosition(10.1, 20));

        service.PositionJumped(new AxisPosition(40, 20));
        service.PositionJumped(new AxisPosition(41, 20));
        await service.Drain().WaitAsync(TimeSpan.FromSeconds(30));

        Integrity(service).ShouldBe(FrameIntegrity.Uncertain);
        notices.Count(n => n.StartsWith("RateTest|")).ShouldBe(1);
    }

    [Fact]
    public async Task A_jump_is_taken_into_the_raw_position_so_that_the_reads_after_it_do_not_jump_again()
    {
        var service = Service();
        service.Connect(_park, false);

        service.PositionJumped(new AxisPosition(40, 20));
        service.Observe(new AxisPosition(40.01, 20));
        await service.Drain().WaitAsync(TimeSpan.FromSeconds(30));

        service.Result!.Integrity.ShouldBe(FrameIntegrity.Uncertain);
    }

    [Fact]
    public async Task A_jump_before_connect_is_ignored()
    {
        var service = Service();

        service.PositionJumped(new AxisPosition(40, 20));
        await service.Drain().WaitAsync(TimeSpan.FromSeconds(30));

        service.Result.ShouldBeNull();
    }

    [Fact]
    public async Task Events_before_connect_are_ignored_and_a_dispose_is_safe_twice()
    {
        var service = Service();
        service.Observe(_park);
        await service.Drain().WaitAsync(TimeSpan.FromSeconds(30));

        service.Result.ShouldBeNull();
        service.Dispose();
        service.Dispose();
    }

    [Fact]
    public void A_worker_still_busy_when_the_dispose_stops_waiting_finishes_what_is_queued()
    {
        var service = Service();
        service.Connect(_park, false);
        service.StopWait = TimeSpan.Zero;
        using var busy = new ManualResetEventSlim();
        using var free = new ManualResetEventSlim();
        using var last = new ManualResetEventSlim();
        // The worker is held as a long fit would hold it, with a disconnect and one more event queued behind it.
        service.Configure(options =>
        {
            busy.Set();
            free.Wait(TimeSpan.FromSeconds(60));
            return options;
        });
        busy.Wait(TimeSpan.FromSeconds(30)).ShouldBeTrue("the worker did not take the event that holds it");
        service.Disconnect(orderly: true);
        service.Configure(options =>
        {
            last.Set();
            return options;
        });

        service.Dispose(); // gives up waiting at once, with the worker still held
        Should.NotThrow(() => service.Observe(_park));
        free.Set();

        last.Wait(TimeSpan.FromSeconds(30)).ShouldBeTrue("the worker did not go on after the dispose");
        SavedFlag().ShouldBe("True");
    }

    [Fact]
    public async Task After_a_dispose_events_are_ignored_and_a_question_is_told_the_service_is_gone()
    {
        var service = Service();
        service.Connect(_park, false);
        service.Dispose();

        Should.NotThrow(() => service.Observe(_park));
        Should.NotThrow(() => service.PositionJumped(_park));
        Should.NotThrow(() => service.NewSetup());
        Should.NotThrow(() => service.Disconnect(orderly: true));
        Should.Throw<ObjectDisposedException>(() => service.Connect(_park, false));
        await Should.ThrowAsync<ObjectDisposedException>(() => service.Measurements());
        await Should.ThrowAsync<ObjectDisposedException>(() => service.Export(Guid.NewGuid()));
        await Should.ThrowAsync<ObjectDisposedException>(() => service.Drain());
    }

    [Fact]
    public void A_dispose_made_from_one_of_the_services_own_events_does_not_wait_for_the_worker()
    {
        var service = Service();
        service.Connect(_park, false);
        // Far longer than the test waits: a pass is never this wait running out.
        service.StopWait = TimeSpan.FromMinutes(5);
        using var disposed = new ManualResetEventSlim();
        // The events are raised on the worker, which would be waiting for itself to end.
        service.ModelChanged += (_, _) =>
        {
            service.Dispose();
            disposed.Set();
        };

        _ = service.CreateModel("Second", "");

        disposed.Wait(TimeSpan.FromSeconds(30)).ShouldBeTrue("the worker waited for itself to end");
    }

    [Fact]
    public void A_dispose_does_not_throw_while_events_are_still_coming_in()
    {
        // The worker let go of the queue while Dispose was still closing it, and Dispose threw. It takes events inside
        // the queue's own add at that instant, where no signal can hold one, so it is tried many times over with many
        // threads let go together: most runs of this test threw in some go before the fix.
        const int goes = 60;
        const int posters = 16;
        // No more than this from each thread, so that what is queued is bounded however slow the computer is. Left to
        // post until told to stop, on two processors they queued millions before the dispose, which then waited its
        // whole ten seconds for the worker in every go.
        const int each = 1000;
        var limit = TimeSpan.FromSeconds(30);
        for (var go = 0; go < goes; go++)
        {
            var service = Service();
            service.Connect(_park, false);
            using var start = new ManualResetEventSlim();
            var posted = 0;
            var threads = Enumerable.Range(0, posters).Select(_ => new Thread(() =>
            {
                start.Wait();
                for (var i = 0; i < each; i++)
                {
                    service.Observe(_park);
                    Interlocked.Increment(ref posted);
                }
            }) { IsBackground = true }).ToArray();
            foreach (var thread in threads) thread.Start();
            start.Set();
            try
            {
                SpinWait.SpinUntil(() => Volatile.Read(ref posted) >= posters, limit)
                    .ShouldBeTrue("the events did not start coming in");
                Should.NotThrow(service.Dispose, $"go {go}");
            }
            finally
            {
                foreach (var thread in threads) thread.Join();
            }
        }
    }

    // A mount connects without the model when its service's connect throws (MountConnection.FollowPointingSwitch).
    [Fact]
    public void With_a_frame_file_in_a_newer_format_the_mount_connects_without_the_model()
    {
        FolderState.Put(Path.Combine(_folder, "frame.json"), """{ "SchemaVersion": 2, "Raw": { "ra": 1 } }""");
        var before = FolderState.Of(_folder);
        var service = Service();
        var warnings = new List<string>();
        service.StorageWarning += (_, text) => warnings.Add(text);

        Should.Throw<AggregateException>(() => service.Connect(_park, false))
            .GetBaseException().ShouldBeOfType<PointingModelFilesLeftException>().Message
            .ShouldBe("The pointing frame was written by a newer version of GS.Mounts and is left as it is");
        warnings.ShouldBe(["The pointing frame was written by a newer version of GS.Mounts and is left as it is. "
                           + "The mount is connected without its pointing model"]);
        service.Result.ShouldBeNull();
        // What the connection does next, and all else that could save a frame or a model.
        service.Observe(new AxisPosition(11, 20));
        service.NewSetup();
        _ = service.CreateModel("New", "");
        service.Retire();
        service.Disconnect(orderly: true);
        service.Dispose();

        service.WorkerEnded(TimeSpan.FromSeconds(30)).ShouldBeTrue();
        FolderState.Of(_folder).ShouldBe(before);
    }

    [Fact]
    public async Task A_newer_model_file_is_warned_of_once_at_each_load_and_the_mount_gets_a_model_beside_it()
    {
        FolderState.Put(Path.Combine(_folder, "Model 1a.json"), """{ "SchemaVersion": 2, "Name": 5 }""");
        FolderState.Put(Path.Combine(_folder, "Other.json"), """{ "SchemaVersion": 3 }""");
        string[] Newer() => FolderState.Of(_folder, name => name is "Model 1a.json" or "Other.json");
        var before = Newer();
        var service = Service();
        var warnings = new List<string>();
        service.StorageWarning += (_, text) => warnings.Add(text);

        service.Connect(_park, false);
        service.Observe(new AxisPosition(11, 20));
        _ = service.ChangeModel(service.Result!.ModelId, "Model 1a", "Esprit", "");
        await service.Drain().WaitAsync(TimeSpan.FromSeconds(30));

        warnings.ShouldBe([
            "The pointing model file Model 1a.json was written by a newer version of GS.Mounts and is left as it is. "
            + "The pointing model file Other.json was written by a newer version of GS.Mounts and is left as it is. "
            + "The pointing model in use is a new, empty one, Model 1b",
        ]);
        service.Result!.Models.ShouldHaveSingleItem().Name.ShouldBe("Model 1a (2)");
        Newer().ShouldBe(before);

        File.Delete(Path.Combine(_folder, "Model 1a.json"));
        File.Delete(Path.Combine(_folder, "Other.json"));
        _ = service.CreateModel("Second", ""); // loads
        await service.Drain().WaitAsync(TimeSpan.FromSeconds(30));
        warnings.Count.ShouldBe(1, "a load that finds none has nothing to say");
    }

    [Theory]
    [InlineData(FileShare.None)]
    [InlineData(FileShare.Delete)]
    public void With_a_frame_another_program_holds_the_mount_connects_without_the_model_and_the_next_connect_has_it(
        FileShare share)
    {
        var first = Service();
        first.Connect(_park, false);
        var id = first.Result!.FrameId;
        first.Disconnect(orderly: true);
        first.Dispose();
        first.WorkerEnded(TimeSpan.FromSeconds(30)).ShouldBeTrue();
        var before = FolderState.Of(_folder);
        var service = Service();
        service.HeldWait = () => { };
        var warnings = new List<string>();
        service.StorageWarning += (_, text) => warnings.Add(text);

        using (new FileStream(Path.Combine(_folder, "frame.json"), FileMode.Open, FileAccess.Read, share))
        {
            Should.Throw<AggregateException>(() => service.Connect(_park, false));
            service.Dispose();
            service.WorkerEnded(TimeSpan.FromSeconds(30)).ShouldBeTrue();
        }

        warnings.ShouldBe([
            "The pointing frame could not be read just now and is left as it is. The mount is connected without its "
            + "pointing model. Connect it again once no other program holds the file",
        ]);
        FolderState.Of(_folder).ShouldBe(before);
        var next = Service();
        next.Connect(_park, controllerLostPower: false);
        next.Result!.FrameId.ShouldBe(id);
        Integrity(next).ShouldBe(FrameIntegrity.Valid);
    }
}
