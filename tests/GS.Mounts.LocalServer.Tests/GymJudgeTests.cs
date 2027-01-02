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
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Gym;
using GS.Mounts.LocalServer.Sessions;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>How the tests of the motors come out, from made-up moves.</summary>
public sealed class GymJudgeTests
{
    private readonly Dictionary<string, double> _figures = [];

    private (GymOutcome Outcome, string? Why) Judge(GymTest test, params GymLegSeen[] legs)
    {
        var (outcome, why) = GymJudge.Of(new GymPlan(new GymChoice(test), [], TimeSpan.Zero, null, [(Axis.Axis2, 4)]), legs, _figures);
        return (outcome, why?.Key);
    }

    private static GymLegSeen Leg(double rate, double? speed, double uneven = 0) =>
        new(Axis.Axis1, rate, speed is { } mean ? new GymSpeedOf(mean, uneven) : null);

    [Theory]
    [InlineData(1.029, GymOutcome.Pass)]
    [InlineData(0.971, GymOutcome.Pass)]
    [InlineData(1.031, GymOutcome.Warn)]
    [InlineData(0.941, GymOutcome.Warn)]
    [InlineData(0.939, GymOutcome.Fail)]
    public void A_speed_passes_within_3_percent_and_fails_past_6(double part, GymOutcome outcome)
    {
        Judge(GymTest.SpeedLadder, Leg(0.5, 0.5), Leg(-2, -2 * part))
            .ShouldBe((outcome, outcome == GymOutcome.Pass ? null : "GymSpeedOff"));
        _figures["Axis1Speed+0.5"].ShouldBe(0.5);
        _figures["Axis1Speed-2"].ShouldBe(2 * part, 1e-3);
        _figures["Axis2NoRoom+4"].ShouldBe(1);
    }

    [Theory]
    [InlineData(GymTest.SpeedLadder)]
    [InlineData(GymTest.Endurance)]
    [InlineData(GymTest.StoppingDistance)]
    public void What_was_not_measured_fails_nothing(GymTest test)
    {
        Judge(test, Leg(1, null), Leg(-1, null)).ShouldBe((GymOutcome.Completed, "GymNotMeasured"));
    }

    [Fact]
    public void A_speed_that_was_not_measured_is_named_beside_those_that_were()
    {
        Judge(GymTest.SpeedLadder, Leg(1, 1), Leg(-1, null)).ShouldBe((GymOutcome.Pass, null));
        _figures["Axis1Missed-1"].ShouldBe(1);
    }

    [Theory]
    [InlineData(1, 1, 0.02, GymOutcome.Pass, null)]
    [InlineData(1, 1, 0.05, GymOutcome.Warn, "GymUneven")]
    [InlineData(1, 1, 0.07, GymOutcome.Fail, "GymUneven")]
    [InlineData(1, 0.97, 0, GymOutcome.Warn, "GymSlower")]
    [InlineData(1, 0.8, 0, GymOutcome.Fail, "GymSlower")]
    [InlineData(0.99, 1, 0, GymOutcome.Pass, null)]
    public void A_long_run_is_to_keep_its_speed(double first, double last, double uneven, GymOutcome outcome, string? why)
    {
        Judge(GymTest.Endurance, Leg(1, first, uneven), Leg(-1, -first), Leg(1, last), Leg(-1, -last)).ShouldBe((outcome, why));
    }

    [Fact]
    public void Stops_are_told_as_their_mean_each_way()
    {
        GymLegSeen Stop(double rate, double degrees) => new(Axis.Axis1, rate, null, (degrees, degrees * 2));

        Judge(GymTest.StoppingDistance, Stop(3, 1), Stop(-3, 4), Stop(3, 2), Leg(3, null)).ShouldBe((GymOutcome.Completed, null));

        (_figures["Axis1Stop+3"], _figures["Axis1Stop-3"], _figures["Axis1StopTime+3"]).ShouldBe((1.5, 4, 3));
    }
}
