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
using Shouldly;

namespace GS.Mounts.Core.Tests;

/// <summary>What there is to say as a mount's state changes (GSServer's voice announcements).</summary>
public sealed class SlotNarratorTests
{
    private readonly SlotNarrator _narrator = new();

    private static MountSnapshot At(
        bool tracking = false, SlewState slew = SlewState.None, bool parked = false, bool home = false,
        TrackingRate rate = TrackingRate.Sidereal, PierSide side = PierSide.East) => new(
        1, 0, 0, new DateTime(2026, 11, 28, 0, 0, 0, DateTimeKind.Utc), default, default, default, default, 0, side,
        tracking, rate, 0, 0, slew, parked, home, false, false, LinkState.Connected, null);

    private MountAnnouncement[] After(params MountSnapshot[] states)
    {
        MountAnnouncement[] said = [];
        foreach (var state in states) said = [.. _narrator.Next(state)];
        return said;
    }

    [Fact]
    public void The_first_look_says_nothing() => After(At(tracking: true, parked: true)).ShouldBeEmpty();

    [Fact]
    public void Nothing_new_says_nothing() => After(At(tracking: true), At(tracking: true)).ShouldBeEmpty();

    [Fact]
    public void Tracking_on_and_off()
    {
        After(At(), At(tracking: true)).ShouldBe([MountAnnouncement.TrackingOn]);
        After(At()).ShouldBe([MountAnnouncement.TrackingOff]);
    }

    [Theory]
    [InlineData(TrackingRate.Lunar, MountAnnouncement.Lunar)]
    [InlineData(TrackingRate.Solar, MountAnnouncement.Solar)]
    [InlineData(TrackingRate.King, MountAnnouncement.King)]
    public void A_new_rate_is_named(TrackingRate rate, MountAnnouncement said) =>
        After(At(tracking: true), At(tracking: true, rate: rate)).ShouldBe([said]);

    [Theory]
    [InlineData(SlewState.RaDec, MountAnnouncement.SlewCoordinates)]
    [InlineData(SlewState.AltAz, MountAnnouncement.SlewCoordinates)]
    [InlineData(SlewState.Park, MountAnnouncement.SlewPark)]
    [InlineData(SlewState.Home, MountAnnouncement.SlewHome)]
    public void A_slew_says_where_it_is_going(SlewState slew, MountAnnouncement said) =>
        After(At(), At(slew: slew)).ShouldBe([said]);

    [Fact]
    public void A_finished_slew_is_complete_after_its_settling()
    {
        After(At(), At(slew: SlewState.RaDec), At(slew: SlewState.Settling)).ShouldBeEmpty();

        After(At()).ShouldBe([MountAnnouncement.SlewComplete]);
    }

    // Tracking goes off and on inside a slew; that is not news.
    [Fact]
    public void Tracking_changes_during_a_slew_are_not_said()
    {
        After(At(tracking: true), At(slew: SlewState.RaDec)).ShouldBe([MountAnnouncement.SlewCoordinates]);

        After(At(tracking: true)).ShouldBe([MountAnnouncement.SlewComplete]);
    }

    [Fact]
    public void An_interrupted_slew_is_not_called_complete()
    {
        After(At(), At(slew: SlewState.RaDec));
        _narrator.Interrupted();

        After(At()).ShouldBeEmpty();
    }

    // A held button, or a command to move an axis, takes the slew over.
    [Fact]
    public void A_slew_taken_over_by_moving_an_axis_is_not_called_complete() =>
        After(At(), At(slew: SlewState.RaDec), At(slew: SlewState.MoveAxis), At()).ShouldBeEmpty();

    [Fact]
    public void Parking_ends_in_Parked_and_unparking_is_said()
    {
        After(At(), At(slew: SlewState.Park), At(parked: true)).ShouldBe([MountAnnouncement.Parked]);

        After(At()).ShouldBe([MountAnnouncement.Unparked]);
    }

    [Fact]
    public void Arriving_home_is_said() =>
        After(At(), At(slew: SlewState.Home), At(home: true)).ShouldBe([MountAnnouncement.Home]);

    // A held direction button is the user's own doing.
    [Fact]
    public void Moving_an_axis_says_nothing() =>
        After(At(), At(slew: SlewState.MoveAxis), At()).ShouldBeEmpty();

    [Fact]
    public void A_change_of_pier_side_is_said()
    {
        After(At(side: PierSide.East), At(side: PierSide.West)).ShouldBe([MountAnnouncement.PierWest]);
        After(At(side: PierSide.Unknown)).ShouldBeEmpty();
    }

    // After a gap, such as a disconnection, what is found is not a change.
    [Fact]
    public void A_mount_looked_at_again_after_a_gap_starts_afresh()
    {
        After(At(tracking: true));
        _narrator.Forget();

        After(At()).ShouldBeEmpty();
    }
}
