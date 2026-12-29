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
using GS.Mounts.Core.Astronomy;
using GS.Mounts.Core.Domain;
using GS.Mounts.Infrastructure.Phd;
using GS.Mounts.Localization;
using GS.Mounts.WebUI.Pages;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Time.Testing;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>How a stage ends that waits for the knob with a figure as near as can be measured.</summary>
public sealed partial class DriftAlignTests
{
    // Which measurement leaves a stage there.
    public enum NearBy
    {
        AzimuthAdvice,
        AzimuthAdviceOverTheTarget,
        AltitudeAdvice,
        AltitudeRefraction
    }

    private static DriftStage StageOf(NearBy by) =>
        by is NearBy.AzimuthAdvice or NearBy.AzimuthAdviceOverTheTarget ? DriftStage.Azimuth : DriftStage.Altitude;

    private DriftStageState Panel(DriftStage stage) =>
        stage == DriftStage.Azimuth ? Service.Read().Azimuth : Service.Read().Altitude;

    // The stage waits for the knob with such a figure, on the test's own clock. Gives the figure.
    private double WaitingAsNear(NearBy by)
    {
        _time ??= new FakeTimeProvider();
        var stage = StageOf(by);
        if (stage == DriftStage.Azimuth) Measuring();
        else MeasuringAltitude();
        if (by == NearBy.AltitudeRefraction) Feed(0.1);
        else
        {
            Feed(4);
            WaitFor(DriftPhase.Adjusting);
            Service.Read().AsNearAsCanBeMeasured.ShouldBeFalse("it is far off, and plainly so");
            Service.MeasureAgain();
            WaitFor(DriftPhase.Measuring);
            if (by == NearBy.AzimuthAdvice) Feed(-0.02, noise: 1.5);
            else if (by == NearBy.AzimuthAdviceOverTheTarget) Feed(0.7, noise: 4);
            else Feed(DriftOf(6), noise: 6);
        }
        WaitFor(DriftPhase.Adjusting);

        var state = Service.Read();
        state.AsNearAsCanBeMeasured.ShouldBeTrue(state.ToString());
        state.Advice.ShouldBe(by == NearBy.AltitudeRefraction ? null : NudgeAdvice.AsNearAsMeasured);
        if (by == NearBy.AltitudeAdvice) state.LostInRefraction.ShouldBeFalse("the advice alone says so");
        if (by == NearBy.AzimuthAdviceOverTheTarget)
            state.ErrorArcminutes!.Value.ShouldBeGreaterThan(_settings.TargetAccuracyArcminutes);
        Panel(stage).Status.ShouldBe(DriftStatus.Adjusting);
        return state.ErrorArcminutes!.Value;
    }

    // The first line of the card's bar, for the stage as the service has it now.
    private string CardTitle()
    {
        using var provider = new ServiceCollection().AddLogging().AddLocalization().BuildServiceProvider();
        return DriftBarText.Title(
            provider.GetRequiredService<IStringLocalizer<Strings>>(), Service.Read(), _settings);
    }

    [Theory]
    [InlineData(NearBy.AzimuthAdvice)]
    [InlineData(NearBy.AzimuthAdviceOverTheTarget)]
    [InlineData(NearBy.AltitudeAdvice)]
    [InlineData(NearBy.AltitudeRefraction)]
    public void A_stage_stopped_as_near_as_can_be_measured_ends_so_with_its_figure(NearBy by)
    {
        var error = WaitingAsNear(by);
        // What the card says to press and what that gives are held together here.
        CardTitle().ShouldBe("As near as this can measure: press Stop or Measure again");

        Service.Stop();
        Ended();

        Panel(StageOf(by)).ShouldBe(new DriftStageState(DriftStatus.AsNear, error));
        var state = Service.Read();
        (state.Phase, state.Note).ShouldBe((DriftPhase.Idle, DriftNote.None));
        (state.ErrorArcminutes, state.Advice, state.LastErrorArcminutes).ShouldBe((null, null, error));
        _world.DecMode.ShouldBe("Auto");
        Lines(": stopped").ShouldBe(
            [FormattableString.Invariant(
                $"Drift {StageOf(by)}: stopped as near as can be measured, error {error:0.0} arcmin")]);
    }

    // Over refraction and under the target with refraction against it, but the noise could hide more than what is left:
    // the card has it measured again, and the note is its reason.
    [Fact]
    public void An_altitude_figure_under_the_target_that_noise_keeps_from_being_done_is_said_to_be_noisy()
    {
        _time = new FakeTimeProvider();
        _settings = _settings with { TargetAccuracyArcminutes = 10 };
        MeasuringAltitude();
        Feed(DriftOf(5), noise: 1.5);
        WaitFor(DriftPhase.Adjusting);

        var state = Service.Read();
        state.Fit!.Noisy.ShouldBeTrue();
        state.AsNearAsCanBeMeasured.ShouldBeFalse();
        (state.ErrorArcminutes!.Value + state.RefractionArcminutes!.Value).ShouldBeLessThan(10);
        CardTitle().ShouldBe("Press Measure again without turning the altitude knob");
        state.Note.ShouldBe(DriftNote.Noisy);
    }

