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
using GS.Mounts.Core.Astronomy;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Pointing;
using GS.Mounts.Drivers.Simulator;
using GS.Mounts.Infrastructure.PointingModel;
using GS.Mounts.PointingModel.Mathematics;
using GS.Mounts.PointingModel.Models;
using Shouldly;

namespace GS.Mounts.Drivers.Tests;

/// <summary>
/// The pointing model's service over a real pointing layer and the simulator, with the simulated mount's exact-geometry errors
/// (spec sections 3, 4 and 15): each sync rewrites the counters, and the fit must still find the errors.
/// </summary>
public sealed class PointingModelServiceTests : IDisposable
{
    private const double Deg = Math.PI / 180;

    private readonly SimulatedPointingErrors Errors = new()
    {
        IndexHourAngleArcseconds = 120,
        IndexDeclinationArcseconds = -90,
        ConeArcseconds = 110,
        NonPerpendicularArcseconds = 80,
        PolarAzimuthArcseconds = 130,
        PolarElevationArcseconds = -100,
    };

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "gs-pme-" + Guid.NewGuid().ToString("N"));
    // No limit on how far a sync may move the counters: the test rewrites them by far more than a real sync would.
    private readonly LayerHarness _h;
    private readonly PointingModelService _service;
    private readonly double[] _offset = [0, 0]; // what every counter write has added, degrees
    private readonly double[] _hidden = [0, 0]; // a move the controller never heard of, degrees
    private readonly List<string> _notices = [];

    public PointingModelServiceTests() : this(51.5)
    {
    }

    private PointingModelServiceTests(double latitude, EquatorialSystem system = EquatorialSystem.Topocentric)
    {
        _h = new(latitude: latitude, start: false, options: o => o with { SyncLimitDegrees = null, EquatorialSystem = system },
            celestial: new Precesses());
        _service = new PointingModelService(new PointingModelOptions
        {
            Slot = 1,
            Folder = _folder,
            Geometry = _h.Geometry,
            StepsPerRevolution = [_h.Driver.StepsPerRevolution(Axis.Axis1), _h.Driver.StepsPerRevolution(Axis.Axis2)],
            Fit = new PointingFitSettings { PriorCh = new(0, 1e9), PriorNp = new(0, 1e9), SystematicFloorArcsec = 1, LeaveOneOut = false },
        }, TimeProvider.System);
        _service.Notice += (_, text) => _notices.Add(text);
        _h.Layer.CounterWritten += (_, w) =>
            _offset[(int)w.Axis] += (w.StepsAfter - w.StepsBefore) * 360.0 / _h.Driver.StepsPerRevolution(w.Axis);
        // A mount left at home: its counters already say so, so that connecting writes nothing and the raw frame's zero is the sky's.
        var home = _h.Options.HomePosition;
        _h.Driver.SetAxisPosition(Axis.Axis1, (long)Math.Round(home.Axis1Degrees / 360 * _h.Driver.StepsPerRevolution(Axis.Axis1)));
        _h.Driver.SetAxisPosition(Axis.Axis2, (long)Math.Round(home.Axis2Degrees / 360 * _h.Driver.StepsPerRevolution(Axis.Axis2)));
        _service.Connect(_h.Position(), controllerLostPower: false);
        _service.Attach(_h.Layer);
        _h.Layer.Start();
        _h.Layer.Tracking = true;
    }

    public void Dispose()
    {
        _service.Dispose();
        _h.Dispose();
        try
        {
            if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    // The mount slews to a place where its telescope really points at (hours, degrees): its counters then read what the
    // simulated mount reads there, less everything the syncs have rewritten, and the state poll sees them.
    private void SlewTo(double hours, double declination, bool flipped)
    {
        var (hRead, dRead) = SimulatedPointing.Reading(Errors, _h.Options.Geometry.LatitudeDegrees * Deg, hours * 15 * Deg, declination * Deg, flipped);
        var skyHours = (flipped ? hRead - Math.PI : hRead) / Deg / 15;
        var skyDec = (flipped ? Math.PI - dRead : dRead) / Deg;
        var mount = _h.Geometry.PrimaryFromHourAngle(skyHours, skyDec);
        if (_h.Geometry.IsThroughPole(_h.Geometry.MountToApp(mount)) != flipped) mount = _h.Geometry.Alternate(mount);
        foreach (var axis in new[] { Axis.Axis1, Axis.Axis2 })
        {
            var i = (int)axis;
            var degrees = (i == 0 ? mount.Axis1Degrees : mount.Axis2Degrees) + _offset[i] + _hidden[i];
            _h.Driver.SetAxisPosition(axis, (long)Math.Round(degrees / 360 * _h.Driver.StepsPerRevolution(axis)));
        }

        _service.Observe(_h.Position());
    }

    private void Sync(double hours, double declination, bool flipped)
    {
        SlewTo(hours, declination, flipped);
        _h.Layer.SyncToCoordinates(_h.At(hours, declination));
    }

    private static readonly (double H, double Dec, bool Flipped)[] Targets =
    [
        (-3.0, 20, false), (1.5, -10, false), (4.0, 55, false), (-0.5, 35, false),
        (-2.0, 15, true), (2.5, -5, true), (0.5, 40, true), (4.5, 25, true),
        (-3.5, 45, false), (2.0, 5, false), (-1.0, 60, false), (3.0, 30, false),
        (-4.0, 10, true), (1.0, 50, true), (-2.5, -15, true), (3.5, 35, true),
    ];

    private async Task<PointingModelResult> Settled()
    {
        await _service.Drain().WaitAsync(TimeSpan.FromSeconds(120));
        return _service.Result!;
    }

    [Fact]
    public async Task Sixteen_syncs_on_both_pier_sides_with_every_counter_rewritten_recover_the_simulated_errors()
    {
        foreach (var (hours, dec, flipped) in Targets) Sync(hours, dec, flipped);

        var result = await Settled();

        result.Integrity.ShouldBe(FrameIntegrity.Valid);
        result.Included.ShouldBe(16);
        result.Fit.ShouldNotBeNull();
        result.Fit.Status.ShouldBe(FitStatus.Fitted);
        double[] truth = [120, -90, 110, 80, 130, -100];
        for (var i = 0; i < 6; i++) result.Fit.Terms[i].ShouldBe(truth[i], 2.0, $"term {i}");
    }

    // Refraction as the simulator does it, the other way about: a target lifted towards the zenith by k·tan z.
    private sealed class LiftsTowardsZenith(double arcseconds, double latitude, Func<double> siderealHours) : ICelestialTransform
    {
        public EquatorialCoordinates J2000ToTopocentric(EquatorialCoordinates j2000, ObservingSite site, DateTime utc, bool refraction = false)
        {
            if (!refraction) return j2000;
            var lst = siderealHours();
            var seen = CoordinateTransforms.ToHorizontal(lst - j2000.RightAscensionHours, j2000.DeclinationDegrees, latitude);
            var lift = arcseconds / 3600 * Math.Tan((90 - seen.AltitudeDegrees) * Deg);
            var (hours, declination) = CoordinateTransforms.ToHourAngle(seen with { AltitudeDegrees = seen.AltitudeDegrees + lift }, latitude);
            return new(((lst - hours) % 24 + 24) % 24, declination);
        }

        public EquatorialCoordinates TopocentricToJ2000(EquatorialCoordinates topocentric, ObservingSite site, DateTime utc, bool refraction = false) =>
            topocentric;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task With_the_simulator_refracting_the_errors_come_out_only_when_refraction_is_allowed_for(bool allowed)
    {
        const double k = 60;
        Errors.RefractionArcseconds = k;
        var latitude = _h.Options.Geometry.LatitudeDegrees;
        _service.Configure(o => o with
        {
            Celestial = new LiftsTowardsZenith(k, latitude, () => _h.Layer.SiderealTimeHours),
            Site = () => new ObservingSite(latitude, 0, 0),
            AddRefraction = allowed,
        });
        foreach (var (hours, dec, flipped) in Targets) Sync(hours, dec, flipped);

        var fit = (await Settled()).Fit.ShouldNotBeNull();

        double[] truth = [120, -90, 110, 80, 130, -100];
        var worst = Enumerable.Range(0, 6).Max(i => Math.Abs(fit.Terms[i] - truth[i]));
        if (allowed) worst.ShouldBeLessThan(3);
        else Math.Abs(fit.Terms[5] - truth[5]).ShouldBeGreaterThan(30, "refraction left in shows as a polar elevation error");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task South_of_the_equator_the_errors_come_out_the_same_way(bool refracting)
    {
        using var south = new PointingModelServiceTests(-33.9);
        if (refracting)
        {
            const double k = 60;
            south.Errors.RefractionArcseconds = k;
            south._service.Configure(o => o with
            {
                Celestial = new LiftsTowardsZenith(k, -33.9, () => south._h.Layer.SiderealTimeHours),
                Site = () => new ObservingSite(-33.9, 0, 0),
                AddRefraction = true,
            });
        }

        // The same sky turned over: as high above this horizon as the northern stars are above theirs.
        foreach (var (hours, dec, flipped) in Targets) south.Sync(hours, -dec, flipped);

        var fit = (await south.Settled()).Fit.ShouldNotBeNull();

        double[] truth = [120, -90, 110, 80, 130, -100];
        for (var i = 0; i < 6; i++) fit.Terms[i].ShouldBe(truth[i], 3, $"term {i}");
    }

    // J2000 as it stood on 23 December 2026: precession alone, which is all but 20″ of the difference.
    private sealed class Precesses : ICelestialTransform
    {
        private const double Jd = 2461397.6;

        public EquatorialCoordinates J2000ToTopocentric(EquatorialCoordinates j2000, ObservingSite site, DateTime utc, bool refraction = false) =>
            Precession.FromJ2000(j2000, Jd);

        public EquatorialCoordinates TopocentricToJ2000(EquatorialCoordinates topocentric, ObservingSite site, DateTime utc, bool refraction = false) =>
            Precession.ToJ2000(topocentric, Jd);
    }

    // The same syncs, spread over the given minutes, each sent in the coordinates the test names whatever the mount is set to.
    private async Task<PointingModelResult> SyncedAs(EquatorialSystem sent, double minutes)
    {
        var precesses = new Precesses();
        var latitude = _h.Options.Geometry.LatitudeDegrees;
        _service.Configure(o => o with { Celestial = precesses, Site = () => new ObservingSite(latitude, 0, 0), AddRefraction = false });
        foreach (var (hours, dec, flipped) in Targets)
        {
            _h.Clock.Advance(minutes * 60 / Targets.Length);
            SlewTo(hours, dec, flipped);
            var today = _h.At(hours, dec);
            _h.Layer.SyncToCoordinates(sent == EquatorialSystem.J2000
                ? precesses.TopocentricToJ2000(today, _h.Options.Site, default) : today);
        }

        return await Settled();
    }

    [Theory]
    [InlineData(EquatorialSystem.Topocentric, EquatorialSystem.J2000)]
    [InlineData(EquatorialSystem.J2000, EquatorialSystem.Topocentric)]
    public async Task Syncs_in_the_other_kind_of_coordinates_make_the_model_suspect(EquatorialSystem mount, EquatorialSystem sent)
    {
        using var test = new PointingModelServiceTests(51.5, mount);

        var result = await test.SyncedAs(sent, minutes: 120);

        // The harm: precession passes for a polar error of some 9′, far from the 130″ and 100″ put into the mount.
        var fit = result.Fit.ShouldNotBeNull();
        Math.Sqrt(Math.Pow(fit.Terms[4] - 130, 2) + Math.Pow(fit.Terms[5] + 100, 2)).ShouldBeGreaterThan(300);
        result.Suspect.ShouldBe(SuspectReason.Coordinates);
        result.Polar.Missing.ShouldContain(PolarCondition.Suspect);
    }

    [Theory]
    [InlineData(EquatorialSystem.Topocentric)]
    [InlineData(EquatorialSystem.J2000)]
    public async Task Syncs_in_the_coordinates_the_mount_is_set_to_are_not_suspected(EquatorialSystem system)
    {
        using var test = new PointingModelServiceTests(51.5, system);

        var result = await test.SyncedAs(system, minutes: 120);

        result.Suspect.ShouldBe(SuspectReason.None);
        result.Fit.ShouldNotBeNull().Terms[4].ShouldBe(130, 30);
    }

    [Fact]
    public async Task Syncs_taken_close_together_cannot_show_which_coordinates_they_are()
    {
        var result = await SyncedAs(EquatorialSystem.J2000, minutes: 2);

        result.Suspect.ShouldBe(SuspectReason.None);
    }

    // The drift a star at this hour angle would show with the simulated polar errors, arcseconds a minute.
    private static DriftReference Star(double hours, double offset = 0)
    {
        var h = hours * Math.PI / 12;
        return new DriftReference(h, 7.2921159e-5 * 60 * (-100 * Math.Sin(h) + 130 * Math.Cos(h)) + offset, 0.05);
    }

    [Fact]
    public async Task Polar_trusted_waits_for_a_drift_reference_then_follows_whether_it_agrees()
    {
        foreach (var (hours, dec, flipped) in Targets) Sync(hours, dec, flipped);
        var before = await Settled();

        _service.SetDriftReference([Star(-1)]);
        var agrees = await Settled();
        _service.SetDriftReference([Star(-1, offset: 4)]);
        var disagrees = await Settled();

        before.Polar.Missing.ShouldBe([PolarCondition.Drift]);
        before.Polar.PredictionRmsArcsec!.Value.ShouldBeLessThan(60);
        agrees.Polar.Reached.ShouldBeTrue();
        disagrees.Polar.Missing.ShouldBe([PolarCondition.Drift]);
    }

    [Fact]
    public async Task Measurement_trusted_needs_only_the_drift_run_once_sixteen_syncs_cover_both_sides_and_the_sky()
    {
        foreach (var (hours, dec, flipped) in Targets) Sync(hours, dec, flipped);

        var before = await Settled();
        _service.SetDriftReference([Star(-1)]);
        var agrees = await Settled();
        _service.SetDriftReference([Star(-1, offset: 4)]);
        var disagrees = await Settled();

        before.Measurement.Missing.ShouldBe([MeasurementCondition.Drift]);
        before.Measurement.PredictionRmsArcsec!.Value.ShouldBeLessThan(60);
        agrees.Measurement.Reached.ShouldBeTrue();
        agrees.Polar.Reached.ShouldBeTrue("Measurement Trusted implies Polar Trusted");
        disagrees.Measurement.Missing.ShouldBe([MeasurementCondition.Drift]);
    }

    [Fact]
    public async Task Syncs_on_one_pier_side_only_never_reach_measurement_trusted_and_the_card_can_say_why()
    {
        foreach (var (hours, dec, flipped) in Targets.Where(t => !t.Flipped)) Sync(hours, dec, flipped);
        _service.SetDriftReference([Star(-1)]);

        var result = await Settled();

        result.Measurement.Reached.ShouldBeFalse();
        result.Measurement.Missing.ShouldContain(MeasurementCondition.PierSides);
    }

    [Fact]
    public async Task A_star_measured_again_replaces_its_reference_and_a_second_star_joins_it()
    {
        foreach (var (hours, dec, flipped) in Targets) Sync(hours, dec, flipped);
        _service.SetDriftReference("Azimuth", Star(-1, offset: 4));
        _service.SetDriftReference("Azimuth", Star(-1));
        (await Settled()).Polar.Reached.ShouldBeTrue("the later run of the same star replaced the bad one");

        _service.SetDriftReference("Altitude", Star(2));

        (await Settled()).Polar.Reached.ShouldBeTrue("two agreeing stars are one combined test");
    }

    [Fact]
    public async Task Moving_the_pole_starts_a_new_frame_without_the_old_syncs_or_drift_runs()
    {
        foreach (var (hours, dec, flipped) in Targets) Sync(hours, dec, flipped);
        _service.SetDriftReference("Azimuth", Star(-1));
        var before = await Settled();

        _service.PoleAdjusted();

        var after = await Settled();
        after.FrameId.ShouldNotBe(before.FrameId);
        after.Included.ShouldBe(0);
        after.Polar.Reached.ShouldBeFalse();
        after.Polar.DriftStatistic.ShouldBeNull();
        _notices.ShouldContain(n => n.Contains("poleAdjusted"));
    }

    [Fact]
    public async Task A_new_setup_takes_the_drift_reference_with_it()
    {
        foreach (var (hours, dec, flipped) in Targets) Sync(hours, dec, flipped);
        _service.SetDriftReference([Star(-1)]);
        (await Settled()).Polar.Reached.ShouldBeTrue();

        _service.NewSetup();

        var after = await Settled();
        after.Polar.Reached.ShouldBeFalse();
        after.Polar.Missing.ShouldContain(PolarCondition.Drift);
    }

    [Fact]
    public async Task A_resync_to_home_in_the_middle_changes_nothing_about_the_fit()
    {
        foreach (var (hours, dec, flipped) in Targets.Take(8)) Sync(hours, dec, flipped);
        _h.Layer.Tracking = false;
        _h.Layer.ReSyncToHome();
        _h.Layer.Tracking = true;
        foreach (var (hours, dec, flipped) in Targets.Skip(8)) Sync(hours, dec, flipped);

        var result = await Settled();

        result.Included.ShouldBe(16);
        double[] truth = [120, -90, 110, 80, 130, -100];
        for (var i = 0; i < 6; i++) result.Fit!.Terms[i].ShouldBe(truth[i], 2.0, $"term {i}");
    }

    [Fact]
    public async Task Each_sync_is_logged_with_its_raw_angles_and_the_log_survives_a_restart()
    {
        foreach (var (hours, dec, flipped) in Targets.Take(6)) Sync(hours, dec, flipped);
        await Settled();
        _service.Disconnect(orderly: true);
        await Settled();
        _service.Detach();

        var back = new PointingModelStorage(_folder) { PointsFile = "Model 1a.points.jsonl" }.LoadPoints([]);

        back.Count.ShouldBe(6);
        back.ShouldAllBe(r => r.Inclusion == Inclusion.Included && r.FrameId == _service.Result!.FrameId);
        back.ShouldAllBe(r => r.RawDegrees.Length == 2 && double.IsFinite(r.RawDegrees[0]));
    }

    [Fact]
    public async Task A_sync_whose_second_write_fails_makes_no_record_and_leaves_the_frame_uncertain()
    {
        foreach (var (hours, dec, flipped) in Targets.Take(6)) Sync(hours, dec, flipped);
        await Settled();
        SlewTo(2.2, 22, flipped: false);
        _h.Link.Alter = command => command.StartsWith("setdegrees|2", StringComparison.Ordinal) ? "nosuchcommand" : command;

        Should.Throw<Exception>(() => _h.Layer.SyncToCoordinates(_h.At(2.2, 22)));
        _h.Link.Alter = null;

        var result = await Settled();
        result.Integrity.ShouldBe(FrameIntegrity.Uncertain);
        result.Included.ShouldBe(6);
        result.Provisional.ShouldBe(0);
    }

    [Fact]
    public async Task After_an_uncertain_reconnect_two_syncs_the_model_predicts_make_the_frame_valid_again()
    {
        foreach (var (hours, dec, flipped) in Targets.Take(8)) Sync(hours, dec, flipped);
        await Settled();
        _service.Disconnect(orderly: false); // as a killed process leaves it
        await Settled();
        _service.Connect(_h.Position(), controllerLostPower: null);
        (await Settled()).Integrity.ShouldBe(FrameIntegrity.Uncertain);

        Sync(-1.0, 60, false);
        (await Settled()).Provisional.ShouldBe(1);
        Sync(3.0, 30, false);

        var result = await Settled();
        result.Integrity.ShouldBe(FrameIntegrity.Valid);
        result.Included.ShouldBe(10);
        result.Provisional.ShouldBe(0);
    }

    // Twelve good syncs, then the mount slips by half a degree and the next two syncs show it.
    private async Task<PointingModelResult> AfterAClutchSlip()
    {
        foreach (var (hours, dec, flipped) in Targets.Take(12)) Sync(hours, dec, flipped);
        await Settled();
        _hidden[0] = 0.5;
        foreach (var (hours, dec, flipped) in Targets.Skip(12).Take(2)) Sync(hours, dec, flipped);
        return await Settled();
    }

    [Fact]
    public async Task A_sound_model_never_asks_about_a_move_and_says_move_detection_is_on()
    {
        foreach (var (hours, dec, flipped) in Targets) Sync(hours, dec, flipped);

        var result = await Settled();

        result.Move.On.ShouldBeTrue();
        result.Move.Prompt.ShouldBeFalse();
        _notices.ShouldContain("MoveDetection|On");
        _notices.ShouldNotContain(n => n.Contains("Move detected"));
    }

    [Fact]
    public async Task Two_syncs_that_miss_in_one_direction_make_the_reference_uncertain_and_ask_whether_the_mount_moved()
    {
        var result = await AfterAClutchSlip();

        result.Move.Prompt.ShouldBeTrue();
        result.Integrity.ShouldBe(FrameIntegrity.Uncertain);
        result.Included.ShouldBe(12, "the two that showed the move wait with the next ones");
        result.Provisional.ShouldBe(2);
        result.Move.On.ShouldBeFalse();
        _notices.Count(n => n.Contains("Move detected")).ShouldBe(1);
    }

    [Theory]
    [InlineData(false, "(moved)")]
    [InlineData(true, "(telescopeChanged)")]
    public async Task Answering_the_prompt_starts_a_new_frame_and_the_old_one_is_kept(bool telescopeChanged, string reason)
    {
        var before = await AfterAClutchSlip();

        _service.AnswerMove(telescopeChanged);

        var after = await Settled();
        after.FrameId.ShouldNotBe(before.FrameId);
        after.Move.Prompt.ShouldBeFalse();
        after.Included.ShouldBe(0);
        _notices.ShouldContain(n => n.Contains(reason));
        (await _service.Measurements()).Count(r => r.FrameId == before.FrameId).ShouldBe(14);
    }

    [Fact]
    public async Task An_unanswered_prompt_starts_a_new_frame_after_two_more_syncs_that_disagree()
    {
        var before = await AfterAClutchSlip();

        foreach (var (hours, dec, flipped) in Targets.Skip(14).Take(2)) Sync(hours, dec, flipped);

        var after = await Settled();
        after.FrameId.ShouldNotBe(before.FrameId);
        after.Move.Prompt.ShouldBeFalse();
        _notices.ShouldContain(n => n.Contains("started automatically"));
    }

    [Fact]
    public async Task Syncs_that_agree_again_clear_the_prompt_and_keep_the_frame()
    {
        var before = await AfterAClutchSlip();
        _hidden[0] = 0; // the mount went back, or the two syncs were two bad ones

        foreach (var (hours, dec, flipped) in Targets.Skip(14).Take(2)) Sync(hours, dec, flipped);

        var after = await Settled();
        after.FrameId.ShouldBe(before.FrameId);
        after.Move.Prompt.ShouldBeFalse();
        after.Integrity.ShouldBe(FrameIntegrity.Valid);
        // The two that showed the "move" rejoined, and the outlier check puts them on the list of suspects.
        (after.Included + after.Outliers.Count(o => !o.Pinned)).ShouldBe(16);
        after.Included.ShouldBeGreaterThanOrEqualTo(14);
    }

    [Fact]
    public async Task While_the_model_is_not_fitted_a_move_raises_no_prompt_and_the_card_can_say_why()
    {
        foreach (var (hours, dec, flipped) in Targets.Take(3)) Sync(hours, dec, flipped);
        _hidden[0] = 1.0;

        Sync(Targets[3].H, Targets[3].Dec, Targets[3].Flipped);

        var result = await Settled();
        result.Move.On.ShouldBeFalse();
        result.Move.Prompt.ShouldBeFalse();
        _notices.ShouldContain(n => n.StartsWith("MoveDetection|Off") && n.Contains("not yet fitted"));
        _notices.ShouldNotContain(n => n.Contains("Move detected"));
    }

    // Five syncs in one band of declination on one pier side, so that the index-only fit leaves little of cone and polar error.
    private static readonly (double H, double Dec, bool Flipped)[] Band = [(-3, 20, false), (-1, 25, false), (1, 22, false), (2, 24, false), (3, 21, false)];

    [Fact]
    public async Task A_frame_that_never_fitted_stays_after_a_break_when_two_syncs_agree_with_it()
    {
        foreach (var (hours, dec, flipped) in Band.Take(3)) Sync(hours, dec, flipped);
        var before = (await Settled()).FrameId;
        _service.Disconnect(orderly: false);
        await Settled();
        _service.Connect(_h.Position(), controllerLostPower: null);

        foreach (var (hours, dec, flipped) in Band.Skip(3)) Sync(hours, dec, flipped);

        var result = await Settled();
        result.FrameId.ShouldBe(before);
        result.Integrity.ShouldBe(FrameIntegrity.Valid);
        result.Included.ShouldBe(5);
    }

    [Fact]
    public async Task A_frame_that_never_fitted_gets_a_new_frame_when_the_syncs_after_the_break_are_stepped_off()
    {
        foreach (var (hours, dec, flipped) in Band.Take(3)) Sync(hours, dec, flipped);
        var before = (await Settled()).FrameId;
        _service.Disconnect(orderly: false);
        await Settled();
        _service.Connect(_h.Position(), controllerLostPower: null);
        _hidden[0] = 0.3;

        foreach (var (hours, dec, flipped) in Band.Skip(3)) Sync(hours, dec, flipped);

        var result = await Settled();
        result.FrameId.ShouldNotBe(before);
        _notices.ShouldContain(n => n.Contains("did not agree"));
    }

    // Twelve good syncs, one the telescope was knocked for, and three more good ones.
    private async Task<PointingModelResult> WithOneWildSync()
    {
        foreach (var (hours, dec, flipped) in Targets.Take(12)) Sync(hours, dec, flipped);
        _hidden[0] = 0.5;
        Sync(Targets[12].H, Targets[12].Dec, Targets[12].Flipped);
        _hidden[0] = 0;
        foreach (var (hours, dec, flipped) in Targets.Skip(13).Take(3)) Sync(hours, dec, flipped);
        return await Settled();
    }

    [Fact]
    public async Task The_sky_plot_has_every_sync_with_what_the_model_leaves_over_and_the_wild_one_stands_out()
    {
        var result = await WithOneWildSync();

        result.Sky.Count.ShouldBe(16);
        var wild = result.Sky.Single(s => s.Inclusion == Inclusion.Gross);
        Math.Sqrt(wild.Residual![0] * wild.Residual[0] + wild.Residual[1] * wild.Residual[1]).ShouldBeGreaterThan(600);
        foreach (var good in result.Sky.Where(s => s.Inclusion == Inclusion.Included))
            Math.Sqrt(good.Residual![0] * good.Residual[0] + good.Residual[1] * good.Residual[1]).ShouldBeLessThan(5, "the true errors are in the model");
        // On the sky, whichever pier side: the first target is 3 h east of the meridian at 20°.
        result.Sky[0].HourAngle.ShouldBe(-3 * Math.PI / 12, 0.01);
        result.Sky[0].Declination.ShouldBe(20 * Math.PI / 180, 0.01);
    }

    [Fact]
    public async Task A_flexure_the_model_has_no_term_for_raises_the_pattern_flag_and_excludes_nothing()
    {
        Errors.FlexureArcseconds = 600;
        foreach (var (hours, dec, flipped) in Targets) Sync(hours, dec, flipped);

        var result = await Settled();

        result.Pattern.ShouldNotBeNull("flexure lowers the telescope the same way on the sky whichever pier side it is on");
        Math.Abs(result.Pattern!.Correlation).ShouldBeGreaterThan(0.6);
        result.Outliers.ShouldBeEmpty("a pattern is not an isolated bad sync");
        result.Included.ShouldBe(Targets.Length);
        _notices.ShouldContain(n => n.StartsWith("Pattern|On"));
    }

    [Fact]
    public async Task With_only_the_modelled_errors_there_is_no_pattern()
    {
        foreach (var (hours, dec, flipped) in Targets) Sync(hours, dec, flipped);

        var result = await Settled();

        result.Pattern.ShouldBeNull("the leftovers are a tenth of an arcsecond, which line up by chance");
        _notices.ShouldNotContain(n => n.StartsWith("Pattern|"));
    }

    [Fact]
    public async Task The_pre_fit_rms_is_what_the_index_alone_leaves_and_is_never_less_than_the_fit()
    {
        var result = await WithOneWildSync();

        result.PreFitRms.ShouldNotBeNull().ShouldBeGreaterThan(result.Fit!.RmsArcsec);
    }

    [Fact]
    public async Task The_next_useful_sync_follows_the_coverage_of_the_syncs_in_the_fit()
    {
        (await Settled()).Next.ShouldBeNull();

        foreach (var (hours, dec, flipped) in Targets) Sync(hours, dec, flipped);
        var covered = await Settled();

        covered.Next.ShouldNotBeNull();
        Math.Abs(covered.Next!.HourAngleHours).ShouldBeLessThanOrEqualTo(NextMeasurement.MaxHourAngle);
        covered.Next.DeclinationDegrees.ShouldBeInRange(-90, 90);
    }

    [Fact]
    public async Task A_new_setup_keeps_the_old_frame_for_the_history_and_starts_a_new_one()
    {
        foreach (var (hours, dec, flipped) in Targets) Sync(hours, dec, flipped);
        var first = await Settled();
        first.Frames.Select(f => (f.Number, f.Current)).ToArray().ShouldBe([(1, true)]);
        first.Steps.ShouldNotBeEmpty();
        first.Steps[^1].Count.ShouldBe(first.Included);

        _service.NewSetup();
        var fresh = await Settled();

        fresh.Frames.Select(f => (f.Number, f.Current)).ToArray().ShouldBe([(1, false), (2, true)]);
        fresh.Frames[0].Fit!.Terms.ShouldBe(first.Fit!.Terms, "the old frame keeps its terms");
        fresh.Frames[1].Fit.ShouldBeNull();
        fresh.Steps.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_new_frame_starts_without_a_pre_fit()
    {
        foreach (var (hours, dec, flipped) in Targets) Sync(hours, dec, flipped);
        (await Settled()).PreFitRms.ShouldNotBeNull();

        _service.NewSetup();
        (await Settled()).PreFitRms.ShouldBeNull();
    }

    [Fact]
    public async Task The_prediction_check_says_what_was_predicted_what_was_found_and_how_far_off()
    {
        var result = await WithOneWildSync();

        result.Checks.ShouldNotBeEmpty();
        result.Checks.Count.ShouldBeLessThan(16, "the first syncs had no fitted model to predict from");
        foreach (var check in result.Checks.Where(c => c.Inclusion == Inclusion.Included))
        {
            check.Miss.ShouldBeLessThan(30, "the simulator's errors are fixed, so a fitted model predicts well");
            Math.Abs(check.Predicted - check.Actual).ShouldBeLessThanOrEqualTo(check.Miss + 1e-6, "the miss is the distance between the two vectors");
        }

        var wild = result.Checks.Single(c => c.Inclusion == Inclusion.Gross);
        wild.Miss.ShouldBeGreaterThan(600);
        wild.Actual.ShouldBeGreaterThan(wild.Predicted + 500, "the wild one was found far from where the model said");
        result.PredictionLimit.ShouldBe(60);
    }

    [Fact]
    public async Task A_flipped_sync_is_placed_where_the_telescope_pointed_on_the_sky()
    {
        foreach (var (hours, dec, flipped) in Targets) Sync(hours, dec, flipped);

        var result = await Settled();

        for (var i = 0; i < Targets.Length; i++)
        {
            result.Sky[i].HourAngle.ShouldBe(Targets[i].H * Math.PI / 12, 0.02, $"sync {i}");
            result.Sky[i].Declination.ShouldBe(Targets[i].Dec * Math.PI / 180, 0.02, $"sync {i}");
        }
    }

    [Fact]
    public async Task With_recording_off_syncs_make_no_measurements_but_the_frame_is_still_tracked()
    {
        foreach (var (hours, dec, flipped) in Targets.Take(6)) Sync(hours, dec, flipped);
        await Settled();
        _service.Configure(o => o with { RecordMeasurements = false });
        foreach (var (hours, dec, flipped) in Targets.Skip(6).Take(4)) Sync(hours, dec, flipped);
        var off = await Settled();

        _service.Configure(o => o with { RecordMeasurements = true });
        foreach (var (hours, dec, flipped) in Targets.Skip(10).Take(3)) Sync(hours, dec, flipped);
        var on = await Settled();

        (await _service.Measurements()).Count.ShouldBe(9);
        off.Included.ShouldBe(6);
        on.Integrity.ShouldBe(FrameIntegrity.Valid, "the counter writes of the unrecorded syncs were tracked");
        on.Included.ShouldBe(9);
        on.Outliers.ShouldBeEmpty("no later sync is thrown by the ones that were not recorded");
    }

    [Fact]
    public async Task New_thresholds_take_effect_at_once_and_the_status_follows()
    {
        foreach (var (hours, dec, flipped) in Targets) Sync(hours, dec, flipped);
        _service.SetDriftReference([Star(-1)]);
        var trusted = await Settled();

        _service.Configure(o => o with { MeasurementTrust = new MeasurementTrustSettings { MinMeasurements = 30 } });
        var stricter = await Settled();
        _service.Configure(o => o with { PolarTrust = new PolarTrustSettings { MinMeasurements = 50 } });
        var stricterStill = await Settled();

        trusted.Measurement.Reached.ShouldBeTrue();
        stricter.Measurement.Missing.ShouldBe([MeasurementCondition.Measurements]);
        stricter.Polar.Reached.ShouldBeTrue();
        stricterStill.Polar.Missing.ShouldContain(PolarCondition.Measurements);
        stricterStill.Measurement.Reached.ShouldBeFalse();
    }

    [Fact]
    public async Task A_wild_sync_is_set_aside_as_gross_and_the_fit_keeps_the_true_errors()
    {
        var result = await WithOneWildSync();

        result.Included.ShouldBe(15);
        var wild = result.Outliers.ShouldHaveSingleItem();
        wild.Inclusion.ShouldBe(Inclusion.Gross);
        wild.ErrorArcsec!.Value.ShouldBeGreaterThan(600);
        double[] truth = [120, -90, 110, 80, 130, -100];
        for (var i = 0; i < 6; i++) result.Fit!.Terms[i].ShouldBe(truth[i], 3.0, $"term {i}");
        (await _service.Measurements()).Count.ShouldBe(16, "it is kept");
    }

    [Fact]
    public async Task The_person_can_include_it_and_set_it_aside_again_and_the_choice_is_kept()
    {
        var wild = (await WithOneWildSync()).Outliers.Single().Id;

        _service.SetIncluded(wild, true);
        var kept = await Settled();
        _service.SetIncluded(wild, false);
        var aside = await Settled();

        kept.Included.ShouldBe(16);
        kept.Outliers.Single().Pinned.ShouldBeTrue("kept against the flag: later checks leave it in");
        aside.Included.ShouldBe(15);
        aside.Outliers.Single().Inclusion.ShouldBe(Inclusion.User);
        var onDisk = new PointingModelStorage(_folder) { PointsFile = "Model 1a.points.jsonl" }.LoadPoints([]);
        onDisk.Single(r => r.Id == wild).Inclusion.ShouldBe(Inclusion.User);
    }

    [Fact]
    public async Task A_sound_model_is_not_suspect_and_a_move_it_cannot_predict_makes_it_so_within_two_syncs()
    {
        foreach (var (hours, dec, flipped) in Targets.Take(12)) Sync(hours, dec, flipped);
        _service.SetDriftReference([Star(-1)]);
        var sound = await Settled();
        _hidden[0] = 0.5; // the mount was knocked: half a degree on the hour-angle axis, which nothing reported

        Sync(Targets[12].H, Targets[12].Dec, Targets[12].Flipped);
        Sync(Targets[13].H, Targets[13].Dec, Targets[13].Flipped);
        var two = await Settled();

        sound.Suspect.ShouldBe(SuspectReason.None);
        sound.Polar.Reached.ShouldBeTrue();
        // Which trigger fires first depends on the data: a very tight model's residual doubles at the first bad point.
        two.Suspect.ShouldNotBe(SuspectReason.None);
        two.Polar.Missing.ShouldContain(PolarCondition.Suspect);
        two.Polar.Reached.ShouldBeFalse();
        two.Measurement.Missing.ShouldContain(MeasurementCondition.Suspect);
        _notices.Count(n => n.Contains("suspect")).ShouldBe(1);
    }

    [Fact]
    public async Task An_unconfirmed_reference_makes_it_suspect_until_two_syncs_agree_with_the_model()
    {
        foreach (var (hours, dec, flipped) in Targets.Take(8)) Sync(hours, dec, flipped);
        await Settled();
        _service.Disconnect(orderly: false);
        await Settled();
        _service.Connect(_h.Position(), controllerLostPower: null);

        var uncertain = await Settled();
        foreach (var (hours, dec, flipped) in Targets.Skip(8).Take(2)) Sync(hours, dec, flipped);
        var confirmed = await Settled();

        uncertain.Integrity.ShouldBe(FrameIntegrity.Uncertain);
        uncertain.Suspect.ShouldBe(SuspectReason.Integrity);
        confirmed.Integrity.ShouldBe(FrameIntegrity.Valid);
        confirmed.Suspect.ShouldBe(SuspectReason.None);
    }

    [Fact]
    public async Task After_an_uncertain_reconnect_syncs_the_model_cannot_predict_start_a_new_frame_after_four()
    {
        foreach (var (hours, dec, flipped) in Targets.Take(8)) Sync(hours, dec, flipped);
        var before = (await Settled()).FrameId;
        _service.Disconnect(orderly: false);
        await Settled();
        _service.Connect(_h.Position(), controllerLostPower: null);
        await Settled();
        _hidden[0] = 1.0; // the telescope was moved by hand: a degree on the hour-angle axis

        foreach (var (hours, dec, flipped) in Targets.Skip(8).Take(4)) Sync(hours, dec, flipped);

        var result = await Settled();
        result.FrameId.ShouldNotBe(before);
        result.Integrity.ShouldBe(FrameIntegrity.Valid);
        result.Included.ShouldBe(0);
        _notices.ShouldContain(n => n.Contains("new one was started"));
        var all = await _service.Measurements();
        all.Count(r => r.FrameId == before && r.Inclusion == Inclusion.Provisional).ShouldBe(4);
    }

    [Fact]
    public async Task A_new_model_starts_empty_in_the_same_frame_and_the_first_keeps_its_measurements()
    {
        foreach (var (hours, dec, flipped) in Targets[..4]) Sync(hours, dec, flipped);
        var first = await Settled();

        _ = _service.CreateModel("Esprit 100", "Esprit");
        var empty = await Settled();
        Sync(2.0, 5, false);
        var second = await Settled();
        _ = _service.SelectModel(first.ModelId);
        var back = await Settled();

        empty.ModelId.ShouldNotBe(first.ModelId);
        empty.FrameId.ShouldBe(first.FrameId);
        (empty.Included, second.Included, back.Included).ShouldBe((0, 1, 4));
        back.Models.Select(m => m.Name).ShouldBe(["Model 1a", "Esprit 100"]);
    }

    [Fact]
    public async Task Each_model_is_scored_by_its_latest_series_that_can_be_judged_whether_or_not_it_is_in_use()
    {
        var lines = Lines();
        foreach (var (hours, dec, flipped) in Targets[..6]) Sync(hours, dec, flipped);
        var early = await Settled();
        foreach (var (hours, dec, flipped) in Targets[6..]) Sync(hours, dec, flipped);
        var full = await Settled();
        _service.NewSetup();
        var fresh = await Settled();
        _service.PositionJumped(_h.Position());
        var doubtful = await Settled();
        _ = _service.CreateModel("Other", "");
        var other = await Settled();
        _ = _service.SelectModel(full.ModelId);
        var back = await Settled();

        var first = full.ModelId;
        early.Summaries[first].Score.ShouldSatisfyAllConditions(
            s => s.Score.ShouldBe(0), s => s.Reason.ShouldBe(ModelScoreReason.Unchecked), s => s.Checked.ShouldBe(1));
        full.Summaries[first].Score.ShouldSatisfyAllConditions(
            s => s.Reason.ShouldBe(ModelScoreReason.Rated), s => s.Score.ShouldBe(100), s => s.Checked.ShouldBe(ModelScoring.JudgedChecks));
        full.Summaries[first].FromEarlierSeries.ShouldBeFalse();
        // A new series has nothing to judge yet: the model keeps the score of the latest series that can be judged, and says so.
        fresh.Summaries[first].Score.Score.ShouldBe(100);
        fresh.Summaries[first].FromEarlierSeries.ShouldBeTrue();
        // A position in doubt, as after every connect, does not take the model out of the running: it is marked instead.
        doubtful.Summaries[first].Score.Score.ShouldBe(100);
        doubtful.Summaries[first].Unconfirmed.ShouldBeTrue();
        fresh.Summaries[first].Unconfirmed.ShouldBeFalse();
        // Picking a model, or putting it aside, does not change what it scores.
        other.Summaries[first].Score.Score.ShouldBe(100);
        other.Summaries[other.ModelId].Score.Reason.ShouldBe(ModelScoreReason.TooFewSyncs);
        back.Summaries[first].Score.Score.ShouldBe(100);
        lock (lines)
        {
            lines.ShouldContain(l => l.StartsWith("score|model=Model 1a|score=0|reason=Unchecked|", StringComparison.Ordinal));
            lines.ShouldContain(l => l.StartsWith("score|model=Model 1a|score=100|reason=Rated|", StringComparison.Ordinal));
            lines.Count(l => l.StartsWith("score|", StringComparison.Ordinal)).ShouldBeLessThan(Targets.Length, "written when it changes, not at every sync");
        }
    }

    [Fact]
    public async Task Changing_model_while_the_reference_is_uncertain_starts_a_new_frame()
    {
        Sync(-3.0, 20, false);
        var first = await Settled();
        _service.PositionJumped(_h.Position());

        _ = _service.CreateModel("Other", "");
        var result = await Settled();

        result.FrameId.ShouldNotBe(first.FrameId);
        result.Integrity.ShouldBe(FrameIntegrity.Valid);
    }

    [Fact]
    public async Task Deleting_the_active_model_moves_to_another_and_undo_restores_the_same_fit()
    {
        foreach (var (hours, dec, flipped) in Targets) Sync(hours, dec, flipped);
        var before = await Settled();
        var changes = new List<Guid>();
        _service.ModelChanged += (_, id) => changes.Add(id);

        _ = _service.DeleteModel(before.ModelId);
        var after = await Settled();
        _ = _service.UndoDelete(before.ModelId);
        _ = _service.SelectModel(before.ModelId);
        var restored = await Settled();

        after.ModelId.ShouldNotBe(before.ModelId);
        after.Included.ShouldBe(0);
        after.DeletedModels.ShouldHaveSingleItem().Measurements.ShouldBe(16);
        restored.Included.ShouldBe(16);
        restored.Fit!.Terms.ShouldBe(before.Fit!.Terms);
        changes.ShouldBe([after.ModelId, before.ModelId]);
    }

    // The frame is saved after each sync, which says nothing of the points log.
    [Fact]
    public async Task Syncs_that_cannot_be_written_are_warned_of_though_the_frame_is_and_are_written_when_they_can_be()
    {
        Sync(-3.0, 20, false);
        await Settled();
        var warnings = new List<string>();
        _service.StorageWarning += (_, text) => warnings.Add(text);
        var log = Path.Combine(_folder, "Model 1a.points.jsonl");

        using (new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            foreach (var hours in new[] { -2.0, -1.0, 1.0, 2.0 })
            {
                Sync(hours, 10, false);
                await Settled();
            }
        }

        warnings.ShouldHaveSingleItem().ShouldBe(
            "The last syncs of the pointing model Model 1a are in use but could not be saved yet: another program holds "
            + "Model 1a.points.jsonl. They are tried again as the mount tracks and when it disconnects");
        Sync(3.0, 20, false);
        await Settled();
        File.ReadAllLines(log).Length.ShouldBeGreaterThanOrEqualTo(6);
    }

    [Fact]
    public async Task Renaming_the_active_model_keeps_it_recording_under_the_new_name()
    {
        Sync(-3.0, 20, false);
        var before = await Settled();

        _ = _service.ChangeModel(before.ModelId, "Renamed", "Esprit", "");
        Sync(1.5, -10, false);
        var after = await Settled();

        after.ModelId.ShouldBe(before.ModelId);
        after.Included.ShouldBe(2);
        File.ReadAllLines(Path.Combine(_folder, "Renamed.points.jsonl")).Length.ShouldBeGreaterThanOrEqualTo(2);
        File.Exists(Path.Combine(_folder, "Model 1a.points.jsonl")).ShouldBeFalse();
    }

    [Fact]
    public async Task A_new_model_or_a_copy_left_with_a_name_in_use_gets_the_next_letter()
    {
        string Active(PointingModelResult r) => r.Models.Single(m => m.Id == r.ModelId).Name;

        var first = await Settled();
        _ = _service.CreateModel(Active(first), "");   // the box as it stands
        var second = await Settled();
        _ = _service.CreateModel(" ", "");
        var third = await Settled();
        _ = _service.CreateModel("Esprit", "");        // a name typed in is taken as it is
        var named = await Settled();
        _ = _service.CopyModel(third.ModelId, Active(third));
        _ = _service.CopyModel(named.ModelId, "Esprit");
        var copied = await Settled();

        (Active(first), Active(second), Active(third), Active(named)).ShouldBe(("Model 1a", "Model 1b", "Model 1c", "Esprit"));
        copied.Models.Select(m => m.Name).ShouldBe(["Model 1a", "Model 1b", "Model 1c", "Esprit", "Model 1d", "Esprit (2)"], ignoreOrder: true);
    }

    [Fact]
    public async Task Deleting_a_series_takes_that_one_only_and_nothing_is_carried_from_it()
    {
        var lines = Lines();
        foreach (var (hours, dec, flipped) in Targets) Sync(hours, dec, flipped);
        var first = await Settled();
        _service.NewSetup();
        Sync(-3.0, 20, false);
        Sync(-1.5, 40, false);
        var second = await Settled();
        _service.NewSetup();
        Sync(1.5, 30, false);
        var before = await Settled();

        _service.DeleteSeries(before.FrameId);   // the current one stays
        var same = await Settled();
        _service.DeleteSeries(first.FrameId);
        var after = await Settled();

        same.Measurements.ShouldBe(19);
        (before.EarlierSyncs, before.Carried is null).ShouldBe((18, false));
        before.Frames.Select(f => f.Syncs).ShouldBe([16, 2, 1]);
        (after.EarlierSyncs, after.Measurements, after.FrameId, after.Carried is null).ShouldBe((2, 3, before.FrameId, true));
        after.Frames.Select(f => f.FrameId).ShouldBe([second.FrameId, before.FrameId]);
        (await _service.Measurements()).ShouldAllBe(r => r.FrameId != first.FrameId);
        // Gone from the log too, so a restart does not bring it back. The log as it was is kept beside it.
        var log = Path.Combine(_folder, "Model 1a.points.jsonl");
        File.ReadAllLines(log).ShouldAllBe(l => !l.Contains(first.FrameId.ToString()));
        File.ReadAllText(log + ".bak").ShouldContain(first.FrameId.ToString());
        lines.ShouldContain($"action|deleteSeries|model=Model 1a|series={first.FrameId.ToString("N")[..8]}|syncs=16");
    }

    // Sixteen syncs, then a new series with the axes' zeros somewhere else, as after the mount is switched off and on.
    private async Task<PointingModelResult> ASeriesThenNewZeros()
    {
        foreach (var (hours, dec, flipped) in Targets) Sync(hours, dec, flipped);
        var first = await Settled();
        _service.NewSetup();
        _hidden[0] = 0.7;
        _hidden[1] = -0.4;
        await Settled();
        return first;
    }

    [Fact]
    public async Task A_series_copied_forward_waits_for_three_new_syncs_and_then_brings_its_own()
    {
        var lines = Lines();
        var first = await ASeriesThenNewZeros();
        _service.CopyForward(first.FrameId);
        var begun = await Settled();
        Sync(-3.0, 40, false);
        Sync(2.0, 10, false);
        var two = await Settled();
        Sync(1.0, 30, true);
        var three = await Settled();

        begun.FrameId.ShouldNotBe(first.FrameId);
        begun.Series.Reason.ShouldBe("copyForward");
        (two.Included, two.Copying.ShouldNotBeNull().Have, two.Copying!.Needed, two.Copying.Syncs, two.Copying.Disagrees).ShouldBe((2, 2, 3, 16, false));
        two.Copying.Source.ShouldBe(first.FrameId);
        three.Copying.ShouldBeNull();
        three.Included.ShouldBe(19);
        // The zeros were found: the old syncs sit with the new, and the rest of the model is as it was.
        var fit = three.Fit.ShouldNotBeNull();
        fit.RmsArcsec.ShouldBeLessThan(30);
        Math.Abs(fit.Terms[0] - first.Fit!.Terms[0]).ShouldBe(0.7 * 3600, 300);
        Math.Abs(fit.Terms[1] - first.Fit.Terms[1]).ShouldBe(0.4 * 3600, 300);
        fit.Terms[2].ShouldBe(first.Fit.Terms[2], 30);
        fit.Terms[4].ShouldBe(first.Fit.Terms[4], 30);
        fit.Terms[5].ShouldBe(first.Fit.Terms[5], 30);
        // The series copied from is left as it was, and is not also counted as a prior for its own copy.
        three.Frames.Single(f => f.FrameId == first.FrameId).Included.ShouldBe(16);
        three.Carried.ShouldBeNull();
        var summary = three.Summaries[three.ModelId];
        (summary.ScoredSeries, summary.Score.Score, summary.Included).ShouldBe((three.FrameId, 100, 19));
        three.Frames[^1].FrameId.ShouldBe(three.FrameId);
        lines.ShouldContain($"action|copyForward|model=Model 1a|from={first.FrameId.ToString("N")[..8]}|into={three.FrameId.ToString("N")[..8]}|syncs=16");
        lines.ShouldContain(l => l.StartsWith("copy|done|") && l.Contains("syncs=16"));
    }

    [Fact]
    public async Task New_syncs_that_do_not_agree_leave_the_old_ones_out_until_they_do()
    {
        var lines = Lines();
        var first = await ASeriesThenNewZeros();
        _service.CopyForward(first.FrameId);
        Sync(-3.0, 40, false);
        Sync(2.0, 10, false);
        _hidden[0] += 0.3;   // the third is not in step with the other two
        Sync(1.0, 30, true);
        var refused = await Settled();
        _hidden[0] -= 0.3;
        var bad = (await _service.Measurements()).Where(r => r.FrameId == refused.FrameId).MaxBy(r => r.Utc)!;
        _service.SetIncluded(bad.Id, false);
        var waiting = await Settled();
        Sync(3.2, 15, false);
        var after = await Settled();

        refused.Copying.ShouldNotBeNull().Disagrees.ShouldBeTrue();
        refused.Included.ShouldBe(3);
        (waiting.Copying!.Have, waiting.Copying.Disagrees).ShouldBe((2, false));
        after.Copying.ShouldBeNull();
        after.Included.ShouldBe(19);
        lines.ShouldContain(l => l.StartsWith("copy|disagrees|"));
    }

    [Fact]
    public async Task Any_earlier_series_with_a_fit_can_be_copied_forward_and_one_from_before_a_reset_says_so()
    {
        var first = await ASeriesThenNewZeros();
        Sync(-3.0, 40, false);
        var second = await Settled();
        _service.NewSetup();
        var third = await Settled();

        third.Frames.Single(f => f.FrameId == first.FrameId).CanCopy.ShouldBeTrue();
        third.Frames.Single(f => f.FrameId == second.FrameId).CanCopy.ShouldBeFalse();   // one sync: no fit
        third.Frames.Single(f => f.Current).CanCopy.ShouldBeFalse();
        _service.CopyForward(second.FrameId);
        (await Settled()).FrameId.ShouldBe(third.FrameId);
        third.Frames.Single(f => f.FrameId == first.FrameId).BeforeReset.ShouldBeFalse();
        _ = _service.ResetModel();
        var reset = await Settled();
        _service.CopyForward(first.FrameId);
        var copying = await Settled();

        var old = reset.Frames.Single(f => f.FrameId == first.FrameId);
        (old.CanCopy, old.BeforeReset).ShouldBe((true, true));
        copying.Copying.ShouldNotBeNull().Source.ShouldBe(first.FrameId);
    }

    private static (int? To, int Syncs) UndoOf(PointingModelResult result)
    {
        var current = result.Frames.Single(f => f.Current);
        return (current.UndoTo, current.UndoSyncs);
    }

    [Fact]
    public async Task A_series_begun_by_hand_can_be_undone_into_the_one_before_with_the_syncs_taken_since()
    {
        foreach (var (hours, dec, flipped) in Targets) Sync(hours, dec, flipped);
        var first = await Settled();
        _service.NewSetup();
        UndoOf(await Settled()).ShouldBe((1, 0));
        Sync(3.2, 15, false);
        UndoOf(await Settled()).ShouldBe((1, 1));

        _service.UndoSeries();
        var back = await Settled();

        back.FrameId.ShouldBe(first.FrameId);
        back.Frames.Count.ShouldBe(1);
        back.Included.ShouldBe(first.Included + 1);
        UndoOf(back).ShouldBe(((int?)null, 0));
        // The sync taken after shares the first series' raw zero again, so it fits with the rest.
        back.Fit.ShouldNotBeNull().RmsArcsec.ShouldBeLessThan(30);
    }

    [Fact]
    public async Task Pressing_twice_by_accident_still_goes_back_to_the_series_with_the_syncs()
    {
        foreach (var (hours, dec, flipped) in Targets) Sync(hours, dec, flipped);
        var first = await Settled();
        _service.NewSetup();
        Sync(-1.2, 8, false);
        _service.UndoSeries();
        await Settled();
        _service.NewSetup();
        _service.PoleAdjusted();
        Sync(3.2, 15, false);
        UndoOf(await Settled()).ShouldBe((1, 1));

        _service.UndoSeries();
        var back = await Settled();

        back.FrameId.ShouldBe(first.FrameId);
        back.Included.ShouldBe(first.Included + 2);
        back.Fit.ShouldNotBeNull().RmsArcsec.ShouldBeLessThan(30);
    }

    // The way back is kept with the saved frame, so that it is still there after the server is started again.
    [Fact]
    public async Task The_way_back_is_saved_with_the_frame()
    {
        Sync(-3.0, 20, false);
        var first = await Settled();
        _service.NewSetup();
        await Settled();
        _service.Retire();
        await Settled();

        var saved = new PointingModelStorage(_folder).LoadFrame(out _).ShouldNotBeNull();

        saved.Previous.ShouldNotBeNull().FrameId.ShouldBe(first.FrameId);
        saved.Previous.Previous.ShouldBeNull();
        RawFrame.From(saved).Snapshot().Previous.ShouldBe(saved.Previous);
    }

    [Fact]
    public async Task A_series_complete_enough_to_score_can_no_longer_be_undone()
    {
        foreach (var (hours, dec, flipped) in Targets) Sync(hours, dec, flipped);
        await Settled();
        _service.NewSetup();
        foreach (var (hours, dec, flipped) in Targets) Sync(hours, dec, flipped);
        var second = await Settled();

        second.Frames.Single(f => f.Current).Score.ShouldNotBeNull().Score.ShouldBeGreaterThan(0);
        UndoOf(second).To.ShouldBeNull();
        _service.UndoSeries();
        (await Settled()).FrameId.ShouldBe(second.FrameId);
    }

    [Fact]
    public async Task There_is_no_way_back_past_a_reset_or_from_the_first_series()
    {
        Sync(-3.0, 20, false);
        UndoOf(await Settled()).To.ShouldBeNull();
        _ = _service.ResetModel();
        Sync(1.5, -10, false);
        var reset = await Settled();

        UndoOf(reset).To.ShouldBeNull();
        _service.UndoSeries();
        (await Settled()).FrameId.ShouldBe(reset.FrameId);
    }

    [Fact]
    public async Task With_nothing_to_go_back_to_the_current_series_can_be_emptied_until_it_has_a_score()
    {
        Sync(-3.0, 20, false);
        Sync(1.5, -10, false);
        var two = await Settled();

        _service.DeleteSeries(two.FrameId);
        var emptied = await Settled();

        (emptied.FrameId, emptied.Included).ShouldBe((two.FrameId, 0));
        (await _service.Measurements()).ShouldNotContain(r => r.FrameId == two.FrameId);

        foreach (var (hours, dec, flipped) in Targets) Sync(hours, dec, flipped);
        var scored = await Settled();
        _service.DeleteSeries(scored.FrameId);
        (await Settled()).Included.ShouldBe(scored.Included);
    }

    [Fact]
    public async Task Undoing_a_copy_gives_it_up_and_leaves_the_old_series_as_it_was()
    {
        foreach (var (hours, dec, flipped) in Targets) Sync(hours, dec, flipped);
        var first = await Settled();
        _service.NewSetup();
        Sync(-1.2, 8, false);
        var second = await Settled();
        _service.CopyForward(first.FrameId);
        UndoOf(await Settled()).ShouldBe((2, 0));

        _service.UndoSeries();
        var back = await Settled();

        back.FrameId.ShouldBe(second.FrameId);
        back.Copying.ShouldBeNull();
        back.Frames.Single(f => f.FrameId == first.FrameId).Included.ShouldBe(first.Included);
    }

    [Fact]
    public async Task The_history_rates_each_series_on_its_own()
    {
        foreach (var (hours, dec, flipped) in Targets) Sync(hours, dec, flipped);
        var first = await Settled();
        _service.NewSetup();
        Sync(-3.0, 20, false);
        Sync(-1.5, 40, false);
        var second = await Settled();

        var rated = second.Frames.Single(f => f.FrameId == first.FrameId).Score.ShouldNotBeNull();
        (rated.Score, rated.Reason).ShouldBe((100, ModelScoreReason.Rated));
        second.Frames.Single(f => f.Current).Score.ShouldNotBeNull().Reason.ShouldBe(ModelScoreReason.TooFewSyncs);
    }

    [Fact]
    public async Task A_series_taken_on_another_mount_cannot_be_copied_forward()
    {
        _service.Configure(o => o with { DriverId = "one" });
        foreach (var (hours, dec, flipped) in Targets) Sync(hours, dec, flipped);
        var first = await Settled();

        _service.Configure(o => o with { DriverId = "other" });
        _service.UseWithThisMount();
        var moved = await Settled();

        moved.Frames.Single(f => f.FrameId == first.FrameId).CanCopy.ShouldBeFalse();
    }

    [Fact]
    public async Task A_copy_waiting_is_kept_with_the_model_and_given_up_by_a_new_series_or_on_asking()
    {
        var first = await ASeriesThenNewZeros();
        _service.CopyForward(first.FrameId);
        await Settled();
        var kept = new PointingModelLibrary(_folder, TimeProvider.System).List().Single().CopyFrom;
        _service.NewSetup();
        var dropped = await Settled();
        _service.CopyForward(first.FrameId);
        await Settled();
        _service.CancelCopyForward();
        var cancelled = await Settled();

        kept.ShouldBe(first.FrameId);
        dropped.Copying.ShouldBeNull();
        (cancelled.Copying, cancelled.Series.Reason).ShouldBe(((CopyState?)null, "copyForward"));
        new PointingModelLibrary(_folder, TimeProvider.System).List().Single().CopyFrom.ShouldBeNull();
    }

    [Fact]
    public async Task A_new_setup_starts_with_ch_and_np_carried_from_the_one_before()
    {
        foreach (var (hours, dec, flipped) in Targets) Sync(hours, dec, flipped);
        var before = await Settled();

        _service.NewSetup();
        var fresh = await Settled();
        // One pier side: alone, these could not separate the cone from the hour-angle index.
        foreach (var (hours, dec) in new[] { (-3.0, 20.0), (-1.5, 40), (0.0, -5), (1.5, 30), (3.0, 10) }) Sync(hours, dec, false);
        var after = await Settled();

        before.Carried.ShouldBeNull();
        fresh.Carried.ShouldNotBeNull();
        fresh.Carried.Frames.ShouldBe(1);
        fresh.Carried.Ch!.Value.ValueArcsec.ShouldBe(110, 3);
        fresh.Carried.Np!.Value.ValueArcsec.ShouldBe(80, 3);
        // IH and ID belong to the setup (its zero is where the syncs left the counters), so only the others are compared.
        after.Fit!.Terms[5].ShouldBe(-100, 5);
        after.Fit.Terms[4].ShouldBe(130, 5);
        after.Fit.StandardErrors[2].ShouldBeLessThan(20);
    }

    [Fact]
    public async Task A_changed_telescope_takes_no_ch_or_np_from_the_setups_before_it()
    {
        foreach (var (hours, dec, flipped) in Targets) Sync(hours, dec, flipped);
        await Settled();
        _hidden[0] = 0.5;
        Sync(2.2, 22, false);
        Sync(2.4, 24, false);
        (await Settled()).Move.Prompt.ShouldBeTrue();

        _service.AnswerMove(telescopeChanged: true);
        var changed = await Settled();
        _service.NewSetup();
        var later = await Settled();

        changed.Carried.ShouldBeNull();
        later.Carried.ShouldBeNull();
    }

    [Fact]
    public async Task A_permanent_pier_model_needs_two_sessions_that_agree()
    {
        foreach (var (hours, dec, flipped) in Targets) Sync(hours, dec, flipped);
        var portable = await Settled();
        _ = _service.ChangeModel(portable.ModelId, "Pier", "", "", permanentPier: true);
        var one = await Settled();

        _h.Clock.Advance(7 * 3600);
        foreach (var (hours, dec, flipped) in Targets) Sync(hours, dec, flipped);
        var two = await Settled();

        portable.Measurement.Missing.ShouldNotContain(MeasurementCondition.Sessions);
        one.Models.ShouldHaveSingleItem().PermanentPier.ShouldBeTrue();
        one.Measurement.Missing.ShouldContain(MeasurementCondition.Sessions);
        two.FrameId.ShouldBe(one.FrameId);
        two.Measurement.Missing.ShouldNotContain(MeasurementCondition.Sessions);
    }

    [Fact]
    public async Task Resetting_a_model_keeps_its_setups_for_reference_but_carries_nothing_from_them()
    {
        foreach (var (hours, dec, flipped) in Targets) Sync(hours, dec, flipped);
        var before = await Settled();

        _ = _service.ResetModel();
        var reset = await Settled();
        Sync(-3.0, 20, false);
        _service.NewSetup();
        var later = await Settled();

        reset.FrameId.ShouldNotBe(before.FrameId);
        reset.ModelId.ShouldBe(before.ModelId);
        (reset.Included, reset.Frames.Count, reset.Measurements).ShouldBe((0, 2, 16));
        reset.Carried.ShouldBeNull();
        later.Carried.ShouldBeNull("one sync after the reset determines nothing, and what was before it counts no more");
    }

    [Fact]
    public async Task Every_model_has_figures_to_compare_and_a_copy_has_the_same()
    {
        foreach (var (hours, dec, flipped) in Targets) Sync(hours, dec, flipped);
        var first = await Settled();
        _ = _service.CopyModel(first.ModelId, "Copy");
        _ = _service.CreateModel("Empty", "");
        var result = await Settled();

        var copy = result.Models.Single(m => m.Name == "Copy").Id;
        var empty = result.Models.Single(m => m.Name == "Empty").Id;
        var (a, b) = (result.Summaries[first.ModelId], result.Summaries[copy]);
        b.Fit!.Terms.ShouldBe(a.Fit!.Terms);
        (b.Syncs, b.Included).ShouldBe((16, 16));
        b.DeclinationSpanDegrees.ShouldBe(75, 0.5);
        result.Summaries[empty].Fit.ShouldBeNull();
    }

    [Fact]
    public async Task Syncing_the_same_place_again_replaces_the_earlier_sync()
    {
        Sync(-3.0, 20, false);
        Sync(1.5, -10, false);
        Sync(-3.0, 20, false);

        var result = await Settled();

        result.Included.ShouldBe(2);
        var old = result.Outliers.ShouldHaveSingleItem();
        old.Inclusion.ShouldBe(Inclusion.Duplicate);

        _service.SetIncluded(old.Id, true);
        (await Settled()).Included.ShouldBe(3);
    }

    [Fact]
    public async Task Low_targets_and_syncs_over_the_limit_are_left_out_and_come_back_when_the_setting_changes()
    {
        foreach (var (hours, dec, flipped) in Targets) Sync(hours, dec, flipped);
        var all = await Settled();

        _service.Configure(o => o with { Selection = new SelectionSettings { LowestAltitudeDegrees = 45, PointLimit = 20 } });
        var high = await Settled();
        _service.Configure(o => o with { Selection = new SelectionSettings { LowestAltitudeDegrees = 0, PointLimit = 20 } });
        var back = await Settled();

        high.NotUsed.BelowAltitude.ShouldBeGreaterThan(0);
        high.Included.ShouldBe(all.Included - high.NotUsed.BelowAltitude);
        back.Included.ShouldBe(all.Included);
        back.NotUsed.ShouldBe(default);
    }

    [Fact]
    public async Task The_log_has_a_line_for_each_sync_each_exclusion_each_new_frame_and_each_change_of_integrity()
    {
        var lines = new List<string>();
        _service.Detail += (_, line) => { lock (lines) lines.Add(line); };
        Sync(-3.0, 20, false);
        Sync(-3.0, 20, false);
        await Settled();
        _service.Disconnect(orderly: false);
        await Settled();
        _service.Connect(_h.Position(), controllerLostPower: null);
        await Settled();
        _service.NewFrame("test");
        await Settled();

        string[] read;
        lock (lines) read = [.. lines];
        read.Count(l => l.StartsWith("measurement|")).ShouldBe(2);
        read.First(l => l.StartsWith("measurement|")).ShouldContain("|dh=");
        read.First(l => l.StartsWith("measurement|")).ShouldContain("|coast=0.0|");
        read.ShouldContain(l => l.StartsWith("exclusion|") && l.Contains("Included->Duplicate"));
        read.ShouldContain(l => l.StartsWith("integrity|Valid->Uncertain|reason="));
        read.ShouldContain(l => l.StartsWith("frame|start|reason=test|"));
    }

    [Fact]
    public async Task A_model_made_on_another_mount_takes_no_syncs_until_told_to_be_used_with_this_one()
    {
        _service.Configure(o => o with { DriverId = "one" });
        Sync(-3.0, 20, false);
        (await Settled()).MountDiffers.ShouldBeEmpty();

        _service.Configure(o => o with { DriverId = "other" });
        Sync(1.5, -10, false);
        var refused = await Settled();
        refused.MountDiffers.ShouldBe(["Driver"]);
        refused.Included.ShouldBe(1);
        (await _service.Measurements()).Count.ShouldBe(1);

        _service.UseWithThisMount();
        var accepted = await Settled();
        accepted.MountDiffers.ShouldBeEmpty();
        accepted.FrameId.ShouldNotBe(refused.FrameId);
        Sync(4.0, 55, false);
        (await Settled()).Included.ShouldBe(1);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public async Task Saying_the_telescope_changed_offers_another_model_until_it_is_answered(bool telescope, bool offered)
    {
        await AfterAClutchSlip();

        _service.AnswerMove(telescope);
        (await Settled()).OfferSwitch.ShouldBe(offered);

        _service.KeepModel();
        (await Settled()).OfferSwitch.ShouldBeFalse();
    }

    [Fact]
    public async Task Undoing_an_automatic_setup_puts_its_syncs_back_in_the_one_before()
    {
        var before = await AfterAClutchSlip();
        foreach (var (hours, dec, flipped) in Targets.Skip(14).Take(2)) Sync(hours, dec, flipped);
        var automatic = await Settled();
        automatic.FrameId.ShouldNotBe(before.FrameId);
        automatic.CanUndoSetup.ShouldBeTrue();
        Sync(-1.0, 35, false);
        await Settled();

        _service.UndoSetup();
        var merged = await Settled();

        merged.FrameId.ShouldBe(before.FrameId);
        merged.CanUndoSetup.ShouldBeFalse();
        merged.Integrity.ShouldBe(FrameIntegrity.Valid);
        var slipped = (await _service.Measurements())
            .Where(r => r.FrameId == before.FrameId && r.Inclusion != Inclusion.Superseded).Skip(12).ToList();
        slipped.Count.ShouldBe(5);
        // Every one of them shows the half degree the clutch slipped by, and no more: they share one raw zero again.
        foreach (var r in slipped) (Math.Abs(r.DeltaHourAngle) * 180 / Math.PI).ShouldBe(0.5, 0.15);
    }

    [Fact]
    public async Task A_model_keeps_the_default_site_given_to_it_and_lets_it_be_taken_away()
    {
        var model = (await Settled()).ModelId;

        _service.SetModelSite(model, 3);
        (await Settled()).Models.Single().DefaultSiteId.ShouldBe(3);

        _ = _service.ChangeModel(model, "Renamed", "", "");
        (await Settled()).Models.Single().DefaultSiteId.ShouldBe(3);

        _service.SetModelSite(model, null);
        (await Settled()).Models.Single().DefaultSiteId.ShouldBeNull();
    }

    [Fact]
    public async Task Syncs_in_the_wrong_coordinates_stay_unusable_after_their_series_is_left()
    {
        var wrong = await SyncedAs(EquatorialSystem.J2000, minutes: 120);
        _service.NewSetup();
        var left = await Settled();

        var series = left.Frames.Single(f => f.FrameId == wrong.FrameId);
        series.Score.ShouldNotBeNull().Reason.ShouldBe(ModelScoreReason.Coordinates);
        series.CanCopy.ShouldBeFalse();
        left.Carried.ShouldBeNull();   // what it found of the tube assembly is no better
        left.Summaries[left.ModelId].Score.ShouldSatisfyAllConditions(
            s => s.Score.ShouldBe(0), s => s.Reason.ShouldBe(ModelScoreReason.Coordinates));
    }

    [Fact]
    public async Task Going_back_to_an_earlier_tube_assembly_by_copying_takes_nothing_from_the_one_in_between()
    {
        foreach (var (hours, dec, flipped) in Targets) Sync(hours, dec, flipped);
        var tubeA = await Settled();
        Errors.ConeArcseconds = 1000;
        _hidden[0] = 0.4;
        foreach (var (hours, dec, flipped) in Targets.Take(2)) Sync(hours + 0.3, dec, flipped);
        (await Settled()).Move.Prompt.ShouldBeTrue();
        _service.AnswerMove(true);
        _service.KeepModel();
        foreach (var (hours, dec, flipped) in Targets) Sync(hours, dec, flipped);
        await Settled();

        _service.CopyForward(tubeA.FrameId);
        Errors.ConeArcseconds = 110;
        _hidden[0] = 0.1;
        Sync(-3.0, 40, false);
        Sync(2.0, 10, false);
        var waiting = await Settled();
        Sync(1.0, 30, true);
        var copied = await Settled();
        _service.NewSetup();
        var next = await Settled();

        waiting.Carried.ShouldBeNull();
        copied.Copying.ShouldBeNull();
        copied.Carried.ShouldBeNull();
        copied.Fit.ShouldNotBeNull().Terms[2].ShouldBe(110, 60);
        // What the next series carries is what tube A, back again, was found to have.
        next.Carried.ShouldNotBeNull().Ch.ShouldNotBeNull().ValueArcsec.ShouldBe(110, 60);
    }

    [Fact]
    public async Task A_series_started_from_another_model_can_be_taken_back_and_no_series_is_skipped()
    {
        foreach (var (hours, dec, flipped) in Targets) Sync(hours, dec, flipped);
        var first = await Settled();
        _service.PoleAdjusted();
        foreach (var (hours, dec, flipped) in Targets.Take(12)) Sync(hours, dec, flipped);
        var second = await Settled();
        _ = _service.CreateModel("Other", "");
        _service.NewSetup();
        var other = await Settled();
        _ = _service.SelectModel(first.ModelId);
        var back = await Settled();

        // The other model has nothing in the series before, so there is no number to give it.
        UndoOf(other).ShouldBe((0, 0));
        UndoOf(back).ShouldBe((2, 0));
        _service.UndoSeries();
        (await Settled()).FrameId.ShouldBe(second.FrameId);
    }

    [Fact]
    public async Task The_model_that_started_a_series_can_take_it_back_though_it_has_no_syncs_before_it()
    {
        foreach (var (hours, dec, flipped) in Targets) Sync(hours, dec, flipped);
        var first = await Settled();
        _ = _service.CreateModel("Other", "");
        _service.NewSetup();
        await Settled();
        _service.UndoSeries();

        (await Settled()).FrameId.ShouldBe(first.FrameId);
    }

    [Fact]
    public async Task New_syncs_close_together_do_not_count_towards_a_copy()
    {
        foreach (var (hours, dec, flipped) in Targets) Sync(hours, dec, flipped);
        var first = await Settled();
        _service.NewSetup();
        await Settled();
        _service.CopyForward(first.FrameId);
        Sync(1.0, 30, false);
        Sync(1.1, 33, false);
        Sync(1.25, 30, false);
        var close = await Settled();

        close.Copying.ShouldNotBeNull().Have.ShouldBe(1);
        close.Included.ShouldBe(3);
    }

    [Fact]
    public async Task A_copy_is_refused_when_the_pole_has_been_moved()
    {
        foreach (var (hours, dec, flipped) in Targets) Sync(hours, dec, flipped);
        var first = await Settled();
        _service.NewSetup();
        await Settled();
        Errors.PolarAzimuthArcseconds += 300;
        _service.CopyForward(first.FrameId);
        Sync(1.0, 30, false);
        Sync(2.4, 40, false);
        Sync(1.7, 10, false);
        var moved = await Settled();

        moved.Copying.ShouldNotBeNull().Disagrees.ShouldBeTrue();
        moved.Included.ShouldBe(3);
    }

    // Three syncs as rough as two minutes of arc cannot show a pole a few minutes out: the copy is not refused on their noise.
    [Fact]
    public async Task Syncs_too_rough_to_show_a_moved_pole_do_not_refuse_a_copy_for_one()
    {
        _service.Configure(o => o with { DefaultSigmaArcsec = 120 });
        foreach (var (hours, dec, flipped) in Targets) Sync(hours, dec, flipped);
        var first = await Settled();
        _service.NewSetup();
        await Settled();
        Errors.PolarAzimuthArcseconds += 300;
        _service.CopyForward(first.FrameId);
        Sync(1.0, 30, false);
        Sync(2.4, 40, false);
        Sync(1.7, 10, false);
        var copied = await Settled();

        copied.Copying.ShouldBeNull();
        copied.Included.ShouldBe(19);
    }

    [Fact]
    public async Task Undoing_a_copy_whose_source_is_deleted_keeps_the_copied_syncs()
    {
        foreach (var (hours, dec, flipped) in Targets.Take(7)) Sync(hours, dec, flipped);
        var source = await Settled();
        _service.NewSetup();
        Sync(3.2, 15, false);
        var between = await Settled();
        _service.CopyForward(source.FrameId);
        Sync(-3.0, 40, false);
        Sync(2.0, 10, false);
        Sync(1.0, 30, true);
        var copied = await Settled();
        copied.Copying.ShouldBeNull();
        _service.DeleteSeries(source.FrameId);
        await Settled();

        _service.UndoSeries();
        var undone = await Settled();

        undone.FrameId.ShouldBe(between.FrameId);
        undone.Included.ShouldBe(4);
        (await _service.Measurements()).Count(r => r.CopiedFrom is not null && r.Inclusion == Inclusion.Included).ShouldBe(7);
        undone.Frames.Single(f => f.FrameId == copied.FrameId).Included.ShouldBe(7);
    }

    [Fact]
    public async Task A_suspect_model_is_still_suspect_after_another_was_chosen_in_between()
    {
        foreach (var (hours, dec, flipped) in Targets) Sync(hours, dec, flipped);
        var first = await Settled();
        Errors.ConeArcseconds = 700;
        _h.Clock.Advance(700);
        Sync(-1.2, 8, false);
        _h.Clock.Advance(700);
        Sync(1.7, 52, true);
        _h.Clock.Advance(700);
        Sync(2.2, 28, false);
        var suspect = await Settled();
        _ = _service.CreateModel("Other", "");
        var other = await Settled();
        _ = _service.SelectModel(first.ModelId);
        var back = await Settled();

        suspect.Suspect.ShouldNotBe(SuspectReason.None);
        other.Summaries[first.ModelId].Score.Score.ShouldBe(0);
        back.Suspect.ShouldBe(suspect.Suspect);
        back.Summaries[first.ModelId].Score.Score.ShouldBe(0);
    }

    [Fact]
    public async Task A_model_that_was_reset_no_longer_scores_on_what_it_had()
    {
        foreach (var (hours, dec, flipped) in Targets) Sync(hours, dec, flipped);
        await Settled();
        _ = _service.ResetModel();
        var reset = await Settled();

        reset.Summaries[reset.ModelId].Score.Score.ShouldBe(0);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task After_a_change_of_tube_assembly_only_a_model_that_is_kept_loses_its_score(bool kept)
    {
        foreach (var (hours, dec, flipped) in Targets) Sync(hours, dec, flipped);
        var first = await Settled();
        _hidden[0] = 0.4;
        Errors.ConeArcseconds = 1000;
        foreach (var (hours, dec, flipped) in Targets.Take(2)) Sync(hours + 0.3, dec, flipped);
        await Settled();
        _service.AnswerMove(true);
        if (kept) _service.KeepModel();
        else _ = _service.CreateModel("Other", "");
        var after = await Settled();

        after.Summaries[first.ModelId].Score.Score.ShouldBe(kept ? 0 : 100);
    }

    [Fact]
    public async Task A_new_series_on_one_patch_of_sky_does_not_take_the_score_from_a_full_one()
    {
        foreach (var (hours, dec, flipped) in Targets) Sync(hours, dec, flipped);
        var full = await Settled();
        _service.NewSetup();
        for (var i = 0; i < 10; i++)
        {
            _h.Clock.Advance(700);
            Sync(-2 + i * 0.2, 41 + i % 2 * 1.5, false);
        }

        var patch = await Settled();

        var summary = patch.Summaries[full.ModelId];
        summary.Score.Score.ShouldBe(100);
        summary.FromEarlierSeries.ShouldBeTrue();
    }

    [Fact]
    public async Task Undoing_an_answered_move_keeps_a_doubt_that_came_later()
    {
        await AfterAClutchSlip();
        _service.AnswerMove(false);
        await Settled();
        _service.PositionJumped(_h.Position());
        await Settled();

        _service.UndoSeries();

        (await Settled()).Integrity.ShouldBe(FrameIntegrity.Uncertain);
    }

    [Fact]
    public async Task The_undo_count_includes_syncs_waiting_to_be_confirmed()
    {
        foreach (var (hours, dec, flipped) in Targets) Sync(hours, dec, flipped);
        await Settled();
        _service.NewSetup();
        await Settled();
        _service.PositionJumped(_h.Position());
        _h.Clock.Advance(300);
        Sync(3.2, 15, false);

        UndoOf(await Settled()).ShouldBe((1, 1));
    }

    private List<string> Lines()
    {
        var lines = new List<string>();
        _service.Detail += (_, line) => { lock (lines) lines.Add(line); };
        return lines;
    }

    [Fact]
    public async Task The_log_names_the_model_in_use()
    {
        var lines = Lines();
        _ = _service.CreateModel("Esprit|100", "Refractor");
        await Settled();

        lines.ShouldContain(l => l.StartsWith("model|use|name=Esprit/100|id=") && l.EndsWith("|telescope=Refractor|syncs=0"));
    }

    [Fact]
    public async Task The_log_says_what_was_pressed_and_on_what()
    {
        var first = (await Settled()).ModelId;
        var lines = Lines();
        _ = _service.CreateModel("Second", "");
        _ = _service.SelectModel(first);
        _service.SetModelSite(first, 3);
        _ = _service.ResetModel();
        _service.KeepModel();
        _service.AnswerMove(true);
        await Settled();

        lines.ShouldContain("action|new|model=Second");
        lines.ShouldContain("action|select|model=Model 1a");
        lines.ShouldContain("action|site|model=Model 1a|site=3");
        lines.ShouldContain("action|reset|model=Model 1a");
        lines.ShouldContain("action|keepModel|model=Model 1a");
        lines.ShouldNotContain(l => l.StartsWith("action|moveAnswer"), "nothing was asked, so nothing was answered");
    }

    [Fact]
    public async Task The_log_gives_the_answer_to_the_move_question()
    {
        var lines = Lines();
        await AfterAClutchSlip();
        _service.AnswerMove(false);
        await Settled();

        lines.ShouldContain("action|moveAnswer|answer=moved");
    }

    [Fact]
    public async Task The_log_records_the_conditions_at_connect_and_each_change_of_settings()
    {
        var lines = Lines();
        _service.Connect(_h.Position(), controllerLostPower: false);
        await Settled();

        lines.ShouldContain(l => l.StartsWith("connect|steps=") && l.Contains("|alignment=GermanPolar|latitude=51.500|"));
        lines.ShouldContain(l => l.StartsWith("settings|sigma=10|hand=60|") && l.Contains("|record=True"));

        _service.Configure(o => o with { HandSigmaArcsec = 90 });
        _service.Configure(o => o with { });
        await Settled();

        lines.Count(l => l.StartsWith("settings|")).ShouldBe(2);
        lines.Last(l => l.StartsWith("settings|")).ShouldContain("|hand=90|");
    }

    [Fact]
    public async Task The_log_says_why_the_model_is_not_trusted_each_time_that_changes()
    {
        var lines = Lines();
        foreach (var (hours, dec, flipped) in Targets) Sync(hours, dec, flipped);
        await Settled();

        var trust = lines.Where(l => l.StartsWith("trust|")).ToList();
        trust.Count.ShouldBeGreaterThan(1);
        trust.ShouldBeUnique();
        trust[^1].ShouldContain("|polarNeeds=Drift");
        trust[^1].ShouldContain("|measurementNeeds=");
    }

    [Fact]
    public async Task The_log_has_a_line_for_a_sync_that_is_not_recorded()
    {
        var lines = Lines();
        _service.Configure(o => o with { RecordMeasurements = false });
        Sync(-3.0, 20, false);
        await Settled();

        lines.ShouldContain("measurement|skipped|reason=recordingOff");
    }

    // The app does not know whether power was lost: it says null, and the counters have to say it.
    [Theory]
    [InlineData(true)]
    [InlineData(null)]
    public async Task A_mount_just_switched_on_starts_a_new_setup_whose_raw_zero_is_true_to_the_sky(bool? reported)
    {
        var before = await Settled();
        // As a controller wakes: both counters at zero, whatever the mount will then be told it is at.
        _service.Disconnect(orderly: true);
        await Settled();
        _h.Driver.SetAxisPosition(Axis.Axis1, 0);
        _h.Driver.SetAxisPosition(Axis.Axis2, 0);
        // The mount itself has not moved from home: what it reads is now that far from where it is.
        _offset[0] = -_h.Options.HomePosition.Axis1Degrees;
        _offset[1] = -_h.Options.HomePosition.Axis2Degrees;
        _service.Connect(_h.Position(), controllerLostPower: reported);
        // What the layer does next, at connect.
        _h.Layer.Start();

        Sync(-3.0, 20, false);
        var after = await Settled();
        after.FrameId.ShouldNotBe(before.FrameId);
        var record = (await _service.Measurements()).Single();

        (Math.Abs(record.DeltaHourAngle) * 180 / Math.PI).ShouldBeLessThan(1);
        (Math.Abs(record.DeltaDeclination) * 180 / Math.PI).ShouldBeLessThan(1);
    }

    [Theory]
    [InlineData(false, "newSetup")]
    [InlineData(true, "poleAdjusted")]
    public async Task A_setup_the_person_started_says_so_until_its_first_sync(bool pole, string reason)
    {
        (await Settled()).Asked.ShouldBeNull();

        if (pole) _service.PoleAdjusted();
        else _service.NewSetup();
        var started = (await Settled()).Asked.ShouldNotBeNull();
        started.Reason.ShouldBe(reason);
        started.Utc.ShouldBeGreaterThan(DateTimeOffset.UtcNow.AddMinutes(-1));

        Sync(-3.0, 20, false);
        (await Settled()).Asked.ShouldBeNull();
    }

    [Fact]
    public async Task The_current_series_says_why_it_began_and_how_many_earlier_syncs_are_kept()
    {
        (await Settled()).EarlierSyncs.ShouldBe(0);
        Sync(-3.0, 20, false);
        Sync(1.5, -10, false);

        _service.NewSetup();
        var started = await Settled();
        started.Series.Reason.ShouldBe("newSetup");
        started.Series.Utc.ShouldBeGreaterThan(DateTimeOffset.UtcNow.AddMinutes(-1));
        started.EarlierSyncs.ShouldBe(2);

        Sync(4.0, 55, false);
        var after = await Settled();
        (after.Series, after.EarlierSyncs).ShouldBe((started.Series, 2));
    }

    [Fact]
    public async Task Export_then_import_gives_the_same_fit()
    {
        foreach (var (hours, dec, flipped) in Targets) Sync(hours, dec, flipped);
        var before = await Settled();

        var file = await _service.Export(before.ModelId);
        await _service.Import(file!.Value.Contents);
        var after = await Settled();

        var copy = after.Models.Single(m => m.Id != before.ModelId).Id;
        after.ModelId.ShouldBe(before.ModelId, "importing does not change the active model");
        after.Summaries[copy].Fit!.Terms.ShouldBe(after.Summaries[before.ModelId].Fit!.Terms);
        await Should.ThrowAsync<InvalidDataException>(() => _service.Import("nonsense"));
    }
}
