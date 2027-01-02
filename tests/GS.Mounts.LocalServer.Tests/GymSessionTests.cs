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
using GS.Mounts.Api.Contracts;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Gym;
using GS.Mounts.Drivers.Simulator;
using GS.Mounts.LocalServer.Com;
using GS.Mounts.LocalServer.Hosting;
using GS.Mounts.LocalServer.Sessions;
using GS.Mounts.LocalServer.Web;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>
/// Gym on a session's mount: the simulator, which moves in real time. Where something must happen at one point of a
/// run, the run is held up there, at a line it logs.
/// </summary>
[Trait("Category", "Slow")]
public sealed class GymSessionTests : IDisposable
{
    private const string Moving = "Gym|Move|";
    private const string AskedOfHome = "Gym|Asked|HomeMark";
    private static readonly Guid Page = Guid.NewGuid();

    private readonly SessionHarness _h = new();
    private readonly ServerLifetime _lifetime;
    private readonly ComContext _context;
    private readonly ManualResetEventSlim _reached = new();
    private readonly ManualResetEventSlim _goOn = new();

    public GymSessionTests()
    {
        _lifetime = new ServerLifetime(_h.Clock, false, () => false, () => null, () => { });
        _context = new ComContext(_lifetime, _h.Slots, _h.Monitor, _h.Settings, _h.Clock);
        Configure(s => s);
    }

    public void Dispose()
    {
        _goOn.Set();
        _lifetime.Dispose();
        _h.Dispose();
    }

    private MountSession Session => _h.Session(1);

    private void Configure(Func<SlotSettings, SlotSettings> change) => _h.Configure(1, s => change(s with
    {
        ShowGymTab = true, AllowRawCommands = true, Gym = new GymSettings { Range = new GymRange(3, 3, 3, 3) }
    }));

    // Connects the page, stands the mount where a run starts from, and has the cables checked within 5 degrees.
    private AxisPosition Connect(int range = 5)
    {
        Session.Connect(MountPanel.Client);
        var mount = Session.Mount;
        if (mount.Layer.AtPark) Session.Command(layer => layer.Unpark());
        var origin = GymLimits.From(mount.Options).Origin().ShouldNotBeNull();
        if (Far(Stand, origin) > 0.01)
        {
            Session.Command(layer => _ = layer.MoveAxesTo(origin));
            Wait(() => !mount.Layer.Slewing && Far(Stand, origin) < 0.01, "the mount to be where a run starts");
        }
        var area = new GymArea();
        for (var axis1 = -range; axis1 <= range; axis1++) area.Swept(axis1, -range, range);
        new GymFiles(_h.GymFolder, 1).Save(new GymCableRecord(DateTime.UtcNow, mount.Options.HomePosition,
            mount.Options.Geometry.Mode, mount.Options.Geometry.LatitudeDegrees < 0, origin, area.Lines()));
        return origin;
    }

    private AxisPosition Stand
    {
        get
        {
            var at = Session.Mount.State.Read();
            return new(at.Axis1.Degrees, at.Axis2.Degrees);
        }
    }

    private static double Far(AxisPosition a, AxisPosition b) =>
        Math.Max(Math.Abs(a.Axis1Degrees - b.Axis1Degrees), Math.Abs(a.Axis2Degrees - b.Axis2Degrees));

    private static void Wait(Func<bool> condition, string what) => SessionHarness.Until(condition, what);

    private static GymRequest Want(params GymTest[] tests) => new(Page, [.. tests.Select(t => new GymChoice(t))], 1,
        Ready: true, Agreed: true);

    private void Started(GymRequest request) => Session.Gym.Start(request).Select(r => $"{r}").ShouldBeEmpty();

    private static void Ends(GymService gym, GymEnd how)
    {
        // Far longer than a sweep takes.
        SessionHarness.Until(() => gym.Finished.IsCompleted, $"the run to end: {how}", 120);
        gym.Read().End.ShouldBe(how, gym.Read().Why?.ToString());
        gym.Running.ShouldBeFalse();
    }

    private void Ends(GymEnd how) => Ends(Session.Gym, how);

    private int Moves => _h.Monitor.Entries.Count(e => e.Message.StartsWith(Moving, StringComparison.Ordinal));

    private void Moved(int atLeast) => Wait(() => Moves >= atLeast, $"{atLeast} moves");

