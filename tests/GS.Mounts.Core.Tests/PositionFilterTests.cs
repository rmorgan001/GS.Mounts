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
using GS.Mounts.Core.Pointing;
using Shouldly;

namespace GS.Mounts.Core.Tests;

/// <summary>Whether a position read can be one of a mount that has moved only as far as it could.</summary>
public sealed class PositionFilterTests
{
    private const double Tracking = 0.0042; // degrees a second
    private const double Fastest = 10;

    private readonly PositionFilter _filter = new();

    private PositionVerdict Check(double axis1, double seconds, double expected = Tracking, double axis2 = 0) =>
        _filter.Check(new AxisPosition(axis1, axis2), TimeSpan.FromSeconds(seconds), expected, expected, Fastest);

    private void Baseline()
    {
        Check(10, 0);
        Check(10, 0.01);
    }

    [Fact]
    public void The_first_read_waits_for_a_second_that_agrees_with_it()
    {
        Check(10, 0).ShouldBe(PositionVerdict.Unconfirmed);
        Check(10, 0.01).ShouldBe(PositionVerdict.Accepted);
    }

    [Fact]
    public void A_second_read_that_disagrees_is_the_new_first()
    {
        Check(100, 0).ShouldBe(PositionVerdict.Unconfirmed);
        Check(10, 0.01).ShouldBe(PositionVerdict.Unconfirmed);
        Check(10, 0.02).ShouldBe(PositionVerdict.Accepted);
    }

    [Theory]
    [InlineData(12, 0)]
    [InlineData(10, 2)]
    public void A_jump_the_mount_cannot_have_made_is_rejected_on_either_axis(double axis1, double axis2)
    {
        Baseline();

        Check(axis1, 0.2, axis2: axis2).ShouldBe(PositionVerdict.Rejected);
        Check(10.001, 0.4).ShouldBe(PositionVerdict.Accepted);
    }

    [Fact]
    public void Movement_at_the_rate_asked_for_is_accepted()
    {
        Baseline();

        Check(13, 1.01, expected: 3).ShouldBe(PositionVerdict.Accepted);
    }

    [Fact]
    public void Three_rejected_reads_that_agree_become_the_position()
    {
        Baseline();

        Check(50, 0.2).ShouldBe(PositionVerdict.Rejected);
        Check(50.001, 0.4).ShouldBe(PositionVerdict.Rejected);
        Check(50.002, 0.6).ShouldBe(PositionVerdict.ConfirmedJump);
        Check(50.003, 0.8).ShouldBe(PositionVerdict.Accepted);
    }

    [Fact]
    public void Rejected_reads_that_do_not_agree_never_become_the_position()
    {
        Baseline();

        for (var i = 1; i < 10; i++) Check(i % 2 == 0 ? 50 : 120, 0.2 * i).ShouldBe(PositionVerdict.Rejected);
    }

    // A hand controller moves the mount without being asked here.
    [Fact]
    public void A_mount_found_to_be_moving_by_itself_is_followed_for_a_while_after_the_jump()
    {
        Baseline();
        Check(11, 0.2).ShouldBe(PositionVerdict.Rejected);
        Check(11.7, 0.4).ShouldBe(PositionVerdict.Rejected);
        Check(12.4, 0.6).ShouldBe(PositionVerdict.ConfirmedJump);

        Check(13.1, 0.8).ShouldBe(PositionVerdict.Accepted);
        Check(13.8, 1.0).ShouldBe(PositionVerdict.Accepted);
        Check(30, 5).ShouldBe(PositionVerdict.Rejected);
    }

    [Theory]
    [InlineData(5, PositionVerdict.Accepted)]
    [InlineData(0.1, PositionVerdict.Rejected)]
    public void The_allowance_says_how_far_beyond_its_rate_an_axis_may_be_found(double degrees, PositionVerdict verdict)
    {
        Baseline();
        _filter.AllowanceDegrees = degrees;

        Check(10.3 + (degrees > 1 ? 3 : 0), 0.2).ShouldBe(verdict);
    }

    [Fact]
    public void The_usual_allowance_is_half_a_degree() => new PositionFilter().AllowanceDegrees.ShouldBe(0.5);

    [Fact]
    public void After_a_reset_the_position_is_found_afresh()
    {
        Baseline();
        _filter.Reset();

        Check(80, 1).ShouldBe(PositionVerdict.Unconfirmed);
        Check(80, 1.01).ShouldBe(PositionVerdict.Accepted);
    }
}
