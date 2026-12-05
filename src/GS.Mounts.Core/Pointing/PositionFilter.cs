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

namespace GS.Mounts.Core.Pointing;

/// <summary>What a position read is worth.</summary>
public enum PositionVerdict
{
    /// <summary>The mount can have got there.</summary>
    Accepted,

    /// <summary>Further than the mount can have moved: not to be acted on.</summary>
    Rejected,

    /// <summary>A jump that enough reads agree on, and so the position from now on.</summary>
    ConfirmedJump,

    /// <summary>The first read since a reset, with nothing yet to bear it out.</summary>
    Unconfirmed
}

/// <summary>
/// Holds each position read against the last good one and what the mount was asked to do since. Not safe for use
/// from several threads at once.
/// </summary>
public sealed class PositionFilter
{
    private const int AgreeingReads = 3;
    // How long a mount found to be moving without being asked is given the benefit of the doubt.
    private static readonly TimeSpan Following = TimeSpan.FromSeconds(2);

    private (AxisPosition At, TimeSpan Time)? _good;
    private (AxisPosition At, TimeSpan Time)? _doubted;
    private int _agreeing;
    private TimeSpan _followingUntil = TimeSpan.MinValue;

    /// <summary>
    /// How far, in degrees, an axis may be found beyond where its rate could have taken it before the read is
    /// rejected. It covers the rounding of the sample time and the mount's own unevenness.
    /// </summary>
    public double AllowanceDegrees { get; set; } = 0.5;

    /// <summary>Forgets the position, after the counters have been redefined.</summary>
    public void Reset()
    {
        _good = _doubted = null;
        _agreeing = 0;
        _followingUntil = TimeSpan.MinValue;
    }

    /// <summary>Judges a read.</summary>
    /// <param name="read">Mount angles.</param>
    /// <param name="time">When the mount measured them, from any fixed origin.</param>
    /// <param name="expected1">The most axis 1 is asked to turn at now, in degrees a second.</param>
    /// <param name="expected2">The same for axis 2.</param>
    /// <param name="fastest">The most either axis can turn at, however it is driven.</param>
    public PositionVerdict Check(AxisPosition read, TimeSpan time, double expected1, double expected2, double fastest)
    {
        if (_good is not { } good)
        {
            if (_doubted is { } first && Within(first, read, time, fastest, fastest))
            {
                Take(read, time);
                return PositionVerdict.Accepted;
            }
            _doubted = (read, time);
            return PositionVerdict.Unconfirmed;
        }
        if (time <= _followingUntil) expected1 = expected2 = fastest;
        if (Within(good, read, time, expected1, expected2))
        {
            Take(read, time);
            return PositionVerdict.Accepted;
        }
        _agreeing = _doubted is { } last && Within(last, read, time, fastest, fastest) ? _agreeing + 1 : 1;
        _doubted = (read, time);
        if (_agreeing < AgreeingReads) return PositionVerdict.Rejected;
        Take(read, time);
        _followingUntil = time + Following;
        return PositionVerdict.ConfirmedJump;
    }

    private void Take(AxisPosition read, TimeSpan time)
    {
        _good = (read, time);
        _doubted = null;
        _agreeing = 0;
    }

    private bool Within((AxisPosition At, TimeSpan Time) from, AxisPosition read, TimeSpan time,
        double rate1, double rate2)
    {
        var seconds = Math.Abs((time - from.Time).TotalSeconds);
        return Math.Abs(read.Axis1Degrees - from.At.Axis1Degrees) <= Math.Abs(rate1) * seconds + AllowanceDegrees
               && Math.Abs(read.Axis2Degrees - from.At.Axis2Degrees) <= Math.Abs(rate2) * seconds + AllowanceDegrees;
    }
}
