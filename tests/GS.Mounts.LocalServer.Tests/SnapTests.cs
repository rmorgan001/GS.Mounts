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
using System.Collections.Concurrent;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.LocalServer.Sessions;
using GS.Mounts.LocalServer.Web;
using Microsoft.Extensions.Time.Testing;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The snap ports' exposure sequences.</summary>
public sealed class SnapTests : IDisposable
{
    private readonly SessionHarness _h = new();
    private readonly ConcurrentQueue<(int Port, bool On)> _switched = new();
    private int _dithers;
    private Func<Task> _dither = () => Task.CompletedTask;
    private Func<int, bool, bool> _refuses = (_, _) => false;

    public void Dispose() => _h.Dispose();

    // Timed by the computer's clock, unless a test gives a clock of its own.
    private SnapSequencer Sequencer(TimeProvider? time = null) => new(
        (port, on) =>
        {
            if (_refuses(port, on)) throw new InvalidOperationException("The mount refused");
            _switched.Enqueue((port, on));
        },
        (_, _) =>
        {
            Interlocked.Increment(ref _dithers);
            return _dither();
        },
        time ?? TimeProvider.System, (_, _) => { });

    private static SnapSettings Quick(
        int loops, double timer = 0.01, bool dither = false, int every = 1) => new()
    {
        Port1 = new SnapPortSettings
        {
            TimerSeconds = timer, Loops = loops, DelaySeconds = 0.01, Dither = dither, DitherEvery = every
        }
    };

    private static void Finished(SnapSequencer snap) =>
        SessionHarness.Until(() => !snap.Read().Port1.Running, "the sequence to end");

    [Fact]
    public void Each_loop_switches_the_port_on_and_off()
    {
        using var snap = Sequencer();

        snap.Start(1, Quick(loops: 3));
        Finished(snap);

        // The first switch-off shows that the mount has the port.
        _switched.ShouldBe([(1, false), (1, true), (1, false), (1, true), (1, false), (1, true), (1, false)]);
        var status = snap.Read().Port1;
        (status.Taken, status.Loops, status.Error).ShouldBe((3, 3, null));
    }

    [Fact]
    public void Stopping_switches_the_port_off_at_once()
    {
        using var snap = Sequencer();
        snap.Start(1, Quick(loops: 5, timer: 600));
        SessionHarness.Until(() => _switched.Contains((1, true)), "the exposure");

        snap.Stop(1);

        _switched.Last().ShouldBe((1, false));
        snap.Read().Port1.Phase.ShouldBe(SnapPhase.Idle);
        snap.Read().Port1.Taken.ShouldBe(0);
    }

    [Fact]
    public void Disposing_stops_both_ports_and_refuses_more()
    {
        var snap = Sequencer();
        snap.Start(1, Quick(loops: 5, timer: 600));
        snap.Start(2, new SnapSettings { Port2 = new SnapPortSettings { TimerSeconds = 600 } });
        SessionHarness.Until(() => _switched.Contains((1, true)) && _switched.Contains((2, true)), "both exposures");

        snap.Dispose();

        _switched.Last(s => s.Port == 1).On.ShouldBeFalse();
        _switched.Last(s => s.Port == 2).On.ShouldBeFalse();
        Should.Throw<ObjectDisposedException>(() => snap.Start(1, Quick(loops: 1)));
    }

    [Fact]
    public void A_pause_holds_before_the_next_exposure()
    {
        // The test's own clock: the first exposure lasts until the test lets it pass.
        var time = new FakeTimeProvider();
        using var snap = Sequencer(time);
        int Exposures() => _switched.Count(s => s is (1, true));
        // Lets the clock go on until something is so.
        void PassUntil(Func<bool> condition, string what) => SessionHarness.Until(() =>
        {
            time.Advance(TimeSpan.FromMilliseconds(100));
            return condition();
        }, what);
        snap.Start(1, Quick(loops: 2, timer: 1));
        SessionHarness.Until(() => Exposures() == 1, "the first exposure");

        snap.Pause(1);
        PassUntil(() => snap.Read().Port1.Phase == SnapPhase.Paused, "the pause");

        (snap.Read().Port1.Taken, Exposures()).ShouldBe((1, 1));
        // However long it is left, nothing more is exposed.
        time.Advance(TimeSpan.FromHours(1));
        (snap.Read().Port1.Phase, Exposures()).ShouldBe((SnapPhase.Paused, 1));

        snap.Pause(1);
        PassUntil(() => !snap.Read().Port1.Running, "the sequence to end");
        (snap.Read().Port1.Taken, Exposures()).ShouldBe((2, 2));
    }

