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
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Gym;

namespace GS.Mounts.WebUI.ViewModels;

/// <summary>
/// Plays the moves of a workout for the 3D model, while the mount stands still. They are the planner's, so what is shown
/// is what a run would do. It goes at an even speed, and a long workout is shortened.
/// </summary>
public sealed class GymPreview
{
    /// <summary>The longest it lasts.</summary>
    public static readonly TimeSpan Longest = TimeSpan.FromMinutes(1);

    private readonly TimeProvider _time;
    private readonly long _began;
    private readonly List<(AxisPosition At, double Turned)> _path;

    /// <param name="plans">One loop of the workout. A test that cannot run is left out.</param>
    /// <param name="from">Where the mount stands.</param>
    /// <param name="time">The time.</param>
    public GymPreview(IReadOnlyList<GymPlan> plans, AxisPosition from, TimeProvider time)
    {
        (_time, _began, From) = (time, time.GetTimestamp(), from);
        _path = [(from, 0)];
        foreach (var move in plans.Where(p => p.CannotRun is null).SelectMany(p => p.Moves))
        {
            var (at, turned) = _path[^1];
            var turn = Turn(at, move.To);
            if (turn > 0) _path.Add((move.To, turned + turn));
        }
        var expected = plans.Where(p => p.CannotRun is null)
            .Aggregate(TimeSpan.Zero, (sum, plan) => sum + plan.Expected);
        Takes = _path.Count == 1 ? TimeSpan.Zero : expected < Longest ? expected : Longest;
    }

    /// <summary>Where the mount stood as it began.</summary>
    public AxisPosition From { get; }

    /// <summary>How long it lasts. Nought if nothing would move.</summary>
    public TimeSpan Takes { get; }

    /// <summary>It has come to its end.</summary>
    public bool Over => _time.GetElapsedTime(_began) >= Takes;

    /// <summary>Where the model stands now.</summary>
    public AxisPosition At()
    {
        var (end, whole) = _path[^1];
        if (Over) return end;
        var turned = whole * (_time.GetElapsedTime(_began) / Takes);
        var next = _path.FindIndex(p => p.Turned > turned);
        if (next < 0) return end;
        var ((a, before), (b, after)) = (_path[next - 1], _path[next]);
        var share = (turned - before) / (after - before);
        return new AxisPosition(a.Axis1Degrees + share * (b.Axis1Degrees - a.Axis1Degrees),
            a.Axis2Degrees + share * (b.Axis2Degrees - a.Axis2Degrees));
    }

    /// <summary>How far the axis that turns the most turns.</summary>
    internal static double Turn(AxisPosition from, AxisPosition to) => Math.Max(
        Math.Abs(to.Axis1Degrees - from.Axis1Degrees), Math.Abs(to.Axis2Degrees - from.Axis2Degrees));
}
