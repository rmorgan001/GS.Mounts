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
using GS.Mounts.Abstractions;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Astronomy;
using GS.Mounts.Core.Domain;

namespace GS.Mounts.WebUI.ViewModels;

/// <summary>A value at a time.</summary>
public readonly record struct ChartPoint(DateTime Utc, double Value);

/// <summary>One line of a chart, ready to draw.</summary>
/// <param name="Key">The resource naming it.</param>
/// <param name="Choice">How it is drawn.</param>
/// <param name="Points">Its points in the time shown, oldest first.</param>
/// <param name="Latest">Its latest value as written, or null before there is one.</param>
public sealed record ChartLine(string Key, ChartSeries Choice, IReadOnlyList<ChartPoint> Points, string? Latest);

/// <summary>A chart as it stands: what to draw and the ranges of its axes.</summary>
public sealed record ChartView(
    IReadOnlyList<ChartLine> Lines, DateTime From, DateTime To, double Bottom, double Top);

/// <summary>Whether a chart is gathering.</summary>
public enum ChartRun
{
    /// <summary>Not started.</summary>
    Stopped,
    /// <summary>Gathering.</summary>
    Running,
    /// <summary>Held: what arrives meanwhile is left out.</summary>
    Paused
}

/// <summary>
/// The position plot and pulse chart of one mount, as GSServer's Plot and Pulses tabs. What is measured is kept as
/// it arrived, so a change of scale redraws what is already there.
/// </summary>
public sealed class ChartsViewModel(TimeProvider? time = null)
{
    private readonly record struct Position(DateTime Utc, double Axis1, double Axis2, double Tracked);

    // Arc seconds of tracking up to a sample, taken out of axis 1 when normalised.
    private double _tracked;
    private DateTime? _trackedUntil;

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly List<Position> _positions = [];
    private readonly List<PulseEntry> _pulses = [];
    private readonly List<PhdStep> _phd = [];
    private long _version = -1;
    private HashSet<PulseEntry> _seen = new(ReferenceEqualityComparer.Instance);
    private long _phdSeen;
    private ChartScales? _scales;
    private DateTime? _plotHeld;
    private DateTime? _pulsesHeld;

    /// <summary>Whether the plot is gathering.</summary>
    public ChartRun Plot { get; private set; }

    /// <summary>Whether the pulse chart is gathering.</summary>
    public ChartRun Pulses { get; private set; }

    // How far each chart's time and values are stretched: 1 shows the seconds chosen and fits all the values.
    private (double X, double Y) _plotZoom = (1, 1);
    private (double X, double Y) _pulseZoom = (1, 1);

    // Whether the log has the recording's Start, settings and series.
    private bool _plotLogged;
    private bool _pulsesLogged;

    private DateTime Now => _time.GetUtcNow().UtcDateTime;

    private ChartRun Run(ChartKind kind) => kind == ChartKind.Plot ? Plot : Pulses;

    /// <summary>Starts a chart afresh, or stops it, leaving what it has.</summary>
    public void StartStop(ChartKind kind, MountPanelState state, PhdState phd)
    {
        if (Run(kind) != ChartRun.Stopped)
        {
            Set(kind, ChartRun.Stopped, Now);
            return;
        }
        Clear(kind);
        // Only what arrives from now on.
        if (kind == ChartKind.Pulses) Mark(state, phd);
        Set(kind, ChartRun.Running, null);
    }

    /// <summary>Holds a running chart, or lets a held one go on.</summary>
    public void PauseResume(ChartKind kind, MountPanelState state, PhdState phd)
    {
        if (Run(kind) == ChartRun.Running) Set(kind, ChartRun.Paused, Now);
        else if (Run(kind) == ChartRun.Paused)
        {
            if (kind == ChartKind.Pulses) Mark(state, phd);
            Set(kind, ChartRun.Running, null);
        }
    }

    /// <summary>Empties a chart.</summary>
    public void Clear(ChartKind kind)
    {
        if (kind == ChartKind.Plot) _plotLogged = false;
        else _pulsesLogged = false;
        if (kind == ChartKind.Plot)
        {
            _positions.Clear();
            (_tracked, _trackedUntil, _version) = (0, null, -1);
        }
        else
        {
            _pulses.Clear();
            _phd.Clear();
        }
    }

