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
using GS.Mounts.Core.Pec;
using Microsoft.Extensions.Time.Testing;
using Shouldly;

namespace GS.Mounts.Core.Tests;

/// <summary>Periodic error correction: the fit, the worm phase and playback.</summary>
public sealed class PecTests
{
    private const double Period = 479;

    // ±12" at the worm's own frequency, ±4" at twice it.
    private static double Curve(double phase)
    {
        var theta = 2 * Math.PI * phase;
        return 12 * Math.Sin(theta + 0.4) + 4 * Math.Sin(2 * theta - 1.1);
    }

    // Seeing of ±1.5", 0.05"/s of drift from polar misalignment and an offset, every two seconds.
    private static List<PecSample> Captured(int cycles, int seed = 7)
    {
        var random = new Random(seed);
        var samples = new List<PecSample>();
        for (double t = 0; t < cycles * Period; t += 2)
        {
            var turns = 0.137 + t / Period;
            samples.Add(new PecSample(t, turns, Curve(turns) + 0.05 * t + 3 + (random.NextDouble() * 3 - 1.5)));
        }
        return samples;
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(5)]
    public void A_noisy_drifting_capture_gives_back_the_curve(int cycles)
    {
        var fit = PecCurveFitter.Fit(Captured(cycles));
        var model = PecCurveFitter.ToModel(fit, "t", DateTime.UtcNow, "Test", Period, 0, 0, 1, cycles);

        model.Amplitude(1).ShouldBe(12, 0.3);
        model.Amplitude(2).ShouldBe(4, 0.3);
        model.Amplitude(3).ShouldBeLessThan(0.3);
        model.DriftArcsecondsPerSecond.ShouldBe(0.05, 0.002);
        for (var i = 0; i < 360; i++) model.Error(i / 360.0).ShouldBe(Curve(i / 360.0), 0.5);
    }

    [Fact]
    public void A_wild_sample_is_left_out()
    {
        var samples = Captured(2);
        samples[50] = samples[50] with { ErrorArcseconds = 200 };

        var fit = PecCurveFitter.Fit(samples);

        fit.Rejected.ShouldBe(1);
        fit.ResidualRmsArcseconds.ShouldBeLessThan(1.2);
    }

    [Fact]
    public void Less_than_a_worm_turn_is_refused()
    {
        Should.Throw<ArgumentException>(() => PecCurveFitter.Fit(Captured(1).Take(100).ToList()));
    }

    [Fact]
    public void The_slope_is_the_derivative_of_the_curve()
    {
        var model = PecCurveFitter.ToModel(PecCurveFitter.Fit(Captured(3)), "t", DateTime.UtcNow, "Test", Period, 0,
            0, 1, 3);
        const double h = 1e-6;
        for (var i = 0; i < 36; i++)
        {
            var p = i / 36.0;
            var numeric = (model.Error(p + h) - model.Error(p - h)) / (2 * h) / (2 * Math.PI);
            model.Slope(p).ShouldBe(numeric, 1e-3);
        }
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(25_600, 0.5)]
    [InlineData(51_200, 0)]
    [InlineData(-12_800, 0.75)]
    [InlineData(1_000_000 + 12_800, 0.25)]
    public void Phase_comes_from_steps_whatever_the_slews_between(long steps, double phase)
    {
        WormPhaseTracker.Phase(steps, steps >= 1_000_000 ? 1_000_000 : 0, 51_200).ShouldBe(phase, 1e-12);
    }

    [Fact]
    public void Phase_falls_back_to_time()
    {
        var time = new FakeTimeProvider();
        var tracker = WormPhaseTracker.FromTime(Period, time);
        time.Advance(TimeSpan.FromSeconds(Period * 2.25));

        tracker.PhaseNow().ShouldBe(0.25, 1e-9);
    }

    [Fact]
    public void Playback_takes_the_error_out()
    {
        var model = PecCurveFitter.ToModel(PecCurveFitter.Fit(Captured(3)), "t", DateTime.UtcNow, "Test", Period,
            51_200, 0, 1, 3);
        var time = new FakeTimeProvider();
        var mount = new FakeMount();
        var playback = new PecPlaybackController(mount, model, time);
        double added = 0, worst = 0;
        for (double t = 0; t < 3 * Period; t += 0.25)
        {
            time.Advance(TimeSpan.FromSeconds(0.25));
            var turns = 0.137 + t / Period;
            mount.Steps = (long)Math.Round(turns * 51_200);
            playback.Step();
            added += mount.Rate * 0.25;
            if (t > PecPlaybackController.RampSeconds * 4) worst = Math.Max(worst, Math.Abs(Curve(turns) + added));
        }

        // Left with the ramp's small share of the first seconds and the curve's own misfit.
        var start = Curve(0.137);
        (worst - Math.Abs(start)).ShouldBeLessThan(2.5);
        playback.State.Cycles.ShouldBe(3);
    }

