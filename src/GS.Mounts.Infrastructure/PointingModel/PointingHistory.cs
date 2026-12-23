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
using GS.Mounts.PointingModel.Mathematics;
using GS.Mounts.PointingModel.Models;

namespace GS.Mounts.Infrastructure.PointingModel;

/// <summary>One frame of the model for the history and compare views: the fit of its included measurements.</summary>
/// <param name="FrameId">The frame.</param>
/// <param name="Number">1 for the oldest.</param>
/// <param name="Current">The frame the mount is in now.</param>
/// <param name="First">When its first measurement was taken.</param>
/// <param name="Last">When its last was.</param>
/// <param name="Included">Measurements in the fit.</param>
/// <param name="Fit">Its fit, or null with nothing included.</param>
public sealed record FrameSummary(Guid FrameId, int Number, bool Current, DateTimeOffset First, DateTimeOffset Last, int Included, PointingFitResult? Fit)
{
    /// <summary>Every measurement of the frame, in the fit or not.</summary>
    public int Syncs { get; init; }

    /// <summary>The series rated on its own, or null with no syncs in use.</summary>
    public ModelScore? Score { get; init; }

    /// <summary>On the current series: the number of the one it can be undone into, or null when it cannot.</summary>
    public int? UndoTo { get; init; }

    /// <summary>The syncs that undoing it moves into that series.</summary>
    public int UndoSyncs { get; init; }

    /// <summary>The series can be copied forward into a new one.</summary>
    public bool CanCopy { get; init; }

    /// <summary>The series began before the last reset of the model or change of tube assembly.</summary>
    public bool BeforeReset { get; init; }
}

/// <summary>The six terms after the first <paramref name="Count"/> measurements of the current frame.</summary>
/// <param name="Count">How many measurements, in the order taken.</param>
/// <param name="Terms">The six term values, arcseconds.</param>
/// <param name="Errors">Their standard errors, arcseconds (not finite when the data cannot give one).</param>
public sealed record TermStep(int Count, double[] Terms, double[] Errors);

/// <summary>The history and compare views of the pointing model (spec section 12.2): refits of what is already recorded; nothing is stored.</summary>
public static class PointingHistory
{
    /// <summary>The most steps drawn for the term history.</summary>
    public const int MaxSteps = 40;

    /// <summary>When a series began: its own first sync, as syncs copied into it keep the time they were taken.</summary>
    public static DateTimeOffset Began(IEnumerable<MeasurementRecord> series)
    {
        var all = series.ToList();
        var own = all.Where(r => r.CopiedFrom is null).ToList();
        return (own.Count > 0 ? own : all).Min(r => r.Utc);
    }

    /// <summary>Each frame of the model with the fit of its included measurements, oldest first.</summary>
    /// <param name="records">Every measurement of the model.</param>
    /// <param name="current">The frame the mount is in.</param>
    /// <param name="currentStarted">When it started: its first date until it has a measurement.</param>
    /// <param name="settings">How to fit.</param>
    /// <param name="measure">A record as the fitter takes it.</param>
    /// <param name="currentSettings">How to fit the frame the mount is in, which has what is carried forward as its priors.</param>
    public static IReadOnlyList<FrameSummary> Frames(
        IEnumerable<MeasurementRecord> records, Guid current, DateTimeOffset currentStarted, PointingFitSettings settings,
        Func<MeasurementRecord, PointingMeasurement> measure, PointingFitSettings? currentSettings = null)
    {
        var frames = records.Where(r => r.Inclusion != Inclusion.Superseded).GroupBy(r => r.FrameId)
            .Select(g => (Id: g.Key, First: Began(g), Last: g.Max(r => r.Utc), Used: g.Where(r => r.Inclusion == Inclusion.Included).ToList(), All: g.Count()))
            .ToList();
        if (frames.All(f => f.Id != current)) frames.Add((current, currentStarted, currentStarted, [], 0));
        frames = [.. frames.OrderBy(f => f.First)];
        return [.. frames.Select((f, i) => new FrameSummary(
            f.Id, i + 1, f.Id == current, f.First, f.Last, f.Used.Count,
            f.Used.Count == 0 ? null : PointingFitter.Fit([.. f.Used.OrderBy(r => r.Utc).Select(measure)], f.Id == current ? currentSettings ?? settings : settings))
        {
            Syncs = f.All,
        })];
    }

    /// <summary>
    /// The terms as the measurements came in: a fit of the first k measurements for k from the least that gives a fitted model up to all of
    /// them, thinned to at most <see cref="MaxSteps"/>. Each uses the same fit but not leave-one-out, which only judges which terms to trust.
    /// </summary>
    /// <param name="inOrder">The included measurements of the frame in the order taken.</param>
    /// <param name="settings">How to fit.</param>
    public static IReadOnlyList<TermStep> Steps(IReadOnlyList<PointingMeasurement> inOrder, PointingFitSettings settings)
    {
        var quick = settings with { LeaveOneOut = false };
        var steps = new List<TermStep>();
        var stride = Math.Max(1, (int)Math.Ceiling(inOrder.Count / (double)MaxSteps));
        foreach (var k in Enumerable.Range(1, inOrder.Count).Where(k => k == inOrder.Count || k % stride == 0))
        {
            var fit = PointingFitter.Fit([.. inOrder.Take(k)], quick);
            if (fit.Status == FitStatus.Fitted) steps.Add(new TermStep(k, fit.Terms, fit.StandardErrors));
        }

        return steps;
    }
}