    // The run waits where it logs this line for the given time, until it is let go.
    private void HoldUpAt(string line, int time = 1)
    {
        _h.Monitor.Heard = message =>
        {
            if (!message.StartsWith(line, StringComparison.Ordinal) || Interlocked.Decrement(ref time) != 0) return;
            _reached.Set();
            _goOn.Wait();
        };
    }

    private void Reached() => _reached.Wait(TimeSpan.FromSeconds(30)).ShouldBeTrue();

    private void IsStill() => Wait(() => !Session.Mount.Layer.Slewing, "the mount to be at rest");

    // ---- A run -------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(AlignmentMode.GermanPolar, 51.5)]
    [InlineData(AlignmentMode.GermanPolar, -35)]
    [InlineData(AlignmentMode.Polar, 51.5)]
    [InlineData(AlignmentMode.Polar, -35)]
    [InlineData(AlignmentMode.AltAz, 51.5)]
    public void A_gentle_sweep_runs_on_the_simulator_and_comes_back(AlignmentMode mode, double latitude)
    {
        Configure(s => s with
        {
            Site = new ObservingSite(latitude, 0, 0), Gym = new GymSettings { Range = new GymRange(1, 1, 1, 1) },
            DriverSettings = new System.Text.Json.Nodes.JsonObject { ["mountType"] = mode.ToString() }
        });
        // The mount moves in real time and is watched in real time: a computer that stalls for seconds is let off
        // twice, as the watch is then right to end the run.
        for (var attempt = 1;; attempt++)
        {
            var origin = Connect();
            Started(Want(GymTest.Axis1Sweep, GymTest.Axis2Sweep));
            SessionHarness.Until(() => Session.Gym.Finished.IsCompleted, "the run to end", 120);
            var state = Session.Gym.Read();
            if (attempt < 3 && state.End is GymEnd.Stale or GymEnd.NotMoving or GymEnd.TooLong) continue;

            state.End.ShouldBe(GymEnd.Finished, state.Why?.ToString());
            state.Results.Select(r => r.Outcome).ShouldBe([GymOutcome.Completed, GymOutcome.Completed],
                string.Join(", ", state.Results.Select(r => r.Why)));
            state.Results[1].Figures["Axis1Used"].ShouldBeGreaterThan(0);
            state.Results[1].Figures["Axis2Used"].ShouldBeGreaterThan(0);
            IsStill();
            Far(Stand, origin).ShouldBeLessThan(0.05);
            return;
        }
    }

    private static GymRequest Crawl(double speed, Axis? axis = Axis.Axis2) => Want() with
    {
        Tests = [new GymChoice(GymTest.SlowCrawl, Values: new GymValues { Axis = axis, From = -1, To = 1, Speed = speed })]
    };

    // Each way round that an axis may be counted, with both axes.
    [Theory]
    [InlineData(AlignmentMode.GermanPolar, 51.5)]
    [InlineData(AlignmentMode.GermanPolar, -35)]
    [InlineData(AlignmentMode.Polar, 51.5)]
    [InlineData(AlignmentMode.Polar, -35)]
    [InlineData(AlignmentMode.AltAz, 51.5)]
    public void A_steady_move_runs_on_the_simulator_and_comes_back(AlignmentMode mode, double latitude)
    {
        Configure(s => s with
        {
            Site = new ObservingSite(latitude, 0, 0), Gym = new GymSettings { Range = new GymRange(8, 8, 8, 8) },
            DriverSettings = new System.Text.Json.Nodes.JsonObject { ["mountType"] = mode.ToString() }
        });
        // As above: a computer that stalls is let off twice.
        for (var attempt = 1;; attempt++)
        {
            var origin = Connect(8);
            Started(Crawl(1, null));
            SessionHarness.Until(() => Session.Gym.Finished.IsCompleted, "the run to end", 120);
            var state = Session.Gym.Read();
            if (attempt < 3 && state.End is GymEnd.Stale or GymEnd.NotMoving or GymEnd.TooLong or GymEnd.LeftPath) continue;

            state.End.ShouldBe(GymEnd.Finished, state.Why?.ToString());
            var result = state.Results.ShouldHaveSingleItem();
            result.Outcome.ShouldBe(GymOutcome.Completed, result.Why?.ToString());
            _h.Monitor.Entries.Count(e => e.Message.StartsWith("Gym|Move|Steady", StringComparison.Ordinal)).ShouldBeGreaterThanOrEqualTo(4);
            IsStill();
            Far(Stand, origin).ShouldBeLessThan(0.05);
            return;
        }
    }

