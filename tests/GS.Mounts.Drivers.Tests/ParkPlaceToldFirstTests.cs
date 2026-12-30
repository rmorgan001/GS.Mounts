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
using static GS.Mounts.Drivers.Tests.FailingLogTests;
using static GS.Mounts.Drivers.Tests.GotoSideLayerTests;

namespace GS.Mounts.Drivers.Tests;

/// <summary>
/// The place a mount is to park at is told of before the park begins. The owner saves its name then, and a park that
/// ended first would be saved under the old one.
/// </summary>
public sealed class ParkPlaceToldFirstTests
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);
    private static readonly LimitPark Safe = new("Safe", new AxisPosition(90, 60));

    [Fact]
    public async Task A_park_by_name_has_not_begun_when_it_is_told_of()
    {
        using var h = German();
        var seen = new List<(string, bool, bool)>();
        h.Layer.ParkingAtNamed += (_, name) => seen.Add((name, h.Layer.AtPark, h.Layer.Slewing));

        await h.Layer.ParkAt(Safe.Position, Safe.Name).WaitAsync(Limit);

        seen.ShouldBe([(Safe.Name, false, false)]);
        h.Layer.AtPark.ShouldBeTrue();
        h.Position().Axis1Degrees.ShouldBe(Safe.Position.Axis1Degrees, 0.01);
    }

    [Fact]
    public void A_park_at_a_limit_has_not_begun_when_it_is_told_of_and_the_stop_has_been_sent()
    {
        using var h = ParkingAtSafe();
        var seen = new List<(string, bool, bool)>();
        string[] sent = [];
        h.Layer.ParkingAtLimit += (_, park) =>
        {
            sent = h.Link.SentSoFar();
            seen.Add((park.Name, h.Layer.AtPark, h.Layer.Slewing));
        };
        Stand(h, Up(h, 12.5 / 15));
        var before = h.Link.SentSoFar().Length;

        TrackUntilStopped(h);

        Settled(h);
        seen.ShouldBe([(Safe.Name, false, false)]);
        sent.Skip(before).Where(c => c.StartsWith("stop|", StringComparison.Ordinal))
            .ShouldBe(["stop|1|False", "stop|2|False"]);
        SpinWait.SpinUntil(() => h.Layer.AtPark, Limit).ShouldBeTrue("the mount did not park");
        h.Position().Axis1Degrees.ShouldBe(Safe.Position.Axis1Degrees, 0.01);
    }

    [Fact]
    public async Task A_mount_that_cannot_park_tells_of_no_park_and_keeps_its_park_position()
    {
        using var h = German(o => o with { Capabilities = o.Capabilities with { CanPark = false } });
        var told = new List<string>();
        h.Layer.ParkingAtNamed += (_, name) => told.Add(name);

        Should.Throw<CapabilityException>(() => { _ = h.Layer.ParkAt(Safe.Position, Safe.Name); });

        told.ShouldBeEmpty();
        // Shown by where it parks once it can.
        h.Layer.Reconfigure(h.Options with { Capabilities = h.Options.Capabilities with { CanPark = true } });
        await h.Layer.Park().WaitAsync(Limit);
        h.Position().Axis1Degrees.ShouldBe(h.Options.ParkPosition.Axis1Degrees, 0.01);
        h.Position().Axis2Degrees.ShouldBe(h.Options.ParkPosition.Axis2Degrees, 0.01);
    }

    [Fact]
    public void A_layer_that_is_closed_tells_of_no_park()
    {
        using var h = German();
        var told = new List<string>();
        h.Layer.ParkingAtNamed += (_, name) => told.Add(name);
        h.Layer.Dispose();

        Should.Throw<ObjectDisposedException>(() => { _ = h.Layer.ParkAt(Safe.Position, Safe.Name); });

        told.ShouldBeEmpty();
    }

    // The listener may take a while, and a stop asked for meanwhile comes first.
    [Fact]
    public void A_stop_asked_for_while_the_place_is_told_of_leaves_the_park_unmade()
    {
        using var h = ParkingAtSafe();
        h.Layer.ParkingAtLimit += (_, _) => h.Layer.EmergencyStop();
        Stand(h, Up(h, 12.5 / 15));

        TrackUntilStopped(h);

        Settled(h);
        h.WaitWhileSlewing();
        h.Layer.AtPark.ShouldBeFalse();
        h.Link.SentSoFar().ShouldNotContain(c => c.StartsWith("gototarget|", StringComparison.Ordinal));
    }

    private static LayerHarness ParkingAtSafe() =>
        German(o => o with { MeridianAction = LimitAction.Park, MeridianPark = Safe });

    private static void TrackUntilStopped(LayerHarness h)
    {
        for (var look = 0; look < 6 && h.Faults.Count == 0; look++) Poll(h);
        h.Faults.ShouldBe([Passed]);
    }

    private static void Settled(LayerHarness h)
    {
        h.Layer.LimitParksAsked.ShouldBe(1);
        SpinWait.SpinUntil(() => h.Layer.LimitParksSettled == 1, Limit).ShouldBeTrue("the park was not settled");
    }
}
