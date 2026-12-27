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
using Shouldly;

namespace GS.Mounts.Infrastructure.Tests;

/// <summary>
/// A mount's folder when the service of the connection before is still at work in it: its worker outlasted the wait
/// of its dispose, and the mount has connected again. Each worker here is held by a signal, never by a time.
/// </summary>
public sealed class PointingModelTwoServicesTests : IDisposable
{
    private const long Steps = 9_000_000;
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);
    // How long a held worker stays held if the test fails before letting it go: no thread is left held for good.
    private static readonly TimeSpan HeldAtMost = TimeSpan.FromSeconds(60);
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "gs-pm2-" + Guid.NewGuid().ToString("N"));
    private readonly List<PointingModelService> _services = [];
    private readonly List<ManualResetEventSlim> _holds = [];
    private readonly AxisPosition _park = new(10, 20);

    public void Dispose()
    {
        foreach (var hold in _holds) hold.Set();
        foreach (var service in _services)
        {
            service.Dispose();
            service.WorkerEnded(Limit);
        }

        try
        {
            if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private PointingModelService Service()
    {
        var service = new PointingModelService(new PointingModelOptions
        {
            Slot = 1,
            Folder = _folder,
            Geometry = new AxisGeometry(new GeometryOptions(AlignmentMode.GermanPolar, 51.5)),
            StepsPerRevolution = [Steps, Steps],
        }, TimeProvider.System);
        _services.Add(service);
        return service;
    }

    // Holds the service's worker in one event, as a long fit would, until the signal returned is set.
    private ManualResetEventSlim Hold(PointingModelService service)
    {
        var busy = new ManualResetEventSlim();
        var free = new ManualResetEventSlim();
        _holds.Add(free);
        service.Configure(options =>
        {
            busy.Set();
            free.Wait(HeldAtMost);
            return options;
        });
        busy.Wait(Limit).ShouldBeTrue("the worker did not take the event that holds it");
        return free;
    }

    // A service whose worker is held and whose dispose has given up waiting for it, as after a disconnect during a
    // long fit. What is queued behind the hold is made by the caller before this returns.
    private (PointingModelService Service, ManualResetEventSlim Free) Outlasting(Action<PointingModelService> queued)
    {
        var service = Service();
        service.Connect(_park, controllerLostPower: false);
        service.StopWait = TimeSpan.Zero;
        var free = Hold(service);
        queued(service);
        service.Dispose();
        return (service, free);
    }

    // Read only with every worker idle or ended: a save swaps the file in, and for a moment there is none of the name.
    private FrameState SavedFrame() => new PointingModelStorage(_folder).LoadFrame(out _).ShouldNotBeNull();

    // Polls for something that a worker thread brings about.
    private static void Until(Func<bool> reached, string what) =>
        SpinWait.SpinUntil(reached, Limit).ShouldBeTrue($"Waited for {what}");

    [Fact]
    public async Task A_worker_that_outlasted_its_dispose_does_not_save_its_frame_over_that_of_the_next_connection()
    {
        var notices = new List<string>();
        var given = new List<string>();
        using var ranOn = new ManualResetEventSlim();
        // The disconnect waits behind the long fit, with its save of the frame as left in order, and one more event
        // behind that.
        var (first, free) = Outlasting(service =>
        {
            service.Notice += (_, text) =>
            {
                lock (notices) notices.Add(text);
            };
            service.WorkGivenUp += (_, text) =>
            {
                lock (given) given.Add(text);
            };
            service.Disconnect(orderly: true);
            service.Configure(options =>
            {
                ranOn.Set();
                return options;
            });
        });

        var second = Service();
        second.Connect(new AxisPosition(40, 20), controllerLostPower: false);
        second.NewSetup();
        await second.Drain().WaitAsync(Limit);
        var current = second.Result!.FrameId;
        SavedFrame().FrameId.ShouldBe(current);

        free.Set();
        first.WorkerEnded(Limit).ShouldBeTrue("the first worker did not end");

        // The frame of the mount as it is connected now, and not marked as left in order while it is in use.
        var saved = SavedFrame();
        saved.FrameId.ShouldBe(current, "the worker of the connection before saved its frame over the present one");
        saved.CleanExit.ShouldBeFalse();
        // It ended at the first thing it would have written, and said so once: as work given up, which the server
        // logs as a warning, and not as an ordinary line.
        ranOn.IsSet.ShouldBeFalse("the worker went on to what was queued behind the save");
        lock (given) given.Count(n => n.Contains("stopped with work unsaved")).ShouldBe(1);
        lock (notices) notices.ShouldNotContain(n => n.Contains("stopped with work unsaved"));
        Should.NotThrow(() => first.Observe(_park));
        await Should.ThrowAsync<ObjectDisposedException>(() => first.Drain());
    }

    [Fact]
    public void A_worker_that_outlasted_its_dispose_does_not_rename_the_model_the_next_connection_is_using()
    {
        var model = Guid.Empty;
        // A change of the model's name waits behind the long fit: it renames the model's files.
        var (first, free) = Outlasting(service =>
        {
            model = service.Result!.ModelId;
            _ = service.ChangeModel(model, "Renamed", "", "");
        });

        var second = Service();
        second.Connect(_park, controllerLostPower: false);
        second.Result!.ModelId.ShouldBe(model);

        free.Set();
        first.WorkerEnded(Limit).ShouldBeTrue("the first worker did not end");

        // The second service appends its syncs to the log it found at connect. Renamed under it, they would go to a
        // log that no model has.
        var models = new PointingModelLibrary(_folder, TimeProvider.System).List();
        models.ShouldHaveSingleItem().Name.ShouldBe("Model 1a");
        File.Exists(Path.Combine(_folder, "Model 1a.json")).ShouldBeTrue();
    }

    [Fact]
    public void A_worker_that_outlasted_its_dispose_and_is_not_followed_by_a_connection_saves_as_before()
    {
        var (first, free) = Outlasting(service => service.Disconnect(orderly: true));

        free.Set();
        first.WorkerEnded(Limit).ShouldBeTrue("the first worker did not end");

        SavedFrame().CleanExit.ShouldBeTrue();
    }

    // A service whose worker is held in the middle of a save of the frame: the save fails, as the test has the
    // temporary file open, and the worker is held where the storage reports the failure, with the write not yet ended.
    private (PointingModelService Service, ManualResetEventSlim Free, Func<bool> LoadedByThen) HeldInASave(
        ManualResetEventSlim nextLoaded)
    {
        var service = Service();
        service.Connect(_park, controllerLostPower: false);
        service.StopWait = TimeSpan.Zero;
        var inWrite = new ManualResetEventSlim();
        var free = new ManualResetEventSlim();
        _holds.Add(free);
        var loaded = false;
        service.Detail += (_, line) =>
        {
            if (!line.StartsWith("file|write|failed", StringComparison.Ordinal)) return;
            inWrite.Set();
            free.Wait(HeldAtMost);
            // Read as the write ends, before the folder can change hands.
            Volatile.Write(ref loaded, nextLoaded.IsSet);
        };
        var temporary = Path.Combine(_folder, "frame.json.tmp");
        using (new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            service.Disconnect(orderly: true);
            inWrite.Wait(Limit).ShouldBeTrue("the worker did not come to the save");
        }

        service.Dispose();
        return (service, free, () => Volatile.Read(ref loaded));
    }

    [Fact]
    public async Task A_connect_made_while_the_service_before_is_in_the_middle_of_a_save_waits_for_the_save_to_end()
    {
        using var secondLoaded = new ManualResetEventSlim();
        var (held, free, loadedByThen) = HeldInASave(secondLoaded);
        var frame = held.Result!.FrameId;

        var second = Service();
        // Far longer than anything here is waited for: the wait for the folder never runs out.
        second.FolderWait = TimeSpan.FromMinutes(5);
        // The first line a connect logs comes after it has read the saved frame.
        second.Detail += (_, _) => secondLoaded.Set();
        var connecting = Task.Run(() => second.Connect(_park, controllerLostPower: false));
        // Either it waits for the folder, or it did not wait and has connected.
        Until(() => second.FolderAwaited || connecting.IsCompleted, "the second service to come to the folder");
        free.Set();
        await connecting.WaitAsync(Limit);

        // A frame read while it is being swapped in can be found missing, and the mount's reference lost with it.
        loadedByThen().ShouldBeFalse("the second service read the folder while the first was in the middle of a save");
        second.Result!.FrameId.ShouldBe(frame);
        Directory.Exists(Path.Combine(_folder, "corrupt")).ShouldBeFalse();
    }

    [Fact]
    public void A_connect_does_not_wait_without_end_for_a_save_that_does_not_end()
    {
        using var secondLoaded = new ManualResetEventSlim();
        var (held, free, _) = HeldInASave(secondLoaded);
        var frame = held.Result!.FrameId;

        var second = Service();
        second.FolderWait = TimeSpan.Zero;
        second.Detail += (_, _) => secondLoaded.Set();

        // It is told so, and the connection goes on without the model, as for any other failure to start.
        var failure = Should.Throw<AggregateException>(() => second.Connect(_park, controllerLostPower: false));
        failure.InnerException.ShouldBeOfType<IOException>().Message.ShouldContain("still being written");
        secondLoaded.IsSet.ShouldBeFalse("the second service read the folder that it could not take");
        second.Result.ShouldBeNull();

        // The folder is still the first one's, which ends as it would have.
        free.Set();
        held.WorkerEnded(Limit).ShouldBeTrue("the first worker did not end");
        SavedFrame().FrameId.ShouldBe(frame);
    }
}
