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
using System.Net;
using System.Net.Sockets;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Domain;
using GS.Mounts.LocalServer.Com;
using GS.Mounts.LocalServer.Hosting;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;
using GS.Mounts.Abstractions.Settings;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>Faults found by the review of 2026-11-27.</summary>
public sealed class ReviewTests : IDisposable
{
    private readonly SessionHarness _h = new();

    public void Dispose() => _h.Dispose();

    // A mount tracking at the dashboard's request must not be dropped because the last script went away.
    [Fact]
    public void The_server_stays_while_the_interface_holds_a_mount()
    {
        var circuits = new CircuitTracker(_h.Clock);
        using var lifetime = new ServerLifetime(
            _h.Clock, true, () => false, UiActivity.Of(_h.Slots, circuits, _h.Clock), () => { });
        var panel = new SlotDirectory(_h.Slots, _h.Settings).Panel(1);
        panel.Connect();
        lifetime.ObjectCreated();

        lifetime.ObjectReleased();

        lifetime.ShutdownRequested.IsSet.ShouldBeFalse();
        panel.Disconnect();
        lifetime.CheckExit();
        lifetime.ShutdownRequested.IsSet.ShouldBeTrue();
    }

    [Fact]
    public void A_raw_command_is_refused_while_the_computer_sleeps()
    {
        _h.Configure(1, s => s with { AllowRawCommands = true });
        using var lifetime = new ServerLifetime(_h.Clock, false, () => false, () => null, () => { });
        var api = new MountApi1(new ComContext(lifetime, _h.Slots, _h.Monitor, _h.Settings, _h.Clock));
        api.Connect();
        _h.Slots.SuspendAll();

        Should.Throw<ASCOM.InvalidOperationException>(() => api.SendRaw("tracking|1|1\r", 0, "\r"))
            .Message.ShouldContain("sleep");
    }

    // The command was let through just before the computer began to sleep, and reached the mount just after.
    [Fact]
    public void A_command_overtaken_by_sleep_leaves_the_mount_still()
    {
        var session = _h.Slots[1];
        session.Connect(1);

        session.Command(layer =>
        {
            session.Suspend();
            layer.MoveAxis(Axis.Axis1, 1);
        });

        session.Mount.Layer.Slewing.ShouldBeFalse();
    }

    // A page on another site can have its name point at this computer; the browser then lets it in.
    [Theory]
    [InlineData("evil.example", HttpStatusCode.BadRequest)]
    [InlineData("localhost", HttpStatusCode.OK)]
    [InlineData("127.0.0.1", HttpStatusCode.OK)]
    public async Task Only_requests_addressed_to_this_computer_are_served(string host, HttpStatusCode expected)
    {
        var port = TestPort.Next();
        await using var ui = await WebUiHost.StartAsync(
            port, new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock));
        using var client = new HttpClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, ui.Address);
        request.Headers.Host = $"{host}:{port}";

        var response = await client.SendAsync(request);

        response.StatusCode.ShouldBe(expected);
    }

    // The old server may still be closing its mounts when COM starts the next.
    [Fact]
    public void A_new_server_waits_for_the_old_one_to_finish()
    {
        var name = "GreenSwampMountsTest-" + Guid.NewGuid().ToString("N");
        using var held = new ManualResetEventSlim();
        var asking = false;
        var asker = Thread.CurrentThread;
        var old = new Thread(() =>
        {
            using var first = SingleInstance.TryEnter(name, TimeSpan.Zero);
            held.Set();
            // Kept until the new server is seen to be waiting for it, and not for a length of time. The limit is for a
            // test that has failed, and is shorter than the new server's patience, so that the two cannot tie.
            SpinWait.SpinUntil(
                () => Volatile.Read(ref asking) && (asker.ThreadState & ThreadState.WaitSleepJoin) != 0,
                TimeSpan.FromSeconds(30));
        });
        old.Start();
        held.Wait(TimeSpan.FromSeconds(30)).ShouldBeTrue("the old server did not start");

        Volatile.Write(ref asking, true);
        using var next = SingleInstance.TryEnter(name, TimeSpan.FromSeconds(90));

        next.ShouldNotBeNull();
        old.Join(TimeSpan.FromSeconds(60)).ShouldBeTrue("the old server did not end");
    }

    [Fact]
    public void A_server_that_stays_keeps_a_second_one_out()
    {
        var name = "GreenSwampMountsTest-" + Guid.NewGuid().ToString("N");
        using var first = SingleInstance.TryEnter(name, TimeSpan.Zero);
        IDisposable? second = null;

        var other = new Thread(() => second = SingleInstance.TryEnter(name, TimeSpan.FromMilliseconds(100)));
        other.Start();
        other.Join();

        first.ShouldNotBeNull();
        second.ShouldBeNull();
    }

    /// <summary>A panel whose mount is slow to answer.</summary>
    private sealed class SlowPanel : IMountPanel
    {
        public ManualResetEventSlim Answer { get; } = new();
        public System.Collections.Concurrent.ConcurrentQueue<double> Moves { get; } = new();

        public MountPanelState Read() => new(1, "", false, false, 0, default, null, false, null, null, null, null, []);

        public void MoveAxis(Axis axis, double degreesPerSecond)
        {
            Answer.Wait(TimeSpan.FromSeconds(60));
            Moves.Enqueue(degreesPerSecond);
        }

        public void Connect() { }
        public void Disconnect() { }
        public void SetTracking(bool on) { }
        public void SetTrackingRate(TrackingRate rate) { }
        public void Slew(EquatorialCoordinates target) { }
        public void Sync(EquatorialCoordinates position) { }
        public void Abort() { }
        public void EmergencyStop() { }
        public long Stops => 0;
        public void ChoosePark(string? name) { }
        public void SaveParkPosition(string? previous, ParkPosition park) { }
        public void DeleteParkPosition(string name) { }
        public bool WouldFlip(EquatorialCoordinates target) => false;
        public void Park() { }
        public void Unpark() { }
        public void SetPark() { }
        public void FindHome() { }
        public void AutoHome(int maximumDegrees, int declinationOffsetDegrees) { }
        public void PulseGuide(GuideDirection direction, int milliseconds, double? degreesPerSecond) { }
    }

    // A page handles one thing at a time: a move must not make STOP ALL wait for the mount.
    // No time is measured: both presses are back while the mount has still answered neither, however slow the computer.
    [Fact]
    public async Task A_direction_button_does_not_wait_for_the_mount_and_keeps_its_order()
    {
        var panel = new SlowPanel();
        var view = new MountDashboardViewModel(panel);

        var down = view.StartMove(Axis.Axis1, 1);
        var up = view.StopMove(Axis.Axis1);

        panel.Moves.ShouldBeEmpty("a press waited for the mount's answer");
        panel.Answer.Set();
        await Task.WhenAll(down, up);
        panel.Moves.ShouldBe([1, 0]);
    }
}
