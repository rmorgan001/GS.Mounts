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
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Gym;
using GS.Mounts.Localization;
using Microsoft.Extensions.Localization;

namespace GS.Mounts.WebUI.Pages;

/// <summary>Gym in words.</summary>
internal static class GymText
{
    /// <summary>A reason, with its figures.</summary>
    public static string Of(IStringLocalizer<Strings> text, GymReason reason) => text[reason.Key, reason.Figures];

    /// <summary>What an axis is called on this type of mount.</summary>
    public static string AxisName(IStringLocalizer<Strings> text, Axis axis, AlignmentMode? mode) => mode == AlignmentMode.AltAz
        ? text[axis == Axis.Axis1 ? "Azimuth" : "Altitude"]
        : text[axis == Axis.Axis1 ? "RightAscension" : "Declination"];

    /// <summary>What an axis did in a test that is done, or null for a run kept by a version that did not count it.</summary>
    public static string? Done(IStringLocalizer<Strings> text, IReadOnlyDictionary<string, double> figures, Axis axis, AlignmentMode? mode) =>
        figures.TryGetValue(axis + "Turned", out var turned) && figures.TryGetValue(axis + "Fastest", out var fastest)
            && figures.TryGetValue(axis + "Used", out var used) && figures.TryGetValue(axis + "InReach", out var reach)
            ? text["GymAxisDone", AxisName(text, axis, mode), turned.ToString("0", CultureInfo.CurrentCulture),
                fastest.ToString("0.0", CultureInfo.CurrentCulture), GymState.PercentOf(used, reach)].Value
            : null;

    /// <summary>How a run ended. One that went to its end says how many of its tests could not be done.</summary>
    public static string End(IStringLocalizer<Strings> text, GymEnd end, IReadOnlyList<GymTestRecord> tests)
    {
        var skipped = tests.Where(t => t.Outcome == GymOutcome.Skipped).ToList();
        if (end != GymEnd.Finished || skipped.Count == 0) return text["GymEnd" + end];
        // One that was stopped for a changed setting was made again.
        return text["GymFinishedShort", skipped.Count, tests.Count(t => t.Outcome != GymOutcome.Stopped)];
    }

    /// <summary>A test's name.</summary>
    public static string Test(IStringLocalizer<Strings> text, GymTest test, AlignmentMode? mode) => test switch
    {
        GymTest.Axis1Sweep => text["GymTestSweep", AxisName(text, Axis.Axis1, mode)],
        GymTest.Axis2Sweep => text["GymTestSweep", AxisName(text, Axis.Axis2, mode)],
        _ => text["GymTest" + test]
    };

    /// <summary>What the tests of the motors and the small gears measured, a line for each.</summary>
    public static IReadOnlyList<string> Measured(IStringLocalizer<Strings> text, IReadOnlyDictionary<string, double> figures, AlignmentMode? mode)
    {
        static string Number(double value, string format) => value.ToString(format, CultureInfo.CurrentCulture);
        var said = new List<string>();
        if (figures.TryGetValue(GymFigure.Times, out var times)) said.Add(text["GymTimes", times]);
        if (figures.TryGetValue(GymFigure.Out, out var bar)) said.Add(text["GymBarOut", bar]);
        var (missed, stopped) = (false, false);
        foreach (var axis in (Axis[])[Axis.Axis1, Axis.Axis2])
        {
            var name = AxisName(text, axis, mode);
            if (figures.TryGetValue(axis + GymFigure.Turns, out var turns)) said.Add(text["GymTurnsLine", name, turns]);
            if (figures.TryGetValue(axis + GymFigure.Mean, out var mean) && figures.TryGetValue(axis + GymFigure.Uneven, out var uneven))
                said.Add(text["GymMeanLine", name, Number(mean, "0.###"), Number(uneven, "0.0")]);
            foreach (var rate in Rates(figures, axis))
            {
                double? At(string what, double signed) => figures.TryGetValue(GymFigure.At(axis, what, signed), out var v) ? v : null;
                double? Both(string what) => At(what, rate) is { } a ? At(what, -rate) is { } b ? (a + b) / 2 : a : At(what, -rate);
                string Off(double signed) => At(GymFigure.Speed, signed) is { } speed ? Number(100 * (speed / rate - 1), "+0.0;-0.0;0.0") + "%" : "–";
                if (At(GymFigure.NoRoom, rate) is not null) said.Add(text["GymSpeedNoRoom", name, rate]);
                if (Both(GymFigure.Speed) is not null || Both(GymFigure.Missed) is not null)
                    said.Add(text["GymSpeedLine", name, rate, Off(rate), Off(-rate)]);
                missed |= Both(GymFigure.Missed) is not null;
                if (Both(GymFigure.Stop) is not { } stop || Both(GymFigure.StopTime) is not { } took) continue;
                stopped = true;
                said.Add(text["GymStopLine", name, rate, Number(stop, "0.00"), Number(took, "0.0")]
                    + (Both(GymFigure.StopBefore) is { } before ? " " + text["GymStopBefore", Number(before, "0.00")] : ""));
            }
        }
        if (figures.TryGetValue(GymFigure.Volts, out var volts)) said.Add(text["GymVolts", Number(volts, "0.0")]);
        if (missed) said.Add(text["GymNotMeasured"]);
        if (stopped) said.Add(text["GymStopNote"]);
        return said;
    }

    // The speeds that there are figures of for an axis, the slowest first.
    private static IReadOnlyList<double> Rates(IReadOnlyDictionary<string, double> figures, Axis axis) =>
    [
        .. figures.Keys.Where(k => k.StartsWith(axis.ToString(), StringComparison.Ordinal))
            .Select(k => k.LastIndexOfAny(['+', '-']) is > 0 and var sign
                && double.TryParse(k.AsSpan(sign + 1), CultureInfo.InvariantCulture, out var rate) ? rate : 0)
            .Where(rate => rate > 0).Distinct().Order()
    ];

    /// <summary>A time as hours, minutes and seconds, or minutes and seconds.</summary>
    public static string Time(TimeSpan time) =>
        time.ToString(time.TotalHours >= 1 ? @"h\:mm\:ss" : @"m\:ss", CultureInfo.InvariantCulture);
}