    /// <summary>Stretches or shrinks a chart, the way chosen.</summary>
    public void Zoom(ChartKind kind, ChartZoom way, bool closer)
    {
        var by = closer ? 1.25 : 0.8;
        var (x, y) = kind == ChartKind.Plot ? _plotZoom : _pulseZoom;
        if (way is ChartZoom.X or ChartZoom.Both) x = Math.Clamp(x * by, 0.1, 100);
        if (way is ChartZoom.Y or ChartZoom.Both) y = Math.Clamp(y * by, 0.1, 1000);
        SetZoom(kind, (x, y));
    }

    /// <summary>A chart back to the seconds chosen and all the values.</summary>
    public void Fit(ChartKind kind) => SetZoom(kind, (1, 1));

    private void SetZoom(ChartKind kind, (double X, double Y) zoom)
    {
        if (kind == ChartKind.Plot) _plotZoom = zoom;
        else _pulseZoom = zoom;
    }

    /// <summary>
    /// Takes what is new from the mount and PHD2. Returns the lines to write to the chart logs, each with its chart:
    /// GSServer's, which its chart viewer reads. Logging switched on begins a recording.
    /// </summary>
    public IReadOnlyList<(string Chart, string Point)> Sample(
        MountPanelState state, PhdState phd, ChartSettings chosen)
    {
        var log = new List<(string, string)>();
        _scales = state.Scales ?? _scales;
        // Switching logging off ends the recording; the next one begins with its own heading.
        if (!chosen.Plot.Logging) _plotLogged = false;
        if (!chosen.Pulses.Logging) _pulsesLogged = false;
        // A held plot is still followed: the mount goes on tracking, and normalising must take all of that out.
        if (Plot != ChartRun.Stopped) SamplePosition(state, chosen.Plot, log);
        if (Pulses == ChartRun.Running) SamplePulses(state, phd, chosen.Pulses, log);
        return log;
    }

    private void SamplePosition(MountPanelState state, PlotSettings chosen, List<(string, string)> log)
    {
        if (state.Snapshot is not { } now || state.Stale || now.Version == _version) return;
        _version = now.Version;
        var utc = now.SampleUtc;
        // The axis turns the other way south of the equator.
        if (now.Tracking && now.Slew == SlewState.None && _trackedUntil is { } last && utc > last)
        {
            var direction = state.Latitude < 0 ? -1 : 1;
            var speed = (_scales?.BaseRates ?? new BaseTrackingRates()).For(now.TrackingRate);
            _tracked += direction * speed * (utc - last).TotalSeconds;
        }
        _trackedUntil = utc;
        if (Plot != ChartRun.Running) return;
        _positions.Add(new Position(utc, now.Axis1.Degrees, now.Axis2.Degrees, _tracked));
        Trim(_positions, chosen.MaxPoints);
        if (!chosen.Logging) return;
        var added = _positions[^1];
        if (!_plotLogged)
        {
            _plotLogged = true;
            Heading(log, ChartKind.Plot, utc, state, chosen.Scale == PlotScale.Arcseconds ? "ArcSecs" : $"{chosen.Scale}",
                [("IsZeroBased", $"{chosen.ZeroBased}"), ("MaxPoints", Invariant($"{chosen.MaxPoints}"))],
                [("Values1", "Axis1", chosen.Axis1), ("Values2", "Axis2", chosen.Axis2)]);
        }
        log.Add(Point(ChartKind.Plot, utc, Value(added, 1, chosen), "Values1"));
        log.Add(Point(ChartKind.Plot, utc, Value(added, 2, chosen), "Values2"));
    }

