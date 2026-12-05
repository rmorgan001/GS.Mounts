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
using GS.Mounts.Abstractions.Link;
using GS.Mounts.Infrastructure.State;
using GS.Mounts.Infrastructure.Tests.Fakes;
using Shouldly;

namespace GS.Mounts.Infrastructure.Tests;

/// <summary>Whether two single-axis reads came close enough together to be one position.</summary>
public sealed class PairedReadTests
{
    [Theory]
    [InlineData(0, false)]
    [InlineData(40, false)]
    [InlineData(41, true)]
    public void Reads_more_than_two_round_trips_apart_are_not_one_position(int gapMs, bool apart)
    {
        var clock = new FakeClock();
        MountRequest Read() => new(1, Lane.Normal, ":j1\r"u8.ToArray(), new ResponseSpec("="u8.ToArray(), (byte)'\r'),
            RetryPolicy.None, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1), RequestKind.Poll);
        var (first, second) = (Read(), Read());
        first.SendStartTicks = clock.GetTimestamp();
        first.CompleteTicks = clock.After(TimeSpan.FromMilliseconds(20));
        second.SendStartTicks = clock.After(TimeSpan.FromMilliseconds(20 + gapMs));

        PairedRead.IsApart(first, second, clock).ShouldBe(apart);
    }
}