    [Fact]
    public void The_simulator_keeps_the_speed_it_is_told()
    {
        Configure(s => s with
        {
            Gym = new GymSettings { Range = new GymRange(12, 12, 12, 12) }, MoveRates = [.. Enumerable.Repeat(0.004, 9), 1]
        });
        // As above. A speed that could not be measured for it is no fault either.
        for (var attempt = 1;; attempt++)
        {
            var origin = Connect(12);
            Started(Want(GymTest.SpeedLadder));
            SessionHarness.Until(() => Session.Gym.Finished.IsCompleted, "the run to end", 240);
            var state = Session.Gym.Read();
            var result = state.Results.ShouldHaveSingleItem();
            if (attempt < 3 && (state.End is GymEnd.Stale or GymEnd.NotMoving or GymEnd.TooLong or GymEnd.LeftPath
                || (state.End == GymEnd.Finished && result.Outcome != GymOutcome.Pass))) continue;

            state.End.ShouldBe(GymEnd.Finished, state.Why?.ToString());
            result.Outcome.ShouldBe(GymOutcome.Pass, $"{result.Why} {string.Join(", ", result.Figures)}");
            Far(Stand, origin).ShouldBeLessThan(0.05);
            return;
        }
    }

    [Fact]
    public void Another_program_that_sets_an_axis_to_rest_ends_a_steady_move()
    {
        Configure(s => s with { Gym = new GymSettings { Range = new GymRange(8, 8, 8, 8) } });
        Connect(8);
        HoldUpAt("Gym|Move|Steady");
        Started(Crawl(0.1));
        Reached();
        _goOn.Set();
        Wait(() => Session.Mount.Layer.MoveRate(Axis.Axis2) != 0, "the steady move");

        Session.Command(layer => { layer.MoveAxis(Axis.Axis2, 0); return true; });

        Ends(GymEnd.Stopped);
        IsStill();
        Session.Mount.Layer.MoveRate(Axis.Axis2).ShouldBe(0);
    }

    // Turning tracking off is the run's own, and must not be taken for a stop.
    [Fact]
    public void A_run_that_starts_while_tracking_finishes_and_tracks_again()
    {
        Connect();
        Session.Command(layer => layer.Tracking = true);

        Started(Want(GymTest.HomeMark));
        Wait(() => Session.Gym.Read().Question == GymQuestion.HomeMark, "the question");
        Session.Mount.Layer.Tracking.ShouldBeFalse();
        Session.Gym.Answer(true);
        Ends(GymEnd.Finished);

        Session.Mount.Layer.Tracking.ShouldBeTrue();
    }

    // ---- Settings ----------------------------------------------------------------------------------------

    [Fact]
    public void A_limit_changed_in_the_middle_of_a_move_ends_the_run()
    {
        Connect();
        Started(Want(GymTest.Axis1Sweep) with { Loops = 50 });
        Moved(2);

        _h.Settings.UpdateSlot(1, s => s with { Limits = new LimitSettings(-40, 20, 20) });

        Ends(GymEnd.SettingChanged);
        IsStill();
    }

    // The thread that saves is the one that polls the mount, which a stop waits for.
    [Fact]
    public void A_setting_saved_by_a_listener_of_the_mount_does_not_lock_up()
    {
        Connect();
        Started(Want(GymTest.Axis1Sweep) with { Loops = 50 });
        Moved(2);
        var saved = 0;
        var done = new ManualResetEventSlim();

        Session.Mount.State.Changed += (_, _) =>
        {
            if (Interlocked.Exchange(ref saved, 1) != 0) return;
            _h.Settings.UpdateSlot(1, s => s with { Limits = new LimitSettings(-40, 20, 20) });
            done.Set();
        };

        done.Wait(TimeSpan.FromSeconds(30)).ShouldBeTrue();
        Ends(GymEnd.SettingChanged);
        IsStill();
    }

