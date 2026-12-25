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
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Domain;
using GS.Mounts.Infrastructure.Phd;
using GS.Mounts.LocalServer.Com;
using GS.Mounts.LocalServer.Hosting;
using GS.Mounts.LocalServer.Sessions;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>
/// What holds the watchdog off, on a simulated mount with the real target: an auto home, a PEC capture and a drift
/// alignment that runs by itself (docs/specs/client-watchdog.md). The last client is lost while each runs.
/// </summary>
[Trait("Category", "Slow")]
public sealed class WatchdogHoldSessionTests : IDisposable
{
    private readonly SessionHarness _h = new(withAlerts: true, phd: true);
    private readonly ServerLifetime _lifetime;
    private readonly ComContext _context;
    private readonly List<string> _log = [];
    private ClientWatchdog? _dog;

    // The mount's own clock, which the clients' calls are stamped with, moved on by the test.
    private long _later;

    public WatchdogHoldSessionTests()
    {
        _lifetime = new ServerLifetime(_h.Clock, false, () => false, () => null, () => { });
        _context = new ComContext(_lifetime, _h.Slots, _h.Monitor, _h.Settings, _h.Clock);
        // PHD2 is never reached: the connection is still being made for as long as the test likes. No test waits for
        // the delay, which has no length to race anything: it ends when the drift alignment that asked is stopped.
        _h.Phd = async (_, token) =>
        {
            await Task.Delay(Timeout.Infinite, token);
            throw new PhdException("not reached");
        };
        _h.Configure(1, s => s with { ShowPecTab = true, Watchdog = new WatchdogSettings { On = true } });
    }

    public void Dispose()
    {
        _dog?.Dispose();
        _lifetime.Dispose();
        _h.Dispose();
    }

    private MountSession Session => _h.Session(1);

    private static void Wait(Func<bool> condition, string what, int seconds = 30) =>
        SessionHarness.Until(condition, what, seconds);

    private WatchdogTarget Target() => new(Session, Session.Mount);

    private Telescope1 Tracking()
    {
        var telescope = new Telescope1(_context) { Connected = true };
        if (telescope.AtPark) telescope.Unpark();
        telescope.Tracking = true;
        return telescope;
    }

    // A watchdog of the test's own on the real mount, whose time the test moves on. Not started: the test checks.
    private ClientWatchdog Dog() => _dog = new ClientWatchdog(1, Target(), Session.Clients,
        () => new WatchdogSettings { On = true, GoneMinutes = 30, WarnMinutes = 5, GoneAction = GoneAction.StopTracking },
        () => _h.Clock.GetTimestamp() + Interlocked.Read(ref _later), _h.Clock.TimestampFrequency, null,
        line =>
        {
            lock (_log) _log.Add(line);
        }, () => "GS Mount 1");

    private void Later(double minutes) =>
        Interlocked.Add(ref _later, (long)(minutes * 60 * _h.Clock.TimestampFrequency));

    private bool Logged(string what)
    {
        lock (_log) return _log.Any(line => line.Contains(what, StringComparison.Ordinal));
    }

    // The client's program has crashed: its object is released, and the mount is left open for the watchdog.
    private void LoseTheLastClient(Telescope1 telescope)
    {
        Session.Release(telescope.InstanceId);
        Wait(() => _h.Monitor.Entries.Any(e => e.Message.Contains("left open for the watchdog")), "the mount to be kept");
        Session.IsOpen.ShouldBeTrue();
    }

    // Long past the gone-time, with nobody there: nothing is done while the hold lasts.
    private ClientWatchdog NothingIsDoneWhile(WatchdogHold hold)
    {
        var dog = Dog();
        Later(40);
        dog.Tick();
        dog.Tick();

        var status = dog.Status();
        (status.State, status.Hold).ShouldBe((WatchdogState.Held, hold));
        status.ActingIn.ShouldBeNull();
        Logged("Watchdog: warning:").ShouldBeFalse();
        Logged("Watchdog: acting:").ShouldBeFalse();
        Session.IsOpen.ShouldBeTrue();
        Session.Mount.Layer.AtPark.ShouldBeFalse();
        return dog;
    }

    // The hold is over and the mount is still tracking with nobody there: the whole warning, then tracking is
    // stopped and the mount let go.
    private void ThenTheMountIsStoppedAndLetGo(ClientWatchdog dog)
    {
        Session.Mount.Layer.Tracking.ShouldBeTrue();
        dog.Tick();
        Logged("Watchdog: warning:").ShouldBeTrue();
        Logged("Watchdog: acting:").ShouldBeFalse("the whole warning comes first");
        Session.Mount.Layer.Tracking.ShouldBeTrue();

        Later(6);
        dog.Tick();

        Wait(() => Logged("Watchdog: done: tracking stopped"), "tracking to be stopped");
        Wait(() => !Session.IsOpen, "the mount to be let go");
    }

    [Fact]
    public void A_PEC_capture_holds_the_watchdog_off_and_the_mount_is_let_go_after_it()
    {
        var telescope = Tracking();
        var pec = Session.Pec;
        Wait(() => pec.Read().Available, "the engine to see the mount");
        Target().Hold.ShouldBe(WatchdogHold.None);
        pec.StartCapture(PecSource.Simulator, 5);
        Wait(() => pec.IsCapturing, "the capture to start");

        Target().Hold.ShouldBe(WatchdogHold.PecCapture);
        LoseTheLastClient(telescope);
        var dog = NothingIsDoneWhile(WatchdogHold.PecCapture);

        pec.StopCapture();
        Target().Hold.ShouldBe(WatchdogHold.None);
        ThenTheMountIsStoppedAndLetGo(dog);
        GC.KeepAlive(telescope);
    }

    [Fact]
    public void A_drift_alignment_running_by_itself_holds_the_watchdog_off_and_the_mount_is_let_go_after_it()
    {
        var telescope = Tracking();
        Target().Hold.ShouldBe(WatchdogHold.None);
        Session.Drift.Start(DriftStage.Azimuth).ShouldBeTrue();
        Session.DriftPhaseNow.ShouldBe(DriftPhase.Preparing, Session.Drift.Read().Detail);

        Target().Hold.ShouldBe(WatchdogHold.DriftAlignment);
        LoseTheLastClient(telescope);
        var dog = NothingIsDoneWhile(WatchdogHold.DriftAlignment);

        Session.Drift.Stop();
        Wait(() => Target().Hold == WatchdogHold.None, "the drift alignment to end");
        ThenTheMountIsStoppedAndLetGo(dog);
        GC.KeepAlive(telescope);
    }

    // An auto home turns tracking off. When it ends nothing is left going, so the mount is let go at once: by its
    // session's own watchdog, which kept it.
    [Fact]
    public void An_auto_home_holds_the_watchdog_off_and_the_mount_is_let_go_after_it()
    {
        var telescope = Tracking();
        Target().Hold.ShouldBe(WatchdogHold.None);
        Session.Command(layer => _ = layer.AutoHome());
        Wait(() => Session.Mount.Layer.Motions.AutoHome, "the auto home to start");

        Target().Hold.ShouldBe(WatchdogHold.AutoHome);
        LoseTheLastClient(telescope);
        NothingIsDoneWhile(WatchdogHold.AutoHome);

        Session.Command(layer => layer.AbortSlew());

        Wait(() => !Session.IsOpen, "the mount to be let go");
        Logged("Watchdog: acting:").ShouldBeFalse();
        GC.KeepAlive(telescope);
    }
}
