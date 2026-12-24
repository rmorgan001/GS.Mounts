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
namespace GS.Mounts.Core.Pec;

/// <summary>What a resync found.</summary>
/// <param name="ShiftDegrees">
/// How far along the worm the curve was moved, 0 to 360: the error seen at worm phase θ is the curve's at θ + shift.
/// </param>
/// <param name="Gain">How large the error seen is beside the curve: 1 is the same size.</param>
/// <param name="Explained">
/// The share, 0 to 1, of the error seen, with its drift taken out, that the moved curve accounts for.
/// </param>
/// <param name="ResidualRmsArcseconds">What the moved curve and the drift left unexplained.</param>
/// <param name="TurnsCovered">Worm turns the samples covered.</param>
/// <param name="Ambiguous">Another place along the worm fits nearly as well, so the shift cannot be trusted.</param>
/// <param name="Inverted">The error seen fits the curve best upside down: a source of the other sign.</param>
public sealed record PecResyncResult(
    double ShiftDegrees, double Gain, double Explained, double ResidualRmsArcseconds, double TurnsCovered,
    bool Ambiguous, bool Inverted)
{
    /// <summary>The share of the error the curve must explain for the shift to be used.</summary>
    public const double LeastExplained = 0.5;

    /// <summary>The smallest and largest gain taken as the same curve.</summary>
    public const double LeastGain = 0.4, MostGain = 2.5;

    /// <summary>The shift can be used.</summary>
    public bool Good => !Ambiguous && !Inverted && Explained >= LeastExplained && Gain is >= LeastGain and <= MostGain;
}

/// <summary>
/// Finds where along the worm a curve now sits, from part of a worm turn of fresh errors, when the motor's step count no
/// longer matches the one the curve was made with: the curve's shape is kept, only its place is found. Every whole
/// degree is tried, with the offset, drift and size that fit best there by least squares, then the best is refined to a
/// tenth of a degree. Trying them all, rather than following a slope, cannot settle on a wrong place that only looks best
/// nearby.
/// </summary>
public static class PecResync
{
    /// <summary>The fewest worm turns a resync can use.</summary>
    public const double LeastTurns = 0.4;

    /// <summary>
    /// A place this far or further from the best, fitting within this share of its residual, makes the result
    /// ambiguous.
    /// </summary>
    public const double RivalDegrees = 30, RivalShare = 1.15;

    /// <summary>Finds the shift.</summary>
    /// <param name="model">The curve.</param>
    /// <param name="samples">
    /// Fresh errors; <see cref="PecSample.Cycles"/> counted in the curve's own worm turns, as its phase zero has them.
    /// </param>
    /// <exception cref="ArgumentException">Too few samples, or too little of a worm turn.</exception>
    public static PecResyncResult Find(PecModel model, IReadOnlyList<PecSample> samples)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(samples);
        if (model.Harmonics == 0) throw new ArgumentException("The curve is empty");
        var kept = samples.Where(s => double.IsFinite(s.ErrorArcseconds) && double.IsFinite(s.Cycles)
                                      && double.IsFinite(s.Seconds)).ToList();
        if (kept.Count < 20) throw new ArgumentException($"At least 20 samples are needed; there are {kept.Count}");
        var turns = kept.Max(s => s.Cycles) - kept.Min(s => s.Cycles);
        if (turns < LeastTurns)
            throw new ArgumentException($"The samples cover {turns:0.00} of a worm turn; at least {LeastTurns} is needed");

        // Time centred and scaled, so that its column is of the size of the others.
        var t0 = kept.Average(s => s.Seconds);
        var scale = Math.Max(1, kept.Max(s => Math.Abs(s.Seconds - t0)));
        var t = kept.Select(s => (s.Seconds - t0) / scale).ToArray();
        var e = kept.Select(s => s.ErrorArcseconds).ToArray();
        var drifting = Squares(t, e);