    [Fact]
    public void A_start_waits_for_a_site_that_the_mount_has_not_taken_up()
    {
        Connect();
        _h.Settings.UpdateSlot(1, s => s with { Site = new ObservingSite(-51.5, 0, 0) });

        Session.Gym.Start(Want(GymTest.Axis1Sweep)).Select(r => r.Key).ShouldContain("GymSettingsWaiting");
        Session.GymRunning.ShouldBeFalse();
    }

    [Fact]
    public void Turning_the_tab_off_ends_the_run()
    {
        Connect();
        Started(Want(GymTest.Axis1Sweep) with { Loops = 50 });
        Moved(2);

        _h.Settings.UpdateSlot(1, s => s with { ShowGymTab = false });

        Ends(GymEnd.TabOff);
        IsStill();
    }

    [Fact]
    public void The_range_is_saved_with_the_slot_but_not_during_a_run()
    {
        Connect();
        Session.Gym.SaveRange(new GymRange(2, 1, 1, 1));
        _h.Settings.GetSlot(1).Gym.Range.ShouldBe(new GymRange(2, 1, 1, 1));

        Started(Want(GymTest.Axis1Sweep) with { Loops = 50 });
        Should.Throw<InvalidOperationException>(() => Session.Gym.SaveRange(new GymRange(9, 9, 9, 9)));

        _h.Settings.GetSlot(1).Gym.Range.ShouldBe(new GymRange(2, 1, 1, 1));
        Session.Gym.Stop();
        Ends(GymEnd.Stopped);
    }

    // ---- The session -------------------------------------------------------------------------------------

    [Fact]
    public async Task Sleep_ends_a_run_and_waking_does_not_start_it_again()
    {
        Connect();
        Started(Want(GymTest.Axis1Sweep) with { Loops = 50 });
        Moved(2);

        Session.Suspend();
        Ends(GymEnd.Slept);
        var moves = Moves;
        await Session.ResumeAsync().WaitAsync(TimeSpan.FromSeconds(60));

        Session.IsSuspended.ShouldBeFalse();
        Session.GymRunning.ShouldBeFalse();
        Session.Mount.Layer.Slewing.ShouldBeFalse();
        Session.Mount.Layer.Tracking.ShouldBeFalse();
        Moves.ShouldBe(moves);
    }

    [Fact]
    public void A_run_never_moves_a_later_connection()
    {
        Connect();
        HoldUpAt(AskedOfHome);
        Started(Want(GymTest.HomeMark, GymTest.Axis1Sweep));
        Reached();
        var moves = Moves;

        Session.Disconnect(MountPanel.Client);
        Session.Connect(MountPanel.Client);
        var stops = Session.Mount.Layer.StopCount;
        Session.Gym.Answer(true);
        _goOn.Set();

        Ends(GymEnd.LinkLost);
        Moves.ShouldBe(moves);
        Session.Mount.Layer.StopCount.ShouldBe(stops);
        Session.Mount.Layer.Slewing.ShouldBeFalse();
    }

    // As when the mount is lost and back between a run's last look and its command.
    [Fact]
    public void A_command_for_an_earlier_connection_is_refused()
    {
        Connect();
        IGymMount mount = new SessionGymMount(Session, _h.Services);
        using var hold = mount.Hold();
        Session.Disconnect(MountPanel.Client);
        Session.Connect(MountPanel.Client);

        Should.Throw<InvalidOperationException>(() => _ = mount.MoveTo(new(91, 90))).Message.ShouldBe("The mount was closed");
        Should.Throw<InvalidOperationException>(() => mount.SetTracking(true));
        Session.Mount.Layer.Slewing.ShouldBeFalse();
        Session.Mount.Layer.Tracking.ShouldBeFalse();
    }

    [Fact]
    public void Closing_the_server_ends_it()
    {
        Connect();
        var gym = Session.Gym;
        Started(Want(GymTest.Axis1Sweep) with { Loops = 50 });
        Moved(2);

        _h.Slots.Dispose();

        Ends(gym, GymEnd.Closing);
        Session.IsOpen.ShouldBeFalse();
    }

    // ---- Other programs ----------------------------------------------------------------------------------

    [Fact]
    public void A_second_client_ends_it()
    {
        Connect();
        Started(Want(GymTest.Axis1Sweep) with { Loops = 50 });
        Moved(2);

        var stops = Session.Mount.Layer.StopCount;
        var telescope = new Telescope1(_context) { Connected = true };

        Ends(GymEnd.OtherClient);
        // By a stop, and not by the move having got there.
        Session.Mount.Layer.StopCount.ShouldBeGreaterThan(stops);
        IsStill();
        Session.Mount.Layer.Tracking.ShouldBeFalse();
        GC.KeepAlive(telescope);
    }

