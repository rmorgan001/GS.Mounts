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
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Pointing;
using Shouldly;

namespace GS.Mounts.Drivers.Tests;

/// <summary>What the layer offers a run of the Gym tab: a hold, a count of stops and a move of both axes.</summary>
public sealed class PointingLayerGymTests
{
    private const string Words = "Gym is using this mount";
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);

    // ---- The count of stops ------------------------------------------------------------------------------

    public static TheoryData<string> Stops =>
        ["EmergencyStop", "AbortSlew", "BeginAbortSlew", "StopAxis", "MoveAxis 0", "Tracking off"];

    private static void Stop(PointingLayer layer, string how)
    {
        switch (how)
        {
            case "EmergencyStop": layer.EmergencyStop(); break;
            case "AbortSlew": layer.AbortSlew(); break;
            case "BeginAbortSlew": layer.BeginAbortSlew().WaitAsync(Limit).GetAwaiter().GetResult(); break;
            case "StopAxis": layer.StopAxis(Axis.Axis1, instant: false); break;
            case "MoveAxis 0": layer.MoveAxis(Axis.Axis1, 0); break;
            case "Tracking off": layer.Tracking = false; break;
            default: throw new ArgumentOutOfRangeException(nameof(how), how, null);
        }
    }

    [Theory]
    [InlineData("EmergencyStop")]
    [InlineData("AbortSlew")]
    [InlineData("BeginAbortSlew")]
    [InlineData("StopAxis")]
    public void Every_kind_of_stop_is_counted(string how)
    {
        using var h = new LayerHarness();
        h.Layer.MoveAxis(Axis.Axis1, 0.5);
        var before = h.Layer.StopCount;

        Stop(h.Layer, how);

        h.Layer.StopCount.ShouldBeGreaterThan(before);
    }

    [Fact]
    public void A_fault_is_counted_as_a_stop()
    {
        using var h = new LayerHarness();
        var before = h.Layer.StopCount;

        h.Layer.ReportFault("The link was lost");

        h.Layer.StopCount.ShouldBeGreaterThan(before);
    }

    [Fact]
    public void A_limit_passed_while_moving_at_a_rate_is_counted_as_a_stop()
    {
        using var h = new LayerHarness();
        h.Layer.MoveAxis(Axis.Axis1, 3);
        var before = h.Layer.StopCount;

        h.ElapseUntilStoppedByALimit(120, 1);

        h.Layer.StopCount.ShouldBeGreaterThan(before);
    }

    // A run takes any change of the count to be somebody's stop, so its own moves must leave it alone.
    [Fact]
    public async Task A_move_that_ends_by_itself_is_not_counted()
    {
        using var h = new LayerHarness();
        var before = h.Layer.StopCount;

        await h.Layer.MoveAxesTo(new AxisPosition(92.5, 88)).WaitAsync(Limit);
        await h.Layer.MoveAxisTo(Axis.Axis1, 90).WaitAsync(Limit);

        h.Layer.StopCount.ShouldBe(before);
    }

    // ---- Changed options ---------------------------------------------------------------------------------

    [Fact]
    public async Task Options_changed_during_a_move_are_pending_until_it_has_ended()
    {
        using var h = new LayerHarness();
        h.Layer.OptionsPending.ShouldBeFalse();
        h.Run.Reset();
        var move = h.Layer.MoveAxisTo(Axis.Axis1, 95);

        h.Layer.Reconfigure(h.Options with { SyncLimitDegrees = 7 });

        h.Layer.OptionsPending.ShouldBeTrue();
        h.Run.Set();
        await move.WaitAsync(Limit);
        h.WaitWhileSlewing();
        h.Layer.Update();
        h.Layer.OptionsPending.ShouldBeFalse();
    }

    // ---- Both axes ---------------------------------------------------------------------------------------

    [Theory]
    [InlineData(AlignmentMode.GermanPolar)]
    [InlineData(AlignmentMode.Polar)]
    [InlineData(AlignmentMode.AltAz)]
    public async Task Both_axes_go_to_their_angles_and_the_mount_is_neither_parked_nor_tracking(AlignmentMode mode)
    {
        using var h = new LayerHarness(mode);
        var home = h.Options.HomePosition;
        h.Layer.Tracking = true;

        await h.Layer.MoveAxesTo(new AxisPosition(home.Axis1Degrees + 10, home.Axis2Degrees - 5)).WaitAsync(Limit);

        h.Position().Axis1Degrees.ShouldBe(home.Axis1Degrees + 10, 0.01);
        h.Position().Axis2Degrees.ShouldBe(home.Axis2Degrees - 5, 0.01);
        h.Layer.LastError.ShouldBeNull();
        h.Layer.AtPark.ShouldBeFalse();
        h.Layer.Tracking.ShouldBeFalse();
    }

    // The angles of each axis in turn, and a limit of both together: a German mount west of its hour angle limit.
    [Theory]
    [InlineData(AlignmentMode.Polar, 150, 0)]
    [InlineData(AlignmentMode.Polar, 0, 150)]
    [InlineData(AlignmentMode.GermanPolar, 90 + 181, 90)]
    [InlineData(AlignmentMode.GermanPolar, 90, 90 - 181)]
    [InlineData(AlignmentMode.GermanPolar, 205, 60)]
    [InlineData(AlignmentMode.GermanPolar, double.NaN, 90)]
    [InlineData(AlignmentMode.GermanPolar, 90, double.PositiveInfinity)]
    public void Both_axes_are_refused_a_place_past_a_limit_and_nothing_is_sent(
        AlignmentMode mode, double axis1, double axis2)
    {
        using var h = new LayerHarness(mode);
        var before = h.Link.Sent.Count;

        Should.Throw<Exception>(() => { _ = h.Layer.MoveAxesTo(new AxisPosition(axis1, axis2)); });

        h.Layer.Slewing.ShouldBeFalse();
        h.Link.Sent.Skip(before).ShouldAllBe(c => !Moves(c));
    }

    private static bool Moves(string command) =>
        new[] { "gototarget|", "setdegrees|", "tracking|" }.Any(w => command.StartsWith(w, StringComparison.Ordinal));

    // ---- The hold ----------------------------------------------------------------------------------------

    // Every way into the layer that moves the mount, tells it where it is, or parks it.
    private static readonly Dictionary<string, Action<LayerHarness>> Commands = new()
    {
        ["SlewToCoordinates"] = h => h.Layer.SlewToCoordinates(h.At(1, 20)),
        ["SlewToCoordinatesAsync"] = h => _ = h.Layer.SlewToCoordinatesAsync(h.At(1, 20)),
        ["SlewToCoordinatesAsync, a side"] = h => _ = h.Layer.SlewToCoordinatesAsync(h.At(1, 20), GotoSide.KeepCurrent),
        ["SlewToTarget"] = h => h.Layer.SlewToTarget(),
        ["SlewToTargetAsync"] = h => _ = h.Layer.SlewToTargetAsync(),
        ["SlewToAltAz"] = h => h.Layer.SlewToAltAz(new HorizontalCoordinates(180, 60)),
        ["SlewToAltAzAsync"] = h => _ = h.Layer.SlewToAltAzAsync(new HorizontalCoordinates(180, 60)),
        ["SideOfPier"] = h => h.Layer.SideOfPier = PierSide.East,
        ["MoveAxis"] = h => h.Layer.MoveAxis(Axis.Axis1, 0.5),
        ["MoveAxisTo"] = h => _ = h.Layer.MoveAxisTo(Axis.Axis1, 95),
        ["MoveAxesTo"] = h => _ = h.Layer.MoveAxesTo(new AxisPosition(95, 85)),
        ["PulseAxis"] = h => h.Layer.PulseAxis(Axis.Axis1, 0.1, 500),
        ["PulseGuide"] = h => h.Layer.PulseGuide(GuideDirection.North, 500),
        ["Park"] = h => _ = h.Layer.Park(),
        ["ParkAt"] = h => _ = h.Layer.ParkAt(new AxisPosition(90, 60), "Safe"),
        ["Unpark"] = h => h.Layer.Unpark(),
        ["SetPark"] = h => h.Layer.SetPark(),
        ["FindHome"] = h => _ = h.Layer.FindHome(),
        ["RotateRaToHome"] = h => _ = h.Layer.RotateRaToHome(),
        ["AutoHome"] = h => _ = h.Layer.AutoHome(),
        ["ReSyncToHome"] = h => h.Layer.ReSyncToHome(),
        ["ReSyncToPark"] = h => h.Layer.ReSyncToPark(null),
        ["SyncToCoordinates"] = h => h.Layer.SyncToCoordinates(h.At(1, 20)),
        ["SyncToTarget"] = h => h.Layer.SyncToTarget(),
        ["SyncToAltAz"] = h => h.Layer.SyncToAltAz(new HorizontalCoordinates(180, 60)),
        ["SetUpMeridianTest"] = h => h.Layer.SetUpMeridianTest(parkWest: true, 20, null),
        ["Tracking on"] = h => h.Layer.Tracking = true,
        ["RightAscensionRate"] = h => h.Layer.RightAscensionRate = 0.1,
        ["DeclinationRate"] = h => h.Layer.DeclinationRate = 1,
        ["TrackingRate"] = h => h.Layer.TrackingRate = TrackingRate.Lunar,
        ["GuideRateRightAscension"] = h => h.Layer.GuideRateRightAscension = 0.001,
        ["GuideRateDeclination"] = h => h.Layer.GuideRateDeclination = 0.001
    };

    public static TheoryData<string> Movers => [.. Commands.Keys];

    [Theory]
    [MemberData(nameof(Movers))]
    public void While_held_nobody_else_can_move_or_sync(string command)
    {
        using var h = new LayerHarness();
        var told = new List<string>();
        h.Layer.ParkingAtNamed += (_, name) => told.Add(name);
        using var held = h.Layer.HoldFor(Caller.Gym, Words);
        var before = h.Link.Sent.Count;
        (TrackingRate, double, double) Rates() =>
            (h.Layer.TrackingRate, h.Layer.GuideRateRightAscension, h.Layer.GuideRateDeclination);
        var rates = Rates();
        using var page = Caller.Named(Caller.Page);

        Should.Throw<InvalidOperationException>(() => Commands[command](h)).Message.ShouldBe(Words);

        h.Layer.Slewing.ShouldBeFalse();
        h.Layer.Tracking.ShouldBeFalse();
        h.Layer.Fault.ShouldBeNull();
        told.ShouldBeEmpty();
        Rates().ShouldBe(rates);
        h.Link.Sent.Skip(before).ShouldAllBe(c => !Moves(c));
    }

    // The server's own calls have no name, and are not the holder's.
    [Fact]
    public void A_caller_with_no_name_is_refused_too()
    {
        using var h = new LayerHarness();
        using var held = h.Layer.HoldFor(Caller.Gym, Words);

        Should.Throw<InvalidOperationException>(() => { _ = h.Layer.Park(); }).Message.ShouldBe(Words);
    }

    [Theory]
    [MemberData(nameof(Stops))]
    public void While_held_every_stop_still_works(string how)
    {
        using var h = new LayerHarness();
        using var held = h.Layer.HoldFor(Caller.Gym, Words);
        using (Caller.Named(Caller.Gym))
        {
            if (how == "Tracking off") h.Layer.Tracking = true;
            else h.Layer.MoveAxis(Axis.Axis1, 0.5);
        }
        using var page = Caller.Named(Caller.Page);

        Stop(h.Layer, how);

        h.Layer.Slewing.ShouldBeFalse();
        h.Layer.Tracking.ShouldBeFalse();
        h.Clock.Advance(5);
        var stopped = h.Position();
        h.Elapse(30);
        h.Position().ShouldBe(stopped);
    }

    [Fact]
    public void An_axis_that_another_sets_to_rest_while_held_is_counted_as_a_stop()
    {
        using var h = new LayerHarness();
        using var held = h.Layer.HoldFor(Caller.Gym, Words);
        var before = h.Layer.StopCount;
        using (Caller.Named(Caller.Gym))
        {
            h.Layer.MoveAxis(Axis.Axis1, 0.5);
            h.Layer.MoveAxis(Axis.Axis1, 0);
            h.Layer.MoveAxis(Axis.Axis1, 0.5);
        }
        using var page = Caller.Named(Caller.Page);
        // The holder's own is none, nor is that of an axis at rest.
        h.Layer.MoveAxis(Axis.Axis2, 0);
        h.Layer.StopCount.ShouldBe(before);

        h.Layer.MoveAxis(Axis.Axis1, 0);

        h.Layer.StopCount.ShouldBe(before + 1);
    }

    [Fact]
    public void The_holder_can_set_the_rates()
    {
        using var h = new LayerHarness();
        using var held = h.Layer.HoldFor(Caller.Gym, Words);
        using var gym = Caller.Named(Caller.Gym);

        h.Layer.TrackingRate = TrackingRate.Lunar;
        h.Layer.GuideRateDeclination = 0.001;

        h.Layer.TrackingRate.ShouldBe(TrackingRate.Lunar);
        h.Layer.GuideRateDeclination.ShouldBe(0.001);
    }

    [Fact]
    public async Task The_holder_can_move_and_others_can_again_afterwards()
    {
        using var h = new LayerHarness();
        var held = h.Layer.HoldFor(Caller.Gym, Words);

        Task move;
        using (Caller.Named(Caller.Gym)) move = h.Layer.MoveAxesTo(new AxisPosition(95, 85));
        await move.WaitAsync(Limit);
        h.WaitWhileSlewing();
        h.Position().Axis1Degrees.ShouldBe(95, 0.01);

        held.Dispose();
        h.Layer.MoveAxis(Axis.Axis1, 0.5);
        h.Layer.MoveRate(Axis.Axis1).ShouldBe(0.5);
    }

    [Fact]
    public void A_hold_let_go_of_twice_does_not_end_the_next_one()
    {
        using var h = new LayerHarness();
        var first = h.Layer.HoldFor(Caller.Gym, Words);
        first.Dispose();
        using var second = h.Layer.HoldFor(Caller.Drift, "Drift alignment is using this mount");

        first.Dispose();

        Should.Throw<InvalidOperationException>(() => h.Layer.MoveAxis(Axis.Axis1, 0.5))
            .Message.ShouldBe("Drift alignment is using this mount");
    }

    [Fact]
    public async Task A_mount_that_is_moving_parked_or_held_cannot_be_held()
    {
        using var h = new LayerHarness();
        h.Layer.MoveAxis(Axis.Axis1, 0.5);
        Should.Throw<InvalidOperationException>(() => h.Layer.HoldFor(Caller.Gym, Words));
        h.Layer.MoveAxis(Axis.Axis1, 0);

        using (h.Layer.HoldFor(Caller.Gym, Words))
        {
            using var gym = Caller.Named(Caller.Gym);
            Should.Throw<InvalidOperationException>(() => h.Layer.HoldFor(Caller.Gym, Words)).Message.ShouldBe(Words);
        }

        await h.Layer.Park().WaitAsync(Limit);
        Should.Throw<MountParkedException>(() => h.Layer.HoldFor(Caller.Gym, Words));
    }

    // The limit has stopped the mount. Where it goes next is the holder's to say.
    [Fact]
    public void A_limit_does_not_park_a_mount_that_is_held()
    {
        var park = new ParkPosition("Safe", new AxisPosition(90, 60));
        using var h = new LayerHarness(slot: s => s with
        {
            Park = new ParkSettings { Name = "Safe", Positions = [park] },
            LimitActions = new LimitActionSettings
            {
                Meridian = LimitAction.Park, MeridianPark = "Safe", TrackingLimitMarginMinutes = 0
            }
        });
        // First east of the meridian, so that the mount comes to the limit without having flipped.
        h.SlewTo(h.At(-0.5, 20));
        h.SlewTo(h.At(19.75 / 15, 20));
        using var held = h.Layer.HoldFor(Caller.Gym, Words);

        h.ElapseUntilStoppedByALimit(180);

        h.Layer.LimitParksAsked.ShouldBe(1);
        SpinWait.SpinUntil(() => h.Layer.LimitParksSettled == 1, Limit).ShouldBeTrue("the park was not settled");
        h.Layer.AtPark.ShouldBeFalse();
        h.Layer.Slewing.ShouldBeFalse();
        h.Faults.ShouldHaveSingleItem();
    }
}
