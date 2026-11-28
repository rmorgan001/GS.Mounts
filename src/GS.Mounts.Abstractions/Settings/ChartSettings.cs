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
namespace GS.Mounts.Abstractions.Settings;

/// <summary>Which chart the Charts card shows.</summary>
public enum ChartKind
{
    /// <summary>Axis positions over time.</summary>
    Plot,
    /// <summary>Guide pulses over time.</summary>
    Pulses
}

/// <summary>What the position plot measures.</summary>
public enum PlotScale
{
    /// <summary>Arc seconds.</summary>
    Arcseconds,
    /// <summary>Degrees.</summary>
    Degrees,
    /// <summary>Motor steps.</summary>
    Steps
}

/// <summary>What the pulse chart measures.</summary>
public enum PulseUnit
{
    /// <summary>Arc seconds moved.</summary>
    Arcseconds,
    /// <summary>The pulse's length.</summary>
    Milliseconds,
    /// <summary>Motor steps moved.</summary>
    Steps
}

/// <summary>How a series is drawn.</summary>
public enum SeriesStyle
{
    /// <summary>Points joined.</summary>
    Line,
    /// <summary>A bar from zero for each point.</summary>
    Column,
    /// <summary>Level until the next point.</summary>
    Step,
    /// <summary>Points alone.</summary>
    Scatter
}

/// <summary>Which way zooming stretches a chart.</summary>
public enum ChartZoom
{
    /// <summary>Time.</summary>
    X,
    /// <summary>Value.</summary>
    Y,
    /// <summary>Both.</summary>
    Both
}

/// <summary>One line of a chart.</summary>
/// <param name="Shown">It is drawn.</param>
/// <param name="Color">As #rrggbb.</param>
/// <param name="Style">How it is drawn.</param>
/// <param name="PointSize">The size of its points; 0 draws none, except in a scatter.</param>
/// <param name="Invert">Drawn upside down.</param>
public sealed record ChartSeries(bool Shown, string Color, SeriesStyle Style, int PointSize = 0, bool Invert = false)
{
    /// <summary>The largest point size.</summary>
    public const int LargestPoint = 19;
}

/// <summary>The position plot's choices.</summary>
public sealed record PlotSettings
{
    /// <summary>The fewest points that may be kept.</summary>
    public const int FewestPoints = 500;
    /// <summary>The most points that may be kept.</summary>
    public const int MostPoints = 50000;

    /// <summary>What is measured.</summary>
    public PlotScale Scale { get; init; }
    /// <summary>Measured from 90 degrees of each axis.</summary>
    public bool ZeroBased { get; init; }
    /// <summary>In arc seconds while tracking, the tracking rate is taken out of the first axis.</summary>
    public bool Normalise { get; init; } = true;
    /// <summary>How many points each line keeps.</summary>
    public int MaxPoints { get; init; } = 5000;
    /// <summary>How many seconds show.</summary>
    public int Seconds { get; init; } = 40;
    /// <summary>Which way zooming stretches.</summary>
    public ChartZoom Zoom { get; init; } = ChartZoom.Both;
    /// <summary>Points are written to the log.</summary>
    public bool Logging { get; init; }
    /// <summary>The first axis.</summary>
    public ChartSeries Axis1 { get; init; } = new(true, "#5f9ea0", SeriesStyle.Line, 1);
    /// <summary>The second axis.</summary>
    public ChartSeries Axis2 { get; init; } = new(true, "#cd5c5c", SeriesStyle.Line, 1);
}

/// <summary>The pulse chart's choices.</summary>
public sealed record PulseChartSettings
{
    /// <summary>The most points that may be kept.</summary>
    public const int MostPoints = 10000;
    /// <summary>The shortest time shown, in seconds.</summary>
    public const int FewestSeconds = 10;
    /// <summary>The longest time shown, in seconds.</summary>
    public const int MostSeconds = 120;

    /// <summary>What is measured.</summary>
    public PulseUnit Scale { get; init; }
    /// <summary>How many seconds show.</summary>
    public int Seconds { get; init; } = 40;
    /// <summary>How many points each line keeps.</summary>
    public int MaxPoints { get; init; } = 3000;
    /// <summary>Which way zooming stretches.</summary>
    public ChartZoom Zoom { get; init; } = ChartZoom.Y;
    /// <summary>Points are written to the log.</summary>
    public bool Logging { get; init; }
    /// <summary>Right ascension pulses.</summary>
    public ChartSeries RaDuration { get; init; } = new(true, "#5f9ea0", SeriesStyle.Column);
    /// <summary>Right ascension pulses refused.</summary>
    public ChartSeries RaRejected { get; init; } = new(true, "#00ff00", SeriesStyle.Scatter, 4);
    /// <summary>PHD2's right ascension error.</summary>
    public ChartSeries RaPhd { get; init; } = new(false, "#008000", SeriesStyle.Line);
    /// <summary>Declination pulses.</summary>
    public ChartSeries DecDuration { get; init; } = new(true, "#cd5c5c", SeriesStyle.Column);
    /// <summary>Declination pulses refused.</summary>
    public ChartSeries DecRejected { get; init; } = new(true, "#ffd700", SeriesStyle.Scatter, 4);
    /// <summary>PHD2's declination error.</summary>
    public ChartSeries DecPhd { get; init; } = new(false, "#ff0000", SeriesStyle.Line);
}

/// <summary>A mount's Charts card.</summary>
public sealed record ChartSettings
{
    /// <summary>The chart on the front.</summary>
    public ChartKind Showing { get; init; }
    /// <summary>The position plot.</summary>
    public PlotSettings Plot { get; init; } = new();
    /// <summary>The pulse chart.</summary>
    public PulseChartSettings Pulses { get; init; } = new();
}
