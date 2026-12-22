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

namespace GS.Mounts.WebUI.ViewModels;

/// <summary>One syncs's place on the sky plot, in plot units, with the arrow of what the model leaves over.</summary>
/// <param name="Id">The measurement.</param>
/// <param name="Kind">Included, Kept, Gross, Outlier, User or Provisional.</param>
/// <param name="X">Across, from the plot's west-most edge in the plot's width units.</param>
/// <param name="Y">Down, from the plot's top edge (north).</param>
/// <param name="ArrowX">How far the arrow goes across; 0 when there is none.</param>
/// <param name="ArrowY">How far the arrow goes down; north is up, so a leftover to the north is negative.</param>
/// <param name="HourAngleHours">Where it was on the sky.</param>
/// <param name="DeclinationDegrees">Where it was on the sky.</param>
/// <param name="ErrorArcsec">The size of what the model leaves over, or null when there is no fit.</param>
public sealed record SkyDot(
    Guid Id, string Kind, double X, double Y, double ArrowX, double ArrowY, double HourAngleHours, double DeclinationDegrees, double? ErrorArcsec)
{
    /// <summary>The sync is not in the fit.</summary>
    public bool Aside => Kind is "Gross" or "Outlier" or "User" or "Provisional" or "BelowAltitude" or "NearPole" or "Duplicate" or "AgedOut";

    /// <summary>The arrow is long enough to be seen.</summary>
    public bool HasArrow => Math.Abs(ArrowX) + Math.Abs(ArrowY) >= 0.5;
}

/// <summary>
/// The sky plot of the pointing model card (spec section 13, part 5): each sync at its hour angle and declination, with an arrow for what
/// the model leaves over (data minus model; right is towards the west, up is north). The arrows share one scale, chosen so that most are a
/// readable length, and a scale bar says what it is.
/// </summary>
public sealed class SkyPlotView
{
    private const double LongestArrow = 45, TypicalArrow = 18;

    /// <summary>How far from a sync it counts as covering the sky: hours either side, and degrees either side.</summary>
    public const double CoverHours = 1, CoverDegrees = 10;

    /// <summary>The plot's width and height in plot units.</summary>
    public const double Width = 300, Height = 170;

    /// <summary>The hour angles at the left and right edges, hours.</summary>
    public double HourAngleFrom { get; private init; }

    /// <summary>The hour angles at the left and right edges, hours.</summary>
    public double HourAngleTo { get; private init; }

    /// <summary>The declinations at the bottom and top edges, degrees.</summary>
    public double DeclinationFrom { get; private init; }

    /// <summary>The declinations at the bottom and top edges, degrees.</summary>
    public double DeclinationTo { get; private init; }

    /// <summary>The ground each sync in the fit covers, as rectangles on the plot: overlapping ones darken.</summary>
    public IReadOnlyList<(double X, double Y, double Width, double Height)> Covered { get; private set; } = [];

    /// <summary>Where the next useful sync would be on the plot, or null with none.</summary>
    public (double X, double Y)? Target { get; private set; }

    /// <summary>The syncs.</summary>
    public IReadOnlyList<SkyDot> Dots { get; private set; } = [];

    /// <summary>What the scale bar stands for, arcseconds.</summary>
    public double ScaleBarArcsec { get; private init; }

    /// <summary>How long the scale bar is, in plot units.</summary>
    public double ScaleBarLength { get; private init; }

    /// <summary>Some arrows are shown: a fit exists to leave something over.</summary>
    public bool HasArrows => Dots.Any(d => d.ErrorArcsec is not null);

    /// <summary>The hour angles to label, hours.</summary>
    public IEnumerable<int> HourAngleTicks() => Enumerable.Range((int)Math.Ceiling(HourAngleFrom), (int)(Math.Floor(HourAngleTo) - Math.Ceiling(HourAngleFrom)) + 1).Where(h => h % 2 == 0);

    /// <summary>The declinations to label, degrees.</summary>
    public IEnumerable<int> DeclinationTicks() => Enumerable.Range((int)Math.Ceiling(DeclinationFrom / 30), (int)(Math.Floor(DeclinationTo / 30) - Math.Ceiling(DeclinationFrom / 30)) + 1).Select(k => k * 30);

    /// <summary>Plot units across for an hour angle.</summary>
    public double XOf(double hours) => (hours - HourAngleFrom) / (HourAngleTo - HourAngleFrom) * Width;