    [Fact]
    public void A_running_port_cannot_be_started_again()
    {
        using var snap = Sequencer();
        snap.Start(1, Quick(loops: 1, timer: 600));

        Should.Throw<InvalidOperationException>(() => snap.Start(1, Quick(loops: 1))).Message
            .ShouldContain("already running");
    }

    [Fact]
    public void A_mount_that_refuses_the_port_starts_nothing()
    {
        _refuses = (_, _) => true;
        using var snap = Sequencer();

        Should.Throw<InvalidOperationException>(() => snap.Start(1, Quick(loops: 1)));

        snap.Read().Port1.Running.ShouldBeFalse();
    }

    [Fact]
    public void A_switch_that_fails_ends_the_sequence_and_still_tries_to_switch_off()
    {
        var offs = 0;
        _refuses = (_, on) =>
        {
            if (!on) offs++;
            return on;
        };
        using var snap = Sequencer();

        snap.Start(1, Quick(loops: 3));
        Finished(snap);

        snap.Read().Port1.Error.ShouldBe("The mount refused");
        offs.ShouldBe(2);
    }

    [Fact]
    public void It_dithers_after_every_so_many_exposures()
    {
        using var snap = Sequencer();

        snap.Start(1, Quick(loops: 5, dither: true, every: 2));
        Finished(snap);

        _dithers.ShouldBe(2);
    }

    [Fact]
    public void A_dither_that_fails_is_reported_and_the_sequence_goes_on()
    {
        _dither = () => Task.FromException(new InvalidOperationException("PHD2 did not settle"));
        using var snap = Sequencer();

        snap.Start(1, Quick(loops: 2, dither: true));
        Finished(snap);

        var status = snap.Read().Port1;
        (status.Taken, status.Error).ShouldBe((2, "PHD2 did not settle"));
    }

    [Fact]
    public void The_simulated_mount_runs_a_sequence_and_disconnecting_ends_it()
    {
        _h.Settings.UpdateSlot(1, s => s with { Snap = Quick(loops: 1, timer: 600) });
        _h.Slots[1].Connect(MountPanel.Client);
        var panel = new MountPanel(_h.Slots[1], _h.Settings, new PulseHistory());

        panel.StartSnap(1);
        var controller = _h.Simulator.Controller(1);
        SessionHarness.Until(() => controller.SnapPort(1), "the port to switch on");
        panel.Read().Snap!.Port1.Phase.ShouldBe(SnapPhase.Exposing);
        panel.Disconnect();

        controller.SnapPort(1).ShouldBeFalse();
        panel.Read().Snap.ShouldBeNull();
    }

    [Fact]
    public void Sleep_ends_a_sequence()
    {
        _h.Settings.UpdateSlot(1, s => s with { Snap = Quick(loops: 1, timer: 600) });
        _h.Slots[1].Connect(MountPanel.Client);
        var panel = new MountPanel(_h.Slots[1], _h.Settings, new PulseHistory());
        panel.StartSnap(1);
        var controller = _h.Simulator.Controller(1);
        SessionHarness.Until(() => controller.SnapPort(1), "the port to switch on");

        _h.Slots[1].Suspend();

        controller.SnapPort(1).ShouldBeFalse();
        panel.Read().Snap!.Port1.Running.ShouldBeFalse();
        Should.Throw<MountSuspendedException>(() => panel.StartSnap(1));
    }

    [Fact]
    public void The_process_ending_switches_the_port_off()
    {
        _h.Settings.UpdateSlot(1, s => s with { Snap = Quick(loops: 1, timer: 600) });
        _h.Slots[1].Connect(MountPanel.Client);
        var panel = new MountPanel(_h.Slots[1], _h.Settings, new PulseHistory());
        panel.StartSnap(1);
        var controller = _h.Simulator.Controller(1);
        SessionHarness.Until(() => controller.SnapPort(1), "the port to switch on");

        _h.Slots.EmergencyShutdownAll(TimeSpan.FromMilliseconds(500));

        SessionHarness.Until(() => !controller.SnapPort(1), "the port to switch off");
    }

    [Theory]
    [InlineData(0, 1, 1)]
    [InlineData(1, 0, 1)]
    [InlineData(1, 1, -1)]
    public void Settings_that_cannot_run_are_refused(double timer, int loops, double delay) =>
        Should.Throw<SettingsException>(() => _h.Settings.UpdateSlot(1, s => s with
        {
            Snap = new SnapSettings
            {
                Port1 = new SnapPortSettings { TimerSeconds = timer, Loops = loops, DelaySeconds = delay }
            }
        }));
}