        var all = new (double Squares, double Gain)[360];
        for (var degree = 0; degree < 360; degree++) all[degree] = Fit(model, kept, t, e, degree);
        var best = Best(all, positive: true);
        var any = Best(all, positive: false);
        // Refined about the best whole degree.
        var (shift, fit) = (best, all[(int)best]);
        for (var tenth = -10; tenth <= 10; tenth++)
        {
            var at = best + tenth / 10.0;
            var tried = Fit(model, kept, t, e, at);
            if (tried.Gain > 0 && tried.Squares < fit.Squares) (shift, fit) = (at, tried);
        }
        shift = ((shift % 360) + 360) % 360;
        var explained = drifting > 0 ? Math.Max(0, 1 - fit.Squares / drifting) : 0;
        var rms = Math.Sqrt(fit.Squares / Math.Max(1, kept.Count - 4));
        var ambiguous = Enumerable.Range(0, 360).Any(d =>
            all[d].Gain > 0 && Apart(d, best) >= RivalDegrees && Local(all, d)
            && all[d].Squares <= all[(int)best].Squares * RivalShare);
        // Upside down fitting far better than any right way up: the source's sign is the other way.
        var inverted = all[(int)any].Gain < 0 && all[(int)any].Squares < fit.Squares * 0.5;
        return new PecResyncResult(shift, fit.Gain, explained, rms, turns, ambiguous, inverted);
    }

    /// <summary>The curve moved by a shift: its phase zero moved, so that it plays at its new place.</summary>
    /// <param name="model">The curve.</param>
    /// <param name="shiftDegrees">As found.</param>
    /// <param name="stepsPerCycle">Steps of a worm turn, if the curve does not hold them itself.</param>
    public static PecModel Apply(PecModel model, double shiftDegrees, double stepsPerCycle = 0)
    {
        ArgumentNullException.ThrowIfNull(model);
        var steps = model.StepsPerWormCycle > 0 ? model.StepsPerWormCycle : stepsPerCycle;
        if (!(steps > 0)) throw new ArgumentException("The worm's steps are not known");
        // The error seen at phase θ is the curve's at θ + shift: phase is counted from shift's worth of steps sooner.
        return model with
        {
            StepsPerWormCycle = steps,
            ZeroPhaseSteps = model.ZeroPhaseSteps - (long)Math.Round(shiftDegrees / 360 * steps)
        };
    }

    /// <summary>
    /// The error a whole worm turn would show with nothing correcting it, root mean square in arcseconds: the curve at
    /// the size the resync found, and what it left unexplained. Part of a turn measured by itself reads low, as most of
    /// half a wave is taken for offset and drift.
    /// </summary>
    /// <param name="model">The curve.</param>
    /// <param name="found">What the resync found.</param>
    public static double WholeTurnRms(PecModel model, PecResyncResult found)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(found);
        double curve = 0;
        for (var n = 1; n <= model.Harmonics; n++) curve += model.Amplitude(n) * model.Amplitude(n) / 2;
        return Math.Sqrt(found.Gain * found.Gain * curve + found.ResidualRmsArcseconds * found.ResidualRmsArcseconds);
    }

    // Offset, drift and size at one place, by least squares; returns the squares left and the size.
    private static (double Squares, double Gain) Fit(
        PecModel model, List<PecSample> samples, double[] t, double[] e, double degrees)
    {
        var curve = new double[samples.Count];
        for (var i = 0; i < curve.Length; i++)
            curve[i] = model.Error(WormPhaseTracker.Wrap(samples[i].Cycles + degrees / 360));
        var normal = new double[3, 3];
        var right = new double[3];
        for (var i = 0; i < curve.Length; i++)
        {
            Span<double> row = [1, t[i], curve[i]];
            for (var a = 0; a < 3; a++)
            {
                right[a] += row[a] * e[i];
                for (var b = 0; b < 3; b++) normal[a, b] += row[a] * row[b];
            }
        }
        double[] x;
        try
        {
            x = LinearSolver.Solve(normal, right);
        }
        catch (InvalidOperationException)
        {
            return (double.MaxValue, 0);
        }
        var squares = 0.0;
        for (var i = 0; i < curve.Length; i++)
        {
            var r = e[i] - x[0] - x[1] * t[i] - x[2] * curve[i];
            squares += r * r;
        }
        return (squares, x[2]);
    }

    // The squares left by offset and drift alone.
    private static double Squares(double[] t, double[] e)
    {
        var normal = new double[2, 2];
        var right = new double[2];
        for (var i = 0; i < t.Length; i++)
        {
            normal[0, 0] += 1;
            normal[0, 1] += t[i];
            normal[1, 1] += t[i] * t[i];
            right[0] += e[i];
            right[1] += t[i] * e[i];
        }
        normal[1, 0] = normal[0, 1];
        var x = LinearSolver.Solve(normal, right);
        return t.Select((ti, i) => Math.Pow(e[i] - x[0] - x[1] * ti, 2)).Sum();
    }

    private static double Best((double Squares, double Gain)[] all, bool positive)
    {
        var best = -1;
        for (var d = 0; d < all.Length; d++)
            if ((!positive || all[d].Gain > 0) && (best < 0 || all[d].Squares < all[best].Squares)) best = d;
        return Math.Max(best, 0);
    }

    private static bool Local((double Squares, double Gain)[] all, int d) =>
        all[d].Squares <= all[(d + 359) % 360].Squares && all[d].Squares <= all[(d + 1) % 360].Squares;

    private static double Apart(double a, double b)
    {
        var d = Math.Abs(a - b) % 360;
        return Math.Min(d, 360 - d);
    }
}