    [Fact]
    public void Playback_holds_a_fast_curve_to_the_most_the_mount_takes_and_goes_on()
    {
        // The Simulator's 20 s worm: ±10" at its own frequency slopes up to 3.1"/s, twice what a mount takes.
        const double fast = 20;
        var samples = new List<PecSample>();
        for (double t = 0; t < fast; t += 0.5)
            samples.Add(new PecSample(t, t / fast, 10 * Math.Sin(2 * Math.PI * t / fast)));
        var model = PecCurveFitter.ToModel(PecCurveFitter.Fit(samples), "t", DateTime.UtcNow, "Test", fast, 51_200, 0, 1, 1);
        var time = new FakeTimeProvider();
        var mount = new FakeMount { Limit = 1.5 };
        var playback = new PecPlaybackController(mount, model, time);
        double largest = 0;
        for (double t = 0; t < 2 * fast; t += 0.25)
        {
            time.Advance(TimeSpan.FromSeconds(0.25));
            mount.Steps = (long)Math.Round(t / fast * 51_200);
            playback.Step();
            playback.State.Problem.ShouldBeNull();
            largest = Math.Max(largest, Math.Abs(mount.Rate));
        }

        largest.ShouldBe(1.5, 1e-9);
    }

    [Fact]
    public void Playback_stands_aside_while_slewing()
    {
        var model = PecCurveFitter.ToModel(PecCurveFitter.Fit(Captured(2)), "t", DateTime.UtcNow, "Test", Period,
            51_200, 0, 1, 2);
        var time = new FakeTimeProvider();
        var mount = new FakeMount { Steps = 12_800 };
        var playback = new PecPlaybackController(mount, model, time);
        for (var i = 0; i < 40; i++)
        {
            time.Advance(TimeSpan.FromSeconds(0.25));
            playback.Step();
        }
        mount.Rate.ShouldNotBe(0);

        mount.Slewing = true;
        playback.Step();

        mount.Rate.ShouldBe(0);
        playback.State.Active.ShouldBeFalse();
    }

    // A playback on a fake mount that keeps what it reports for the session log.
    private static (PecPlaybackController Playback, FakeMount Mount, List<(string Message, bool Warning)> Said, Action<int> Looks) Reporting()
    {
        var model = PecCurveFitter.ToModel(PecCurveFitter.Fit(Captured(2)), "t", DateTime.UtcNow, "Test", Period,
            51_200, 0, 1, 2);
        var time = new FakeTimeProvider();
        var mount = new FakeMount { Steps = 12_800 };
        var said = new List<(string, bool)>();
        var playback = new PecPlaybackController(mount, model, time) { Report = (message, warning) => said.Add((message, warning)) };
        return (playback, mount, said, count =>
        {
            for (var i = 0; i < count; i++)
            {
                time.Advance(TimeSpan.FromSeconds(0.25));
                // On along the worm, so that the correction changes and is sent.
                mount.Steps += 500;
                playback.Step();
            }
        });
    }

    [Fact]
    public void A_failing_look_is_reported_once_and_so_is_its_recovery()
    {
        var (playback, mount, said, looks) = Reporting();
        looks(40);
        said.ShouldBeEmpty();

        mount.Limit = 0;
        looks(40);
        said.Count.ShouldBe(1, string.Join(" | ", said));
        said[0].Warning.ShouldBeTrue();
        said[0].Message.ShouldStartWith("PEC playback cannot correct: ");

        // One good look among bad ones is not a recovery.
        mount.Limit = double.MaxValue;
        looks(1);
        mount.Limit = 0;
        looks(4);
        said.Count.ShouldBe(1, string.Join(" | ", said));

        mount.Limit = double.MaxValue;
        looks(PecPlaybackController.GoodLooksToRecover);
        said.Count.ShouldBe(2, string.Join(" | ", said));
        said[1].Warning.ShouldBeFalse();
        said[1].Message.ShouldStartWith("PEC playback correcting again after ");
        playback.Summary.FailedLooks.ShouldBeGreaterThan(30);
    }

    [Fact]
    public void Standing_aside_is_reported_with_why_and_so_is_coming_back()
    {
        var (playback, mount, said, looks) = Reporting();
        looks(40);

        mount.Slewing = true;
        looks(10);
        said.Select(s => s.Message).ShouldBe(["PEC playback paused: the mount is slewing"]);
        mount.Slewing = false;
        looks(10);

        said.Select(s => s.Message).ShouldBe(["PEC playback paused: the mount is slewing", "PEC playback correcting again"]);
        playback.Summary.Pauses.ShouldBe(1);
    }

