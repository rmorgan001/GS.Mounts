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
namespace GS.Mounts.Core.Gym;

/// <summary>How fast an axis turned, from where it was seen and when.</summary>
/// <param name="Mean">Its mean speed, in degrees a second; below 0 the other way.</param>
/// <param name="Uneven">How far its speed went from that over any ten seconds, as a part of it. 0 for a short move.</param>
public sealed record GymSpeedOf(double Mean, double Uneven)
{
    // Fewer say too little, and in a longer gap anything could have happened.
    private const int Least = 5;
    private const double Gap = 1;

    // A third of the tightest pass mark: a speed that is not known better than that must not fail a mount.
    private const double Sure = 0.01;

    // So long that a reading which came a little late does not count as a change of speed.
    private const double Window = 10;

    /// <summary>
    /// The speed over some readings, or null if they do not tell it well enough: too few, with a gap, or too uneven. A
    /// busy computer causes all three.
    /// </summary>
    /// <param name="readings">When it was where: seconds and degrees, oldest first.</param>
    public static GymSpeedOf? From(IReadOnlyList<(double Seconds, double Degrees)> readings)
    {
        if (readings.Count < Least) return null;
        for (var i = 1; i < readings.Count; i++)
        {
            if (readings[i].Seconds - readings[i - 1].Seconds > Gap) return null;
        }
        if (Line(readings) is not { } line || line.Error > Sure * Math.Abs(line.Slope)) return null;
        var uneven = 0.0;
        var windows = 0;
        for (var first = 0; first < readings.Count;)
        {
            var last = first;
            while (last < readings.Count && readings[last].Seconds - readings[first].Seconds < Window) last++;
            if (last >= readings.Count) break;
            if (Line([.. readings.Skip(first).Take(last - first + 1)]) is { } part)
                uneven = Math.Max(uneven, Math.Abs(part.Slope / line.Slope - 1));
            (first, windows) = (last, windows + 1);
        }
        return new(line.Slope, windows > 1 ? uneven : 0);
    }

    // The straight line that lies nearest to all of them, and how far its slope may be out.
    private static (double Slope, double Error)? Line(IReadOnlyList<(double Seconds, double Degrees)> at)
    {
        if (at.Count < 3) return null;
        var (time, place) = (at.Average(a => a.Seconds), at.Average(a => a.Degrees));
        var spread = at.Sum(a => (a.Seconds - time) * (a.Seconds - time));
        if (spread <= 0) return null;
        var slope = at.Sum(a => (a.Seconds - time) * (a.Degrees - place)) / spread;
        var off = at.Sum(a => Math.Pow(a.Degrees - place - slope * (a.Seconds - time), 2));
        return slope == 0 ? null : (slope, Math.Sqrt(off / (at.Count - 2) / spread));
    }
}