    private void SamplePulses(
        MountPanelState state, PhdState phd, PulseChartSettings chosen, List<(string, string)> log)
    {
        void Logged(DateTime utc, double value, string set)
        {
            if (!chosen.Logging || !double.IsFinite(value)) return;
            if (!_pulsesLogged)
            {
                _pulsesLogged = true;
                Heading(log, ChartKind.Pulses, utc, state, chosen.Scale == PulseUnit.Arcseconds ? "ArcSecs" : $"{chosen.Scale}",
                    [("MaxPoints", Invariant($"{chosen.MaxPoints}"))],
                    [
                        ("Values1", "RaDuration", chosen.RaDuration), ("Values2", "DecDuration", chosen.DecDuration),
                        ("Values3", "RaRejected", chosen.RaRejected), ("Values4", "DecRejected", chosen.DecRejected),
                        ("Values5", "RaPhd", chosen.RaPhd), ("Values6", "DecPhd", chosen.DecPhd)
                    ]);
            }
            log.Add(Point(ChartKind.Pulses, utc, value, set));
        }

        foreach (var pulse in state.Pulses.Where(p => !_seen.Contains(p)))
        {
            _pulses.Add(pulse);
            var ra = pulse.Axis == Axis.Axis1;
            var choice = ra
                ? pulse.Rejected ? chosen.RaRejected : chosen.RaDuration
                : pulse.Rejected ? chosen.DecRejected : chosen.DecDuration;
            var set = ra ? pulse.Rejected ? "Values3" : "Values1" : pulse.Rejected ? "Values4" : "Values2";
            Logged(pulse.Utc, Value(pulse, chosen.Scale) * (choice.Invert ? -1 : 1), set);
        }
        foreach (var step in phd.Steps.Where(s => s.Number > _phdSeen))
        {
            _phd.Add(step);
            Logged(step.Utc, PhdValue(step, Axis.Axis1, chosen.RaPhd, chosen.Scale), "Values5");
            Logged(step.Utc, PhdValue(step, Axis.Axis2, chosen.DecPhd, chosen.Scale), "Values6");
        }
        Mark(state, phd);
        // Each line keeps as many points as chosen, so the whole keeps enough for them.
        foreach (var axis in new[] { Axis.Axis1, Axis.Axis2 })
            foreach (var rejected in new[] { false, true })
            {
                var over = _pulses.Count(p => p.Axis == axis && p.Rejected == rejected) - chosen.MaxPoints;
                if (over <= 0) continue;
                _pulses.RemoveAll(p => p.Axis == axis && p.Rejected == rejected && over-- > 0);
            }
        Trim(_phd, chosen.MaxPoints);
    }

    private void Mark(MountPanelState state, PhdState phd)
    {
        _seen = new HashSet<PulseEntry>(state.Pulses, ReferenceEqualityComparer.Instance);
        // A new connection counts afresh only in a new feed, which numbers on, so the largest seen stands.
        if (phd.Steps.Count > 0) _phdSeen = Math.Max(_phdSeen, phd.Steps[^1].Number);
    }

    /// <summary>The position plot as chosen.</summary>
    public ChartView PlotView(PlotSettings chosen)
    {
        var (from, to) = Window(_plotHeld, chosen.Seconds, _plotZoom.X);
        var shown = _positions.Where(p => p.Utc >= from && p.Utc <= to).ToList();
        ChartLine Line(int axis, ChartSeries choice)
        {
            var points = shown.Select(p => new ChartPoint(p.Utc, Value(p, axis, chosen))).ToList();
            var latest = _positions.Count == 0 ? null : Written(Value(_positions[^1], axis, chosen), chosen.Scale);
            return new ChartLine(axis == 1 ? "Axis1" : "Axis2", choice, points, latest);
        }
        var lines = new[] { Line(1, chosen.Axis1), Line(2, chosen.Axis2) };
        var values = lines.Where(l => l.Choice.Shown).SelectMany(l => l.Points).Select(p => p.Value).ToList();
        var (low, high) = values.Count == 0 ? (-3d, 3d) : (values.Min(), values.Max());
        // Some room above and below, and a height even when nothing moves.
        var middle = (low + high) / 2;
        var half = Math.Max((high - low) * 0.55, chosen.Scale == PlotScale.Degrees ? 0.001 : 1) / _plotZoom.Y;
        return new ChartView(lines, from, to, middle - half, middle + half);
    }