    [Fact]
    public void What_was_played_is_summed_up()
    {
        var (playback, mount, _, looks) = Reporting();
        for (var turn = 0; turn < 3 * 4; turn++)
        {
            mount.Steps = turn * 12_800;
            looks(4);
        }

        var summary = playback.Summary;
        summary.Turns.ShouldBe(playback.State.Cycles);
        summary.Turns.ShouldBeGreaterThan(1);
        summary.LargestCorrection.ShouldBeGreaterThan(0);
        summary.Pauses.ShouldBe(0);
        summary.FailedLooks.ShouldBe(0);
    }

    [Fact]
    public void Gain_and_shift_are_kept_in_range()
    {
        var model = PecCurveFitter.ToModel(PecCurveFitter.Fit(Captured(2)), "t", DateTime.UtcNow, "Test", Period, 0,
            0, 1, 2);
        var playback = new PecPlaybackController(new FakeMount(), model);

        Should.Throw<ArgumentOutOfRangeException>(() => playback.Gain = 1.3);
        Should.Throw<ArgumentOutOfRangeException>(() => playback.PhaseShiftDegrees = 181);
    }

    [Fact]
    public void The_solver_solves()
    {
        var x = LinearSolver.Solve(new double[,] { { 0, 2, 1 }, { 1, 1, 1 }, { 2, 1, 3 } }, [7, 6, 13]);

        x[0].ShouldBe(1, 1e-12);
        x[1].ShouldBe(2, 1e-12);
        x[2].ShouldBe(3, 1e-12);
    }

