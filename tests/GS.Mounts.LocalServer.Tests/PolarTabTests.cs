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
using GS.Mounts.Core.Astronomy;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The Polar tab: each card's settings are changed on a copy, which Save writes and Cancel drops.</summary>
public sealed class PolarTabTests : IDisposable
{
    private readonly SessionHarness _h = new();

    public void Dispose() => _h.Dispose();

    private PolarTabViewModel View() => new(new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers), 1);

    [Fact]
    public void The_cards_start_with_the_specified_settings()
    {
        var polar = new SlotSettings { Slot = 1 }.Polar;

        polar.PoleClock.ShouldBe(new PoleClockSettings
        {
            TargetStar = PoleStarChoice.Auto, Convention = ReticleConvention.SkyWatcher,
            Orientation = ImageOrientation.Inverted, CustomRotationDegrees = 0, Display = ClockDisplay.Clock,
            Refraction = false, RaHomeToleranceDegrees = 1
        });
        polar.Drift.Phd2Host.ShouldBe("localhost");
        (polar.Drift.Phd2Instance, polar.Drift.MeasurementMinutes, polar.Drift.TargetAccuracyArcminutes)
            .ShouldBe((1, 3, 2));
        (polar.Drift.AzimuthDecToleranceDegrees, polar.Drift.Side, polar.Drift.AltitudeTargetDegrees)
            .ShouldBe((10, AltitudeSide.Auto, 20));
        (polar.Drift.ConfirmEachSlew, polar.Drift.SettlePixels, polar.Drift.SettleSeconds, polar.Drift.SettleTimeoutSeconds)
            .ShouldBe((true, 1.5, 10, 60));
    }

    [Fact]
    public void The_pointing_model_starts_with_the_specified_settings()
    {
        var model = new SlotSettings { Slot = 1 }.Polar.PointingModel;

        (model.RecordMeasurements, model.UncertaintyArcsec, model.SystematicFloorArcsec, model.PriorWidthArcmin).ShouldBe((true, 10, 15, 15));
        (model.GrossLimitArcmin, model.OutlierScales).ShouldBe((10, 4));
        (model.PolarMeasurements, model.PolarHourAngleHours, model.PolarPredictionArcsec).ShouldBe((10, 3, 60));
        (model.MeasurementCount, model.MeasurementPerSide, model.MeasurementHourAngleHours).ShouldBe((12, 3, 4));
        (model.MeasurementDeclinationDegrees, model.MeasurementResidualArcsec, model.MeasurementPredictionArcsec).ShouldBe((40, 60, 60));
    }

    [Fact]
    public void The_pointing_model_saves_only_its_own_part_and_a_refused_copy_says_why()
    {
        var view = View();
        view.OpenDrift();
        view.DriftDraft = view.DriftDraft! with { MeasurementMinutes = 5 };
        view.SaveDrift().ShouldBeTrue(view.DriftError);

        view.OpenPointing();
        view.PointingDraft = view.PointingDraft! with { RecordMeasurements = false, MeasurementCount = 20 };
        view.SavePointing().ShouldBeTrue(view.PointingError);

        View().PointingModel.ShouldBe(new PointingModelSettings { RecordMeasurements = false, MeasurementCount = 20 });
        View().Drift.MeasurementMinutes.ShouldBe(5);

        view.OpenPointing();
        view.PointingDraft = view.PointingDraft! with { UncertaintyArcsec = 1 };
        view.SavePointing().ShouldBeFalse();
        view.PointingError.ShouldNotBeNull().ShouldContain("pointing model");
        view.PointingDraft.ShouldNotBeNull("the copy is kept so that the box can be corrected");
        View().PointingModel.UncertaintyArcsec.ShouldBe(10);
    }

    [Fact]
    public void A_pointing_model_copy_with_a_figure_that_is_not_a_number_or_out_of_range_is_refused()
    {
        var view = View();
        foreach (var bad in new Func<PointingModelSettings, PointingModelSettings>[]
        {
            s => s with { UncertaintyArcsec = double.NaN }, s => s with { SystematicFloorArcsec = 500 }, s => s with { PriorWidthArcmin = 0 },
            s => s with { GrossLimitArcmin = 100 }, s => s with { OutlierScales = 1 }, s => s with { MeasurementCount = int.MinValue },
            s => s with { MeasurementPerSide = 0 }, s => s with { PolarHourAngleHours = 20 }, s => s with { MeasurementResidualArcsec = 5 },
        })
        {
            view.OpenPointing();
            view.PointingDraft = bad(view.PointingDraft!);
            view.SavePointing().ShouldBeFalse();
            view.CancelPointing();
        }
    }

    [Fact]
    public void Save_writes_the_copy_and_it_is_kept()
    {
        var view = View();
        view.OpenPoleClock();

        view.PoleClockDraft = view.PoleClockDraft! with { Display = ClockDisplay.Both, Refraction = true };

        view.SavePoleClock().ShouldBeTrue(view.PoleClockError);
        var saved = _h.Settings.GetSlot(1).Polar.PoleClock;
        (saved.Display, saved.Refraction).ShouldBe((ClockDisplay.Both, true));
        View().PoleClock.ShouldBe(saved);
        view.PoleClockDraft.ShouldBeNull();
    }

    [Fact]
    public void Cancel_drops_the_copy()
    {
        var view = View();
        view.OpenDrift();
        view.DriftDraft = view.DriftDraft! with { MeasurementMinutes = 8 };

        view.CancelDrift();

        view.DriftDraft.ShouldBeNull();
        _h.Settings.GetSlot(1).Polar.Drift.MeasurementMinutes.ShouldBe(3);
        view.OpenDrift();
        view.DriftDraft!.MeasurementMinutes.ShouldBe(3);
    }

    [Fact]
    public void Each_card_saves_only_its_own_part()
    {
        var view = View();
        view.OpenPoleClock();
        view.OpenDrift();
        view.PoleClockDraft = view.PoleClockDraft! with { Display = ClockDisplay.Degrees };
        view.DriftDraft = view.DriftDraft! with { MeasurementMinutes = 6 };

        view.SaveDrift().ShouldBeTrue(view.DriftError);

        var polar = _h.Settings.GetSlot(1).Polar;
        polar.Drift.MeasurementMinutes.ShouldBe(6);
        polar.PoleClock.Display.ShouldBe(ClockDisplay.Clock);
        view.PoleClockDraft!.Display.ShouldBe(ClockDisplay.Degrees);
    }

    [Fact]
    public void A_refused_copy_is_kept_with_the_reason_and_nothing_is_saved()
    {
        var view = View();
        view.OpenDrift();
        view.DriftDraft = view.DriftDraft! with { MeasurementMinutes = 30 };

        view.SaveDrift().ShouldBeFalse();

        view.DriftError.ShouldNotBeNullOrEmpty();
        view.DriftDraft.ShouldNotBeNull();
        _h.Settings.GetSlot(1).Polar.Drift.MeasurementMinutes.ShouldBe(3);
    }

    [Fact]
    public void A_refused_pole_clock_copy_says_why_and_a_good_save_clears_the_reason()
    {
        var view = View();
        view.OpenPoleClock();
        // An emptied box reaches the copy as not a number.
        view.PoleClockDraft = view.PoleClockDraft! with { CustomRotationDegrees = double.NaN };

        view.SavePoleClock().ShouldBeFalse();

        view.PoleClockError.ShouldNotBeNullOrEmpty();
        view.PoleClockError!.ShouldContain("rotation");
        view.PoleClockDraft.ShouldNotBeNull();
        _h.Settings.GetSlot(1).Polar.PoleClock.CustomRotationDegrees.ShouldBe(0);

        view.PoleClockDraft = view.PoleClockDraft with { CustomRotationDegrees = 15 };
        view.SavePoleClock().ShouldBeTrue(view.PoleClockError);

        view.PoleClockError.ShouldBeNull();
        view.PoleClockDraft.ShouldBeNull();
        _h.Settings.GetSlot(1).Polar.PoleClock.CustomRotationDegrees.ShouldBe(15);
    }

    [Fact]
    public void Settings_the_validator_refuses()
    {
        var bad = new[]
        {
            new SlotSettings { Slot = 1, Polar = new() { Drift = new() { Phd2Host = " " } } },
            new SlotSettings { Slot = 1, Polar = new() { Drift = new() { Phd2Instance = 0 } } },
            new SlotSettings { Slot = 1, Polar = new() { Drift = new() { AltitudeTargetDegrees = 70 } } },
            new SlotSettings { Slot = 1, Polar = new() { Drift = new() { TargetAccuracyArcminutes = 0 } } },
            new SlotSettings { Slot = 1, Polar = new() { PoleClock = new() { CustomRotationDegrees = 200 } } },
            new SlotSettings { Slot = 1, Polar = new() { PoleClock = new() { Convention = (ReticleConvention)9 } } }
        };

        foreach (var slot in bad) Should.Throw<Exception>(() => SettingsValidator.Validate(slot));
        Should.NotThrow(() => SettingsValidator.Validate(new SlotSettings { Slot = 1 }));
    }

    [Fact]
    public void The_polar_tab_is_on_every_mounts_pages()
    {
        var directory = new SlotDirectory(_h.Slots, _h.Settings);

        new MountDashboardViewModel(directory.Panel(1)).TabShown("polar").ShouldBeTrue();
    }
}