    [Fact]
    public void A_stage_stopped_with_an_ordinary_figure_is_not_finished()
    {
        _time = new FakeTimeProvider();
        Measuring();
        Feed(2);
        WaitFor(DriftPhase.Adjusting);
        var error = Service.Read().ErrorArcminutes;

        Service.Stop();
        Ended();

        Service.Read().Azimuth.ShouldBe(new DriftStageState(DriftStatus.NotStarted, error));
        Lines(": stopped").ShouldBe(["Drift Azimuth: stopped"]);
    }

    // The knob may have been turned since, or not: nothing is known of the pole as it is now.
    [Fact]
    public void A_stage_stopped_while_it_measures_again_after_such_a_figure_is_not_finished()
    {
        var error = WaitingAsNear(NearBy.AltitudeRefraction);
        Service.MeasureAgain();
        WaitFor(DriftPhase.Measuring);

        Service.Stop();
        Ended();

        Service.Read().Altitude.ShouldBe(new DriftStageState(DriftStatus.NotStarted, error));
    }

    // Its figure is no larger than refraction, but the star showed too little for it to be trusted. While PHD2 is gone
    // the note says that instead, and the figure is no better for it.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_stage_stopped_after_a_star_that_showed_too_little_is_not_finished(bool phdGone)
    {
        _time = new FakeTimeProvider();
        _mount.Horizon = 11.3;
        _settings = _settings with { Side = AltitudeSide.East, AltitudeTargetDegrees = 20 };
        MeasuringAltitude();
        Carry(0.6);
        Feed(0.1);
        WaitFor(DriftPhase.Adjusting);
        var state = Service.Read();
        (state.Note, state.LostInRefraction).ShouldBe((DriftNote.StarShowsTooLittle, true));
        if (phdGone) LosePhd();

        Service.Stop();
        Ended();

        Service.Read().Altitude.ShouldBe(new DriftStageState(DriftStatus.NotStarted, state.ErrorArcminutes));
    }

    private void LosePhd()
    {
        _world.Refuse = true;
        Guide.Drop();
        WaitFor(DriftPhase.Paused);
        Service.Read().Note.ShouldBe(DriftNote.ConnectionLost);
    }

    // PHD2 closed first and Stop pressed after it: the figure stands all the same.
    [Theory]
    [InlineData(NearBy.AzimuthAdvice)]
    [InlineData(NearBy.AltitudeRefraction)]
    public void A_stage_stopped_after_PHD2_was_closed_is_still_as_near_as_can_be_measured(NearBy by)
    {
        var error = WaitingAsNear(by);
        LosePhd();

        Service.Stop();
        Ended();

        Panel(StageOf(by)).ShouldBe(new DriftStageState(DriftStatus.AsNear, error));
    }

    // Done with the stage, its owner slews to something else and never presses Stop.
    [Theory]
    [InlineData(NearBy.AzimuthAdvice, "slewing")]
    [InlineData(NearBy.AltitudeRefraction, "slewing")]
    [InlineData(NearBy.AltitudeRefraction, "tracking")]
    [InlineData(NearBy.AltitudeRefraction, "moved")]
    public void A_mount_that_is_moved_then_ends_the_stage_as_Stop_does(NearBy by, string what)
    {
        _mount.Mount = Pointing;
        var error = WaitingAsNear(by);

        _mount.Mount = what switch
        {
            "slewing" => Pointing with { Slewing = true },
            "tracking" => Pointing with { Tracking = false },
            _ => Pointing with { Pointing = new EquatorialCoordinates(6.5, 12) }
        };
        Until(() => Service.Finished.IsCompleted, "the end of the stage");

        var state = Service.Read();
        (state.Phase, state.Note).ShouldBe((DriftPhase.Idle, DriftNote.None));
        Panel(StageOf(by)).ShouldBe(new DriftStageState(DriftStatus.AsNear, error));
        _mount.Aborts.ShouldBe(0, "the slew is its owner's");
        _world.DecMode.ShouldBe("Auto");
        InOrder("the mount changed", ": stopped as near as can be measured");
    }

    [Fact]
    public void A_stage_that_fails_then_ends_as_any_that_fails()
    {
        var error = WaitingAsNear(NearBy.AltitudeRefraction);

        _mount.Mount = null;
        Until(() => Service.Finished.IsCompleted, "the end of the stage");

        var state = Service.Read();
        (state.Phase, state.Note).ShouldBe((DriftPhase.Failed, DriftNote.NoMount));
        state.Altitude.ShouldBe(new DriftStageState(DriftStatus.NotStarted, error));
    }

    [Fact]
    public void Starting_such_a_stage_again_leaves_nothing_of_how_it_ended()
    {
        var error = WaitingAsNear(NearBy.AltitudeRefraction);
        Service.Stop();
        Ended();
        Service.Read().Altitude.Status.ShouldBe(DriftStatus.AsNear);

        Service.Start(DriftStage.Altitude).ShouldBeTrue();

        Service.Read().Altitude.ShouldBe(new DriftStageState(DriftStatus.Measuring, error));
        WaitFor(DriftPhase.AwaitingConfirm);
        Service.Read().AsNearAsCanBeMeasured.ShouldBeFalse();
        Service.Stop();
        Ended();
        Service.Read().Altitude.ShouldBe(new DriftStageState(DriftStatus.NotStarted, error));
    }
}