    [Fact]
    public void A_model_goes_out_and_comes_back_as_an_EQMOD_PEC_file()
    {
        var model = PecCurveFitter.ToModel(PecCurveFitter.Fit(Captured(3)), "Night one", DateTime.UtcNow, "Test",
            Period, 51_200, 0, 1, 3);

        var text = EqmodPecFile.Write(model);
        var back = EqmodPecFile.Read(text, "Back", DateTime.UtcNow);

        text.ShouldContain("!WormPeriod=479");
        text.ShouldContain("!StepsPerWorm=51200");
        back.WormPeriodSeconds.ShouldBe(479);
        back.StepsPerWormCycle.ShouldBe(51_200);
        back.PhaseDirection.ShouldBe(1);
        for (var i = 0; i < 36; i++) back.Error(i / 36.0).ShouldBe(model.Error(i / 36.0), 0.05);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    public void A_model_with_a_zero_phase_is_written_with_the_motor_positions_the_mount_has(int direction)
    {
        const long zero = 43_740;
        var model = PecCurveFitter.ToModel(PecCurveFitter.Fit(Captured(3)), "Night one", DateTime.UtcNow, "Test",
            Period, 51_200, zero, direction, 3);

        var back = EqmodPecFile.Read(EqmodPecFile.Write(model), "Back", DateTime.UtcNow);

        // The file's motor column is where the worm stands, not where it is from the model's own zero.
        for (var i = 0; i < 36; i++)
        {
            var phase = i / 36.0;
            var absolute = (phase * 51_200 + zero) % 51_200 / 51_200;
            back.Error(absolute).ShouldBe(model.Error(phase), 0.05);
        }
    }

    [Fact]
    public void An_EQMOD_file_as_PECPrep_writes_it_is_read()
    {
        var text = new System.Text.StringBuilder("# EQMOD HEQ5/6 V2.00w\n!WormPeriod=479\n!StepsPerWorm=51200\n# time - motor - smoothed PE\n");
        for (var t = 0; t < 479; t++)
        {
            var motor = (43_740 + (long)Math.Round(t * 51_200 / 479.0)) % 51_200;
            text.Append(System.FormattableString.Invariant($"{t} {motor} {5 * Math.Sin(2 * Math.PI * motor / 51_200.0):0.0000}\n"));
        }

        var model = EqmodPecFile.Read(text.ToString(), "PECPrep", DateTime.UtcNow);

        model.Amplitude(1).ShouldBe(5, 0.05);
        model.Error(0.25).ShouldBe(5, 0.05);
    }

    [Fact]
    public void A_quick_worms_file_of_few_lines_is_read_with_the_harmonics_it_can_hold()
    {
        // The Simulator's 20 s worm: the file has a line a second, 20, too few for the usual five harmonics.
        const double fast = 20;
        var samples = new List<PecSample>();
        for (double t = 0; t < fast; t += 0.5)
            samples.Add(new PecSample(t, t / fast, 10 * Math.Sin(2 * Math.PI * t / fast)));
        var model = PecCurveFitter.ToModel(PecCurveFitter.Fit(samples), "t", DateTime.UtcNow, "Test", fast, 51_200, 0, 1, 1);

        var back = EqmodPecFile.Read(EqmodPecFile.Write(model), "Back", DateTime.UtcNow);

        back.Amplitude(1).ShouldBe(10, 0.5);
        back.Harmonics.ShouldBeLessThan(PecModel.DefaultHarmonics);
    }

    [Fact]
    public void A_file_with_too_few_lines_is_refused_not_crashed_on()
    {
        const string keys = "!WormPeriod=20\n!StepsPerWorm=51200\n";
        Should.Throw<FormatException>(() => EqmodPecFile.Read(keys, "x", DateTime.UtcNow));
        Should.Throw<FormatException>(() => EqmodPecFile.Read(keys + "0 0 0\n1 2560 1\n", "x", DateTime.UtcNow));
    }

    [Fact]
    public void A_file_without_its_keys_is_refused()
    {
        Should.Throw<FormatException>(() => EqmodPecFile.Read("0 1 2\n1 2 3\n", "x", DateTime.UtcNow));
    }

    // Fresh errors of a curve's shape, a phase shift along: what a mount powered on elsewhere on its worm shows.
    private static List<PecSample> Moved(PecModel model, double shiftDegrees, double turns, double gain = 1, int seed = 3)
    {
        var random = new Random(seed);
        var samples = new List<PecSample>();
        for (double t = 0; t < turns * Period; t += 2)
        {
            var cycles = 0.61 + t / Period;
            var seen = gain * model.Error(WormPhaseTracker.Wrap(cycles + shiftDegrees / 360)) + 0.03 * t - 4
                       + (random.NextDouble() * 2 - 1);
            samples.Add(new PecSample(t, cycles, seen));
        }
        return samples;
    }

    private static PecModel Made() =>
        PecCurveFitter.ToModel(PecCurveFitter.Fit(Captured(3)), "t", DateTime.UtcNow, "Test", Period, 51_200, 0, 1, 3);

    [Theory]
    [InlineData(0, 1)]
    [InlineData(73, 1)]
    [InlineData(200, 0.5)]
    [InlineData(331, 0.5)]
    public void A_resync_finds_how_far_along_the_worm_the_curve_has_moved(double shift, double turns)
    {
        var model = Made();

        var found = PecResync.Find(model, Moved(model, shift, turns));

        found.Good.ShouldBeTrue();
        Math.Min(Math.Abs(found.ShiftDegrees - shift), 360 - Math.Abs(found.ShiftDegrees - shift)).ShouldBeLessThan(3);
        found.Gain.ShouldBe(1, 0.1);
        found.Explained.ShouldBeGreaterThan(0.8);
    }

    [Fact]
    public void A_resynced_curve_plays_where_the_errors_now_are()
    {
        var model = Made();
        var samples = Moved(model, 120, 1);

        var moved = PecResync.Apply(model, PecResync.Find(model, samples).ShiftDegrees);

        // At each step count the moved curve gives what was seen there, less noise, drift and offset.
        foreach (var s in samples.Where((_, i) => i % 20 == 0))
        {
            var steps = (long)Math.Round(s.Cycles * 51_200);
            var phase = WormPhaseTracker.Phase(steps, moved.ZeroPhaseSteps, moved.StepsPerWormCycle);
            moved.Error(phase).ShouldBe(model.Error(WormPhaseTracker.Wrap(s.Cycles + 120 / 360.0)), 0.6);
        }
    }

    [Fact]
    public void Errors_that_are_not_the_curve_are_not_taken_for_it()
    {
        var random = new Random(9);
        var noise = Enumerable.Range(0, 240).Select(i => new PecSample(i * 2, 0.2 + i * 2 / Period,
            random.NextDouble() * 6 - 3 + 0.02 * i)).ToList();

        PecResync.Find(Made(), noise).Good.ShouldBeFalse();
    }

    [Fact]
    public void A_source_of_the_other_sign_is_named_rather_than_fitted()
    {
        var model = Made();

        var found = PecResync.Find(model, Moved(model, 40, 1, gain: -1));

        found.Inverted.ShouldBeTrue();
        found.Good.ShouldBeFalse();
    }

    [Fact]
    public void Too_little_of_a_turn_is_refused()
    {
        var model = Made();
        Should.Throw<ArgumentException>(() => PecResync.Find(model, Moved(model, 10, 0.2)));
    }

    private sealed class FakeMount : IPecMount
    {
        public long Steps { get; set; }
        public double Rate { get; private set; }
        public bool Slewing { get; set; }
        public long GetRaMotorSteps() => Steps;
        /// <summary>The most a mount takes, as the pointing layer's; refused above it, as it does.</summary>
        public double Limit { get; set; } = double.MaxValue;
        public void SetRaRateOffsetArcsecPerSec(double arcsecPerSec) =>
            Rate = Math.Abs(arcsecPerSec) > Limit ? throw new ArgumentOutOfRangeException(nameof(arcsecPerSec)) : arcsecPerSec;
        public bool IsTracking => true;
        public bool IsSlewing => Slewing;
    }
}
