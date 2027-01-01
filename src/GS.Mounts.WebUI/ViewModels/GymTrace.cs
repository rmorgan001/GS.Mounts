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
using System.Text;
using GS.Mounts.Abstractions.Ui;

namespace GS.Mounts.WebUI.ViewModels;

/// <summary>One of the two charts of a run: a line for each axis, in a box that is stretched to fit.</summary>
/// <param name="Axis1">The path of axis 1.</param>
/// <param name="Axis2">The path of axis 2.</param>
/// <param name="Bottom">What the bottom edge stands for.</param>
/// <param name="Top">What the top edge stands for.</param>
public sealed record GymTrace(string Axis1, string Axis2, double Bottom, double Top)
{
    /// <summary>The box's width.</summary>
    public const int Width = 600;

    /// <summary>The box's height.</summary>
    public const int Height = 120;

    /// <summary>The angles, counted from where the run began: the two axes then share a scale.</summary>
    public static GymTrace Angles(IReadOnlyList<GymSample> samples, GymSample first) =>
        Of(samples, s => s.Axis1Degrees - first.Axis1Degrees, s => s.Axis2Degrees - first.Axis2Degrees, 1);

    /// <summary>The speeds.</summary>
    public static GymTrace Speeds(IReadOnlyList<GymSample> samples) => Of(samples, s => s.Axis1Speed, s => s.Axis2Speed, 1);

    private static GymTrace Of(
        IReadOnlyList<GymSample> samples, Func<GymSample, double> axis1, Func<GymSample, double> axis2, double least)
    {
        if (samples.Count == 0) return new("", "", 0, least);
        var values = samples.SelectMany(s => new[] { axis1(s), axis2(s) }).ToList();
        // Whole numbers, with 0 always in sight.
        var bottom = Math.Floor(Math.Min(0, values.Min()));
        var top = Math.Max(Math.Ceiling(values.Max()), bottom + least);
        var (from, over) = (samples[0].Seconds, Math.Max(1, samples[^1].Seconds - samples[0].Seconds));
        string Path(Func<GymSample, double> value)
        {
            var path = new StringBuilder();
            foreach (var sample in samples)
            {
                path.Append(CultureInfo.InvariantCulture,
                    $"{(path.Length == 0 ? 'M' : 'L')}{(sample.Seconds - from) / over * Width:0.#} {(top - value(sample)) / (top - bottom) * Height:0.#}");
            }
            return path.ToString();
        }
        return new(Path(axis1), Path(axis2), bottom, top);
    }
}
