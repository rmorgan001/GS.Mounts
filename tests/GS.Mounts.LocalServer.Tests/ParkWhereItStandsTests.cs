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
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Core.Domain;
using GS.Mounts.Drivers.Simulator;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>
/// The next connection takes the mount to be at the angles of the saved park position. So what is saved with "parked"
/// must be the place the mount parked at, whatever was chosen or edited between the asking and the park. The mount
/// stands at the place already, so its park is over at once.
/// </summary>
public sealed class ParkWhereItStandsTests : IDisposable
{
    // Half a degree past the western limit, for the limit to ask for the park.
    private static readonly AxisPosition Here = new(200.5, 160);
    private readonly SessionHarness _h = new(true, new KeptParkFactory(new SimulatorDriverFactory()));

    public void Dispose() => _h.Dispose();

    [Fact]
    public void Another_position_chosen_as_the_park_begins_does_not_become_the_place_it_is_parked_at()
    {
        var layer = Standing();
        // Heard after the server's own handler, which has saved the name by then.
        layer.ParkingAtLimit += (_, _) => Change(park => park with { Name = "Third" });

        layer.Tracking = true;

        SessionHarness.Until(() => layer.AtPark, "the mount to park");
        SessionHarness.Until(() => Saved.AtPark, "the park to be saved");
        Saved.Name.ShouldBe("Here");

        _h.Session().Disconnect(1);
        _h.Session().Connect(1);

        var mount = _h.Session().Mount;
        mount.Layer.AtPark.ShouldBeTrue();
        var at = mount.State.ReadFreshPosition();
        at.Axis1Degrees.ShouldBe(Here.Axis1Degrees, 0.01);
        at.Axis2Degrees.ShouldBe(Here.Axis2Degrees, 0.01);
    }

    [Fact]
    public void A_mount_parked_where_no_saved_position_is_any_more_is_not_saved_as_parked_and_that_is_said()
    {
        var layer = Standing();
        layer.ParkingAtNamed += (_, _) => Change(park => park with
        {
            Positions = [.. park.Positions.Select(p => p.Name == "Here" ? p with { Position = new(100, 50) } : p)]
        });

        _ = _h.Session().Command(it => it.ParkAt(Here, "Here"));

        // Saved or told of before the park ends.
        SessionHarness.Until(() => layer.AtPark, "the mount to park");
        Saved.AtPark.ShouldBeFalse();
        _h.Alerts!.All().ShouldContain(a => a.Key == AlertCatalog.ParkNotSaved(1) && !a.Resolved);
    }

    private ParkSettings Saved => _h.Settings.GetSlot(1).Park;

    private void Change(Func<ParkSettings, ParkSettings> change) =>
        _h.Settings.UpdateSlot(1, s => s with { Park = change(s.Park) });

    private Core.Pointing.PointingLayer Standing()
    {
        _h.Configure(1, s => s with
        {
            DriverId = "Kept",
            LimitActions = new LimitActionSettings { Meridian = LimitAction.Park, MeridianPark = "Here" },
            Park = new ParkSettings
            {
                Positions =
                [
                    new ParkPosition("Old", new AxisPosition(90, 60)), new ParkPosition("Here", Here),
                    new ParkPosition("Third", new AxisPosition(80, 40))
                ],
                Name = "Old"
            }
        });
        _h.Session().Connect(1);
        var layer = _h.Session().Mount.Layer;
        layer.ReSyncToPark(Here);
        return layer;
    }
}