    /// <summary>Plot units down for a declination.</summary>
    public double YOf(double degrees) => (DeclinationTo - degrees) / (DeclinationTo - DeclinationFrom) * Height;

    /// <summary>Lays out the plot.</summary>
    /// <param name="points">The syncs of the frame.</param>
    /// <param name="next">The next useful place for a sync, drawn too, or null.</param>
    public static SkyPlotView Of(IReadOnlyList<SkyPointState> points, NextSyncState? next = null)
    {
        double hourFrom = -6, hourTo = 6, decFrom = -30, decTo = 60;
        if (points.Count > 0)
        {
            hourFrom = Math.Max(-12, Math.Min(-6, Math.Floor(points.Min(p => p.HourAngleHours) - 0.5)));
            hourTo = Math.Min(12, Math.Max(6, Math.Ceiling(points.Max(p => p.HourAngleHours) + 0.5)));
            decFrom = Math.Max(-90, Math.Min(-30, Math.Floor(points.Min(p => p.DeclinationDegrees) / 10) * 10 - 10));
            decTo = Math.Min(90, Math.Max(60, Math.Ceiling(points.Max(p => p.DeclinationDegrees) / 10) * 10 + 10));
        }

        if (next is not null)
        {
            hourFrom = Math.Min(hourFrom, Math.Floor(next.HourAngleHours - 0.5));
            hourTo = Math.Max(hourTo, Math.Ceiling(next.HourAngleHours + 0.5));
            decFrom = Math.Min(decFrom, Math.Floor(next.DeclinationDegrees / 10) * 10 - 10);
            decTo = Math.Max(decTo, Math.Ceiling(next.DeclinationDegrees / 10) * 10 + 10);
        }

        var sizes = points.Where(p => p.ResidualRaArcsec is not null).Select(p => Math.Sqrt(p.ResidualRaArcsec!.Value * p.ResidualRaArcsec.Value + p.ResidualDecArcsec!.Value * p.ResidualDecArcsec.Value)).Order().ToArray();
        // The arrows' scale: the 80th percentile one is a typical length, and none is longer than the longest allowed.
        var typical = sizes.Length == 0 ? 0 : sizes[(int)Math.Min(sizes.Length - 1, Math.Floor(sizes.Length * 0.8))];
        var perArcsec = typical > 0 ? TypicalArrow / typical : 1;
        var bar = NiceNumber(20 / perArcsec);
        var view = new SkyPlotView
        {
            HourAngleFrom = hourFrom, HourAngleTo = hourTo, DeclinationFrom = decFrom, DeclinationTo = decTo, ScaleBarArcsec = bar, ScaleBarLength = bar * perArcsec,
        };
        view.Dots =
        [.. points.Select(p =>
        {
            double ax = 0, ay = 0;
            double? error = null;
            if (p.ResidualRaArcsec is { } ra && p.ResidualDecArcsec is { } dec)
            {
                error = Math.Sqrt(ra * ra + dec * dec);
                var length = Math.Min(error.Value * perArcsec, LongestArrow);
                if (error > 0) (ax, ay) = (ra / error.Value * length, -dec / error.Value * length);
            }

            return new SkyDot(p.Id, p.Kind, view.XOf(p.HourAngleHours), view.YOf(p.DeclinationDegrees), ax, ay, p.HourAngleHours, p.DeclinationDegrees, error);
        })];
        view.Covered =
        [.. points.Where(p => p.Kind is "Included" or "Kept").Select(p =>
        {
            double left = Math.Max(0, view.XOf(p.HourAngleHours - CoverHours)), right = Math.Min(Width, view.XOf(p.HourAngleHours + CoverHours));
            double top = Math.Max(0, view.YOf(p.DeclinationDegrees + CoverDegrees)), bottom = Math.Min(Height, view.YOf(p.DeclinationDegrees - CoverDegrees));
            return (left, top, Math.Max(0, right - left), Math.Max(0, bottom - top));
        })];
        if (next is not null) view.Target = (view.XOf(next.HourAngleHours), view.YOf(next.DeclinationDegrees));
        return view;
    }

    // 1, 2 or 5 times a power of ten, the nearest below the figure: a scale bar of a number people can read off.
    private static double NiceNumber(double value)
    {
        if (!(value > 0) || double.IsInfinity(value)) return 10;
        var power = Math.Pow(10, Math.Floor(Math.Log10(value)));
        var lead = value / power;
        return (lead >= 5 ? 5 : lead >= 2 ? 2 : 1) * power;
    }
}
