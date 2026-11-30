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
namespace GS.Mounts.Core.Pointing;

/// <summary>A value outside its range, which the log writes with the range.</summary>
public sealed class RangeException(string name, double value, double minimum, double maximum)
    : ArgumentOutOfRangeException(name, value, $"{name} must be {minimum} to {maximum}")
{
    /// <summary>The value refused.</summary>
    public double Value { get; } = value;

    /// <summary>The least allowed.</summary>
    public double Minimum { get; } = minimum;

    /// <summary>The most allowed.</summary>
    public double Maximum { get; } = maximum;
}