    // The abort comes as the second move is about to be sent, which is sent all the same.
    [Fact]
    public void An_ascom_abort_ends_a_run()
    {
        Connect();
        HoldUpAt(Moving, 2);
        Started(Want(GymTest.Axis1Sweep));
        Reached();
        var telescope = new Telescope1(_context) { Connected = true };

        telescope.AbortSlew();
        _goOn.Set();

        Ends(GymEnd.Stopped);
        Moves.ShouldBe(2);
        IsStill();
        GC.KeepAlive(telescope);
    }

    [Fact]
    public void A_program_is_refused_a_slew_a_sync_a_site_and_a_raw_command_while_gym_runs()
    {
        Connect();
        HoldUpAt(AskedOfHome);
        Started(Want(GymTest.HomeMark));
        Reached();
        Session.GymRunning.ShouldBeTrue();
        var telescope = new Telescope1(_context) { Connected = true };
        IMountApi api = new MountApi1(_context);
        api.Connect();

        void Refused(Action action) =>
            Should.Throw<Exception>(action).Message.ShouldContain("Gym is running", Case.Insensitive);
        Refused(() => telescope.SlewToAltAzAsync(180, 50));
        Refused(() => telescope.SyncToAltAz(180, 50));
        Refused(() => telescope.MoveAxis(0, 1));
        Refused(() => telescope.Park());
        Refused(() => telescope.Tracking = true);
        Refused(() => telescope.SiteLatitude = 50);
        Refused(() => api.SendRaw(":e1", 0, "\r"));
        Refused(() => _ = api.Extension);

        _goOn.Set();
        Ends(GymEnd.OtherClient);
        // And then none of it is.
        telescope.MoveAxis(0, 1);
        telescope.MoveAxis(0, 0);
        GC.KeepAlive(api);
    }

    [Fact]
    public void The_page_is_refused_what_would_use_the_mount_while_gym_runs()
    {
        Connect();
        Started(Want(GymTest.HomeMark));
        Wait(() => Session.Gym.Read().Question == GymQuestion.HomeMark, "the question");
        var panel = new MountPanel(Session, _h.Settings, new PulseHistory());

        void Refused(Action action) => Should.Throw<InvalidOperationException>(action).Message.ShouldBe("Gym is running");
        Refused(() => panel.StartDrift(DriftStage.Azimuth));
        Refused(() => panel.StartPecCapture(PecSource.Simulator, 1));
        Refused(() => panel.StartPecResync(PecSource.Simulator, 1));
        Refused(() => panel.SetPPecTraining(true));
        Refused(() => panel.StartSnap(1));
        Refused(() => panel.RotateRaToHome());

        Session.Gym.Answer(true);
        Ends(GymEnd.Finished);
    }

    [Fact]
    public void Gym_does_not_start_under_a_drift_alignment()
    {
        Connect();
        // Without it the stage ends by itself at once.
        Session.Command(layer => layer.Tracking = true);
        // The connection is being made until the test ends the stage.
        _h.Phd = async (_, token) =>
        {
            await Task.Delay(Timeout.Infinite, token);
            throw new Infrastructure.Phd.PhdException("not reached");
        };
        Session.Drift.Start(DriftStage.Azimuth).ShouldBeTrue();

        Session.Gym.Start(Want(GymTest.Axis1Sweep)).Select(r => r.Key).ShouldContain("GymBusyDrift");
        Session.DriftRunning.ShouldBeTrue();

        Session.Drift.Stop();
    }

    [Fact]
    public void The_client_watchdog_is_held_off_while_gym_runs()
    {
        Connect();
        var target = new WatchdogTarget(Session, Session.Mount);
        target.Hold.ShouldBe(WatchdogHold.None);
        Started(Want(GymTest.HomeMark));
        Wait(() => Session.Gym.Read().Question == GymQuestion.HomeMark, "the question");

        target.Hold.ShouldBe(WatchdogHold.Gym);

        Session.Gym.Answer(true);
        Ends(GymEnd.Finished);
        target.Hold.ShouldBe(WatchdogHold.None);
    }
}
