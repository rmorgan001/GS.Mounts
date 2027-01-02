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

namespace GS.Mounts.LocalServer.Sessions;

/// <summary>One move at a rate, as it was seen.</summary>
/// <param name="Axis">The axis.</param>
/// <param name="Rate">What it was told, in degrees a second; below 0 the other way.</param>
/// <param name="Speed">How fast it turned; null if the readings do not tell.</param>
/// <param name="Stop">How far it went on once it was told to stop, in degrees, and for how many seconds; null if that is not known.</param>
public readonly record struct GymLegSeen(Axis Axis, double Rate, GymSpeedOf? Speed, (double Degrees, double Seconds)? Stop = null);

/// <summary>Says how the tests of the motors came out. What could not be measured never fails a mount.</summary>
public static class GymJudge
{
    /// <summary>A speed may be off by this much.</summary>
    public const double PassMark = 0.03;

    // Slower by this much at the end than at the start is worth a word.
    private const double Slower = 0.02;

    /// <summary>Judges a test that is done, and adds what was measured to its figures.</summary>
    /// <param name="plan">The test as it was planned.</param>
    /// <param name="legs">Its moves at a rate, in order.</param>
    /// <param name="figures">Its figures.</param>
    public static (GymOutcome Outcome, GymReason? Why) Of(
        GymPlan plan, IReadOnlyList<GymLegSeen> legs, IDictionary<string, double> figures)
    {
        foreach (var (axis, rate) in plan.LeftOut ?? []) figures[GymFigure.At(axis, GymFigure.NoRoom, rate)] = 1;
        return plan.Choice.Test switch
        {
            GymTest.SpeedLadder => Ladder(legs, figures),
            GymTest.StoppingDistance => Stops(legs, figures),
            GymTest.Endurance => Endurance(legs, figures),
            _ => (GymOutcome.Completed, null)
        };
    }

    private static GymOutcome Mark(double off) =>
        off <= PassMark ? GymOutcome.Pass : off <= 2 * PassMark ? GymOutcome.Warn : GymOutcome.Fail;

    private static double Percent(double part) => Math.Round(part * 100, 1);

    private static (GymOutcome, GymReason?) Ladder(IReadOnlyList<GymLegSeen> legs, IDictionary<string, double> figures)
    {
        (double Rate, double Off)? worst = null;
        foreach (var leg in legs)
        {
            if (leg.Speed is not { } speed)
            {
                figures[GymFigure.At(leg.Axis, GymFigure.Missed, leg.Rate)] = 1;
                continue;
            }
            figures[GymFigure.At(leg.Axis, GymFigure.Speed, leg.Rate)] = Math.Round(Math.Abs(speed.Mean), 4);
            var off = speed.Mean / leg.Rate - 1;
            if (worst is null || Math.Abs(off) > Math.Abs(worst.Value.Off)) worst = (Math.Abs(leg.Rate), off);
        }
        if (worst is not { } most) return (GymOutcome.Completed, new GymReason("GymNotMeasured"));
        var mark = Mark(Math.Abs(most.Off));
        return (mark, mark == GymOutcome.Pass ? null : new GymReason("GymSpeedOff", most.Rate, Percent(Math.Abs(most.Off))));
    }

    private static (GymOutcome, GymReason?) Stops(IReadOnlyList<GymLegSeen> legs, IDictionary<string, double> figures)
    {
        foreach (var same in legs.Where(leg => leg.Stop is not null).GroupBy(leg => (leg.Axis, leg.Rate)))
        {
            figures[GymFigure.At(same.Key.Axis, GymFigure.Stop, same.Key.Rate)] = Math.Round(same.Average(l => l.Stop!.Value.Degrees), 2);
            figures[GymFigure.At(same.Key.Axis, GymFigure.StopTime, same.Key.Rate)] = Math.Round(same.Average(l => l.Stop!.Value.Seconds), 2);
        }
        return (GymOutcome.Completed, legs.Any(leg => leg.Stop is not null) ? null : new GymReason("GymNotMeasured"));
    }

    private static (GymOutcome, GymReason?) Endurance(IReadOnlyList<GymLegSeen> legs, IDictionary<string, double> figures)
    {
        var (worst, slowed) = (-1.0, 0.0);
        foreach (var axis in legs.GroupBy(leg => leg.Axis))
        {
            var speeds = axis.Where(leg => leg.Speed is not null).Select(leg => (leg.Rate, Speed: leg.Speed!)).ToList();
            if (speeds.Count == 0) continue;
            var mean = speeds.Average(s => Math.Abs(s.Speed.Mean));
            var uneven = speeds.Max(s => Math.Max(s.Speed.Uneven, Math.Abs(Math.Abs(s.Speed.Mean) / mean - 1)));
            figures[axis.Key + GymFigure.Mean] = Math.Round(mean, 4);
            figures[axis.Key + GymFigure.Uneven] = Percent(uneven);
            worst = Math.Max(worst, uneven);
            // Each way by itself: a load that is not balanced is heavier one way.
            foreach (var way in speeds.GroupBy(s => Math.Sign(s.Rate)))
                slowed = Math.Max(slowed, 1 - way.Last().Speed.Mean / way.First().Speed.Mean);
        }
        if (worst < 0) return (GymOutcome.Completed, new GymReason("GymNotMeasured"));
        var mark = Mark(worst);
        if (slowed >= Slower) return (mark == GymOutcome.Pass ? GymOutcome.Warn : mark, new GymReason("GymSlower", Percent(slowed)));
        return (mark, mark == GymOutcome.Pass ? null : new GymReason("GymUneven", Percent(worst)));
    }
}
