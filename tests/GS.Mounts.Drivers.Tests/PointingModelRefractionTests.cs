using GS.Mounts.Core.Astronomy;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Pointing;
using GS.Mounts.Infrastructure.PointingModel;
using Shouldly;

namespace GS.Mounts.Drivers.Tests;

/// <summary>Refraction, added to a sync's target exactly once (spec section 8).</summary>
public sealed class PointingModelRefractionTests : IDisposable
{
    private const double Arcsec = Math.PI / 180 / 3600;
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "gs-pmr-" + Guid.NewGuid().ToString("N"));
    private LayerHarness _h = new(start: false, options: o => o with { SyncLimitDegrees = null });
    private PointingModelService? _service;

    // Refraction as a plain 100″ of declination, so that what was added can be read straight off.
    private sealed class Lifts : ICelestialTransform
    {
        public bool Fails { get; set; }

        public EquatorialCoordinates J2000ToTopocentric(EquatorialCoordinates j2000, ObservingSite site, DateTime utc, bool refraction = false) =>
            Fails ? throw new InvalidOperationException("no sky")
            : refraction ? new(j2000.RightAscensionHours, j2000.DeclinationDegrees + 100.0 / 3600) : j2000;

        public EquatorialCoordinates TopocentricToJ2000(EquatorialCoordinates topocentric, ObservingSite site, DateTime utc, bool refraction = false) =>
            topocentric;
    }

    public void Dispose()
    {
        _service?.Dispose();
        _h.Dispose();
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    private readonly Lifts _sky = new();

    [Fact]
    public async Task A_sync_whose_refraction_could_not_be_worked_out_is_counted_for_the_card()
    {
        _sky.Fails = true;

        (await SyncOnce()).Refraction.ShouldBeNull();

        _service!.Result!.RefractionMissing.ShouldBe(1);
    }

    private PointingModelService Start()
    {
        _service = new PointingModelService(new PointingModelOptions
        {
            Slot = 1,
            Folder = _folder,
            Geometry = _h.Geometry,
            StepsPerRevolution = [_h.Driver.StepsPerRevolution(Axis.Axis1), _h.Driver.StepsPerRevolution(Axis.Axis2)],
            Celestial = _sky,
            Site = () => new ObservingSite(51.5, 0, 1000, 8),
        }, TimeProvider.System);
        // A mount left at home, so that the raw frame's zero is the sky's.
        var home = _h.Options.HomePosition;
        _h.Driver.SetAxisPosition(Axis.Axis1, (long)Math.Round(home.Axis1Degrees / 360 * _h.Driver.StepsPerRevolution(Axis.Axis1)));
        _h.Driver.SetAxisPosition(Axis.Axis2, (long)Math.Round(home.Axis2Degrees / 360 * _h.Driver.StepsPerRevolution(Axis.Axis2)));
        _service.Connect(_h.Position(), controllerLostPower: false);
        _service.Attach(_h.Layer);
        _h.Layer.Start();
        _h.Layer.Tracking = true;
        return _service;
    }

    private async Task<MeasurementRecord> SyncOnce()
    {
        var service = Start();
        // Slewed there first, so that the sync is a small correction and not a gross one.
        _h.Layer.SlewToCoordinates(_h.At(-2, 30));
        _h.Layer.SyncToCoordinates(_h.At(-2, 30));
        await service.Drain().WaitAsync(TimeSpan.FromSeconds(120));
        return (await service.Measurements()).ShouldHaveSingleItem();
    }

    [Fact]
    public async Task A_target_that_was_not_refracted_has_the_refraction_recorded_with_its_atmosphere()
    {
        var record = await SyncOnce();

        var added = record.Refraction.ShouldNotBeNull();
        added.TargetRefracted.ShouldBeFalse();
        Math.Abs(added.Declination / Arcsec).ShouldBe(100, 0.5);
        added.HourAngle.ShouldBe(0, 1e-9);
        added.AppliedArcsec.ShouldBe(100, 0.5);
        added.TemperatureC.ShouldBe(8);
        added.PressureHPa.ShouldBe(898.7, 1);
    }

    [Fact]
    public async Task A_target_the_pointing_layer_already_refracted_has_none_added()
    {
        _h.Dispose();
        _h = new(start: false, options: o => o with { SyncLimitDegrees = null, EquatorialSystem = EquatorialSystem.J2000, Refraction = true });

        var added = (await SyncOnce()).Refraction.ShouldNotBeNull();

        added.TargetRefracted.ShouldBeTrue();
        (added.HourAngle, added.Declination, added.AppliedArcsec).ShouldBe((0, 0, 0));
    }

    [Theory]
    [InlineData(false, 10)]
    [InlineData(true, 60)]
    public async Task A_sync_centred_by_hand_is_trusted_less_than_a_clients(bool byHand, double sigma)
    {
        var service = Start();
        _h.Layer.SlewToCoordinates(_h.At(-2, 30));
        _h.Layer.SyncToCoordinates(_h.At(-2, 30), byHand);
        await service.Drain().WaitAsync(TimeSpan.FromSeconds(120));

        (await service.Measurements()).ShouldHaveSingleItem().UncertaintyArcsec.ShouldBe(sigma);
    }

    [Fact]
    public async Task The_fit_takes_it_off_unless_told_not_to()
    {
        var record = await SyncOnce();
        var service = _service!;
        var with = service.Result!.Fit.ShouldNotBeNull().Terms[1];

        service.Configure(o => o with { AddRefraction = false });
        _h.Layer.SyncToCoordinates(_h.At(-2, 30));
        await service.Drain().WaitAsync(TimeSpan.FromSeconds(120));
        var records = await service.Measurements();

        // Kept beside the reading, so turning it off and on again changes the fit and not the record.
        records[0].DeltaDeclination.ShouldBe(record.DeltaDeclination);
        var without = service.Result!.Fit!.Terms[1];
        // One sync: ID takes part of the 100″, and the cone and non-perpendicularity priors the rest.
        Math.Abs(without - with).ShouldBeGreaterThan(20);
    }
}
