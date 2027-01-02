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

    /// <summary>A time as hours, minutes and seconds, or minutes and seconds.</summary>
    public static string Time(TimeSpan time) =>
        time.ToString(time.TotalHours >= 1 ? @"h\:mm\:ss" : @"m\:ss", CultureInfo.InvariantCulture);
}