    /// <summary>The pulse chart as chosen.</summary>
    public ChartView PulseView(PulseChartSettings chosen)
    {
        var (from, to) = Window(_pulsesHeld, chosen.Seconds, _pulseZoom.X);

        ChartLine Durations(string key, ChartSeries choice, Axis axis, bool rejected)
        {
            var all = _pulses.Where(p => p.Axis == axis && p.Rejected == rejected).ToList();
            var points = all.Where(p => p.Utc >= from && p.Utc <= to)
                .Select(p => new ChartPoint(p.Utc, Value(p, chosen.Scale) * (choice.Invert ? -1 : 1))).ToList();
            string? latest = null;
            if (all.Count > 0)
            {
                var last = all[^1];
                latest = Written(Value(last, chosen.Scale) * (choice.Invert ? -1 : 1));
                // How far the pulse's length was from what was asked.
                if (!rejected)
                    latest += string.Create(CultureInfo.InvariantCulture,
                        $" ({last.ActualMilliseconds - last.RequestedMilliseconds:+0.0;-0.0;0.0} ms)");
            }
            return new ChartLine(key, choice, points, latest);
        }

        ChartLine Phd(string key, ChartSeries choice, Axis axis)
        {
            double Of(PhdStep s) => PhdValue(s, axis, choice, chosen.Scale);
            var points = _phd.Where(s => s.Utc >= from && s.Utc <= to)
                .Select(s => new ChartPoint(s.Utc, Of(s))).Where(p => double.IsFinite(p.Value)).ToList();
            var latest = _phd.Count == 0 ? double.NaN : Of(_phd[^1]);
            return new ChartLine(key, choice, points, double.IsFinite(latest) ? Written(latest) : null);
        }

        var lines = new[]
        {
            Durations("ChartRaDuration", chosen.RaDuration, Axis.Axis1, false),
            Durations("ChartRaRejected", chosen.RaRejected, Axis.Axis1, true),
            Phd("ChartRaPhd", chosen.RaPhd, Axis.Axis1),
            Durations("ChartDecDuration", chosen.DecDuration, Axis.Axis2, false),
            Durations("ChartDecRejected", chosen.DecRejected, Axis.Axis2, true),
            Phd("ChartDecPhd", chosen.DecPhd, Axis.Axis2)
        };
        // Zero stays in the middle.
        var largest = lines.Where(l => l.Choice.Shown).SelectMany(l => l.Points).Select(p => Math.Abs(p.Value))
            .Append(3).Max() * 1.1 / _pulseZoom.Y;
        return new ChartView(lines, from, to, -largest, largest);
    }

    private (DateTime From, DateTime To) Window(DateTime? held, int seconds, double zoom)
    {
        var to = held ?? Now;
        return (to - TimeSpan.FromSeconds(seconds / zoom), to);
    }

    private double Value(Position p, int axis, PlotSettings chosen)
    {
        var degrees = (axis == 1 ? p.Axis1 : p.Axis2) - (chosen.ZeroBased ? 90 : 0);
        var choice = axis == 1 ? chosen.Axis1 : chosen.Axis2;
        var value = chosen.Scale switch
        {
            PlotScale.Degrees => degrees,
            PlotScale.Steps => Math.Round(degrees / 360 * Steps(axis == 1 ? Axis.Axis1 : Axis.Axis2)),
            _ => degrees * 3600 - (axis == 1 && chosen.Normalise ? p.Tracked : 0)
        };
        return choice.Invert ? -value : value;
    }

    // As GSServer: right ascension is drawn the other way up, to lie against its pulses.
    private double PhdValue(PhdStep step, Axis axis, ChartSeries choice, PulseUnit unit)
    {
        var arcseconds = axis == Axis.Axis1 ? -step.RaArcseconds : step.DecArcseconds;
        return FromArcseconds(arcseconds, axis, unit) * (choice.Invert ? -1 : 1);
    }

    // ---- The chart logs, as GSServer writes them: chart|code|time|columns -------------------------------

    private static string Invariant(FormattableString text) => FormattableString.Invariant(text);

    // GSServer's numbers: chart 1 is pulses and 2 the plot; code 1 Start, 3 Data, 4 Point, 5 Series.
    private static (string, string) Line(ChartKind kind, int code, DateTime utc, string columns) =>
        (kind.ToString(), string.Create(CultureInfo.InvariantCulture,
            $"{(kind == ChartKind.Plot ? 2 : 1)}|{code}|{utc.ToLocalTime():yyyy-MM-dd HH:mm:ss.fff}|{columns}"));

