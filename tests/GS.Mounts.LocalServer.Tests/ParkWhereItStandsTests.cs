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
using GS.Mounts.Drivers.Simulator;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>
/// A mount told to park where it already stands is parked at once. What is saved must be the name of that place all the
/// same: the next connection takes the mount to be at the angles of the saved name.
/// </summary>
public sealed class ParkWhereItStandsTests : IDisposable
{
    // Half a degree past the western limit, for the limit to ask for the park.
    private static readonly AxisPosition Here = new(200.5, 160);
    private readonly SessionHarness _h = new(true, new KeptParkFactory(new SimulatorDriverFactory()));

    public void Dispose() => _h.Dispose();

    [Fact]
    public void By_name_it_is_saved_under_that_name_and_found_there_again()
    {
        var layer = Standing();

        _ = _h.Session().Command(it => it.ParkAt(Here, "Here"));

        IsParkedHere(layer);
    }

    [Fact]
    public void By_a_limit_it_is_saved_under_that_name_and_found_there_again()
    {
        var layer = Standing();

        layer.Tracking = true;

        IsParkedHere(layer);
    }

    private Core.Pointing.PointingLayer Standing()
    {
        _h.Configure(1, s => s with
        {
            DriverId = "Kept",
            LimitActions = new LimitActionSettings { Meridian = LimitAction.Park, MeridianPark = "Here" },
            Park = new ParkSettings
            {
                Positions = [new ParkPosition("Old", new AxisPosition(90, 60)), new ParkPosition("Here", Here)],
                Name = "Old"
            }
        });
        _h.Session().Connect(1);
        var layer = _h.Session().Mount.Layer;
        layer.ReSyncToPark(Here);
        return layer;
    }

    private void IsParkedHere(Core.Pointing.PointingLayer layer)
    {
        SessionHarness.Until(() => layer.AtPark, "the mount to park");
        SessionHarness.Until(() => _h.Settings.GetSlot(1).Park.AtPark, "the park to be saved");
        _h.Settings.GetSlot(1).Park.Name.ShouldBe("Here");

        _h.Session().Disconnect(1);
        _h.Session().Connect(1);

        var mount = _h.Session().Mount;
        mount.Layer.AtPark.ShouldBeTrue();
        var at = mount.State.ReadFreshPosition();
        at.Axis1Degrees.ShouldBe(Here.Axis1Degrees, 0.01);
        at.Axis2Degrees.ShouldBe(Here.Axis2Degrees, 0.01);
        _h.Settings.GetSlot(1).Park.Name.ShouldBe("Here");
    }
}
