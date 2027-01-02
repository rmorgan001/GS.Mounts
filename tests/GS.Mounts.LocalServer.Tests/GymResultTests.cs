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
using System.Globalization;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Gym;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>What is made of a run's results.</summary>
public sealed class GymResultTests
{
    private static readonly DateTime Began = new(2027, 1, 1, 20, 0, 0, DateTimeKind.Utc);

    private static GymTestRecord Took(int loop, double seconds, double? off = null, GymOutcome outcome = GymOutcome.Completed,
        GymReason? why = null)
    {
        var figures = new Dictionary<string, double> { ["Seconds"] = seconds, ["Axis1Used"] = 10, ["Axis1InReach"] = 20 };
        if (off is { } degrees) figures["Axis1EncoderOff"] = degrees;
        return new(new GymChoice(GymTest.Axis1Sweep), loop, outcome, why, figures);
    }

    private static GymSpread Seconds(params double[] loops) =>
        GymResult.Of([.. loops.Select((s, i) => Took(i + 1, s))]).ShouldHaveSingleItem().Spreads.ShouldHaveSingleItem();

    [Fact]
    public void Loops_show_least_most_average_and_whether_it_grows()
    {
        Seconds(12, 13, 14).ShouldBe(new GymSpread("Seconds", 12, 13, 14, 3, true));
        Seconds(13, 12, 14, 13).Grows.ShouldBeFalse("it goes up and down");
        Seconds(14, 13, 12).Grows.ShouldBeFalse("it gets less");
        Seconds(12, 12.1, 12.2).Grows.ShouldBeFalse("a tenth of a second is chance");
        Seconds(12, 14).Grows.ShouldBeFalse("two loops show no trend");
    }

    [Fact]
    public void An_encoder_that_goes_further_off_to_the_minus_side_grows_too()
    {
        var spread = GymResult.Of([Took(1, 9, -0.05), Took(2, 9, -0.15), Took(3, 9, -0.3)])[0].Spreads
            .Single(s => s.Name == "Axis1EncoderOff");

        (spread.Least, spread.Most, spread.Grows).ShouldBe((0.05, 0.3, true));
    }

    [Fact]
    public void A_loop_that_was_stopped_says_where_and_is_not_compared_with_the_others()
    {
        var halted = Took(3, 4, outcome: GymOutcome.Stopped);
        halted = halted with
        {
            Figures = new Dictionary<string, double>(halted.Figures) { [GymFigure.Move] = 7, [GymFigure.Moves] = 24 }
        };

        var result = GymResult.Of([Took(1, 12), Took(2, 13), halted]).ShouldHaveSingleItem();

        result.Halted.ShouldBe((7, 24));
        result.Spreads.ShouldHaveSingleItem().ShouldBe(new GymSpread("Seconds", 12, 12.5, 13, 2, false));
        result.Last["Seconds"].ShouldBe(13);

        var alone = GymResult.Of([halted]).ShouldHaveSingleItem();
        alone.Spreads.ShouldBeEmpty();
        alone.Last["Seconds"].ShouldBe(4);
        GymResult.Of([Took(1, 12)])[0].Halted.ShouldBeNull();
    }

    [Fact]
    public void A_test_is_one_result_with_each_outcome_counted_and_each_reason_once()
    {
        var why = new GymReason("GymEncoderOffAxis1", 0.2);

        var result = GymResult.Of([Took(1, 9), Took(2, 9, outcome: GymOutcome.Warn, why: why),
            Took(3, 9, outcome: GymOutcome.Warn, why: new GymReason("GymEncoderOffAxis1", 0.2))]).ShouldHaveSingleItem();

        result.Outcomes.ShouldBe([(GymOutcome.Completed, 1), (GymOutcome.Warn, 2)]);
        result.Reasons.ShouldHaveSingleItem().Key.ShouldBe("GymEncoderOffAxis1");
    }

    [Theory]
    [InlineData("en-US")]
    [InlineData("de-DE")]
    [InlineData("zh-CN")]
    [InlineData("ar-SA")] // a calendar of its own
    public void The_csv_reads_the_same_in_every_language(string language)
    {
        var before = (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture);
        try
        {
            (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture) = (new(language), new(language));
            var run = new GymPastRun(Began, Began.AddMinutes(2), GymEnd.Finished,
                [Took(1, 12.5, -0.25, GymOutcome.Warn, new GymReason("GymEncoderOffAxis1", 0.25)),
                    Took(2, 1234.5) with { Figures = new Dictionary<string, double> { ["Seconds"] = 1234.5, ["Axis1Used"] = 10, ["Axis1InReach"] = 20,
                        ["Axis1Stop+0.5"] = 0.25, ["Volts"] = 12.5 } }]);

            GymResult.Csv(run).ShouldBe(
                "StartedUtc,EndedUtc,End,Loop,Test,Speed,Outcome,Why,WhyFigures,Seconds,Axis1Used,Axis1InReach,Axis2Used,Axis2InReach,Axis1EncoderOff,Axis2EncoderOff,Axis1Turned,Axis2Turned,Axis1Fastest,Axis2Fastest,Other\r\n"
                + "2027-01-01T20:00:00.000Z,2027-01-01T20:02:00.000Z,Finished,1,Axis1Sweep,Gentle,Warn,GymEncoderOffAxis1,\"0.25\",12.5,10,20,,,-0.25,,,,,,\r\n"
                + "2027-01-01T20:00:00.000Z,2027-01-01T20:02:00.000Z,Finished,2,Axis1Sweep,Gentle,Completed,,,1234.5,10,20,,,,,,,,,\"Axis1Stop+0.5 0.25; Volts 12.5\"\r\n");
        }
        finally
        {
            (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture) = before;
        }
    }

    [Fact]
    public void The_chart_has_both_axes_on_one_scale_with_zero_in_sight()
    {
        GymSample[] samples = [new(10, 90, 90, 0, 0), new(20, 94, 87.5, 1.5, 0.5)];

        var angles = GymTrace.Angles(samples, samples[0]);
        (angles.Bottom, angles.Top).ShouldBe((-3, 4));
        angles.Axis1.ShouldBe("M0 68.6L600 0");
        angles.Axis2.ShouldBe("M0 68.6L600 111.4");
    }
}