    private static (string, string) Point(ChartKind kind, DateTime utc, double value, string set) =>
        Line(kind, 4, utc, Invariant($"{value:0.####}|{set}"));

    private void Heading(List<(string, string)> log, ChartKind kind, DateTime utc, MountPanelState state,
        string scale, IEnumerable<(string Key, string Value)> own,
        IEnumerable<(string Set, string Title, ChartSeries Choice)> series)
    {
        log.Add(Line(kind, 1, utc, $"Start|{kind}"));
        var rates = _scales;
        var data = new List<(string Key, string Value)>
        {
            ("GSVersion", $"{typeof(ChartsViewModel).Assembly.GetName().Version}"),
            ("MountName", state.DisplayName.Length > 0
                ? state.DisplayName.Replace('|', '/')
                : SlotLabel.ChooserName(state.Slot)),
            ("RaStepsPerSecond", Invariant($"{Steps(Axis.Axis1) / 1_296_000.0}")),
            ("DecStepsPerSecond", Invariant($"{Steps(Axis.Axis2) / 1_296_000.0}")),
            ("Scale", scale),
            ("GuideRateDec", Invariant($"{rates?.GuideRateDeclination}")),
            ("GuideRateRa", Invariant($"{rates?.GuideRateRightAscension}"))
        };
        data.AddRange(own);
        log.AddRange(data.Select(d => Line(kind, 3, utc, $"{d.Key}|{d.Value}")));
        foreach (var (set, title, choice) in series)
        {
            var type = choice.Style switch
            {
                SeriesStyle.Column => "GColumnSeries",
                SeriesStyle.Step => "GStepLineSeries",
                SeriesStyle.Scatter => "GScatterSeries",
                _ => "GLineSeries"
            };
            // type|set|title|stroke|thickness|fill|min width|scales at|point size
            log.Add(Line(kind, 5, utc,
                Invariant($"{type}|{set}|{title}|{choice.Color}|1|{choice.Color}|0|0|{choice.PointSize}")));
        }
    }

    // As GSServer: the distance the pulse's length moves at its rate, upside down.
    private double Value(PulseEntry pulse, PulseUnit unit)
    {
        var sign = pulse.RateDegreesPerSecond < 0 ? 1 : -1;
        var milliseconds = Math.Abs(pulse.RequestedMilliseconds);
        var arcseconds = milliseconds / 1000.0 * Math.Abs(pulse.RateDegreesPerSecond) * 3600;
        return sign * unit switch
        {
            PulseUnit.Milliseconds => milliseconds,
            PulseUnit.Steps => Math.Truncate(arcseconds / 1_296_000 * Steps(pulse.Axis)),
            _ => arcseconds
        };
    }

    // PHD2 needs no mount, but milliseconds and steps do: NaN until a connected one has been seen.
    private double FromArcseconds(double arcseconds, Axis axis, PulseUnit unit)
    {
        switch (unit)
        {
            case PulseUnit.Milliseconds:
                var rate = axis == Axis.Axis1 ? _scales?.GuideRateRightAscension : _scales?.GuideRateDeclination;
                return rate is { } r && r != 0 ? arcseconds / 3600 / Math.Abs(r) * 1000 : double.NaN;
            case PulseUnit.Steps:
                return Steps(axis) is > 0 and var steps
                    ? Math.Truncate(arcseconds / 1_296_000 * steps)
                    : double.NaN;
            default:
                return arcseconds;
        }
    }

    // Steps are known once a connected mount has been seen.
    private long Steps(Axis axis) =>
        (axis == Axis.Axis1 ? _scales?.StepsPerRevolutionAxis1 : _scales?.StepsPerRevolutionAxis2) ?? 0;

    private static string Written(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    private static string Written(double value, PlotScale scale) => value.ToString(
        scale switch { PlotScale.Degrees => "0.####", PlotScale.Steps => "0", _ => "0.##" },
        CultureInfo.InvariantCulture);

    private void Set(ChartKind kind, ChartRun run, DateTime? held)
    {
        if (kind == ChartKind.Plot) (Plot, _plotHeld) = (run, held);
        else (Pulses, _pulsesHeld) = (run, held);
    }

    private static void Trim<T>(List<T> list, int most)
    {
        if (list.Count > most) list.RemoveRange(0, list.Count - most);
    }
}
