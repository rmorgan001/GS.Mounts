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
using GS.Mounts.LocalServer.Sessions;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The notice of a mount that a limit sends to a park position.</summary>
public sealed class LimitParkNoticeTests : IDisposable
{
    private readonly SessionHarness _h = new(withAlerts: true);

    public void Dispose() => _h.Dispose();

    // The mount is told that it stands half a degree past a limit, so nothing here waits for the sky.
    [Theory]
    [InlineData(51.5, false)]
    [InlineData(51.5, true)]
    [InlineData(-33, false)]
    [InlineData(-33, true)]
    public void The_notice_says_which_limit_parks_the_mount(double latitude, bool east)
    {
        _h.Configure(1, s => s with
        {
            Site = new ObservingSite(latitude, 0, 0),
            Limits = new LimitSettings(-90, 20, 20),
            LimitActions = new LimitActionSettings { Meridian = LimitAction.Park, MeridianPark = "Safe" },
            Park = new ParkSettings { Positions = [new ParkPosition("Safe", new AxisPosition(90, 60))] }
        });
        _h.Session().Connect(1);
        var layer = _h.Session().Mount.Layer;
        // South of the equator the two limits change ends of axis 1.
        layer.ReSyncToPark(new AxisPosition(east == latitude > 0 ? -20.5 : 200.5, 160));

        layer.Tracking = true;

        SessionHarness.Until(() => _h.Alerts!.All().Any(a => a.Key == "slot1.fault.Park"), "the notice of the park");
        var notice = _h.Alerts!.All().Single(a => a.Key == "slot1.fault.Park");
        notice.Message.ShouldBe($"The {(east ? "east" : "west")} hour angle limit was reached; parking at Safe");
        notice.Severity.ShouldBe(AlertSeverity.Critical);
        SessionHarness.Until(() => _h.Settings.GetSlot(1).Park.Name == "Safe", "the park position to be saved");
    }

    // The limit's position is saved as chosen before its park begins. A stop may come in between.
    [Fact]
    public void A_limit_park_stopped_before_it_begins_is_not_announced_and_the_chosen_position_is_put_back()
    {
        var chosen = new AxisPosition(90, 60);
        _h.Configure(1, s => s with
        {
            LimitActions = new LimitActionSettings { Meridian = LimitAction.Park, MeridianPark = "Safe" },
            Park = new ParkSettings
            {
                Positions = [new ParkPosition("Old", chosen), new ParkPosition("Safe", new AxisPosition(195, 155))],
                Name = "Old"
            }
        });
        _h.Session().Connect(1);
        var layer = _h.Session().Mount.Layer;
        layer.ReSyncToPark(new AxisPosition(200.5, 160));
        string? savedAsItStopped = null;
        using var stopped = new ManualResetEventSlim();
        // Heard after the server's own listener, which has saved the name by then.
        layer.ParkingAtLimit += (_, _) =>
        {
            savedAsItStopped = _h.Settings.GetSlot(1).Park.Name;
            layer.EmergencyStop();
            stopped.Set();
        };

        layer.Tracking = true;

        stopped.Wait(TimeSpan.FromSeconds(30)).ShouldBeTrue("the limit did not ask for its park");
        savedAsItStopped.ShouldBe("Safe");
        SessionHarness.Until(() => _h.Settings.GetSlot(1).Park.Name == "Old", "the chosen position to be put back");
        SessionHarness.Until(() => layer.ParkPosition == chosen, "the layer to park there again");
        _h.Alerts!.All().ShouldNotContain(a => a.Message.Contains("parking at"));
        layer.AtPark.ShouldBeFalse();
    }

    // The next connection takes the mount to be at the position of the saved name.
    [Fact]
    public void The_park_s_name_is_saved_though_its_notice_fails()
    {
        // A few degrees away, so that the real time of the park is short.
        _h.Configure(1, s => s with
        {
            LimitActions = new LimitActionSettings { Meridian = LimitAction.Park, MeridianPark = "Safe" },
            Park = new ParkSettings { Positions = [new ParkPosition("Safe", new AxisPosition(195, 155))] }
        });
        _h.Settings.GetSlot(1).Park.Name.ShouldNotBe("Safe");
        using var slots = new SlotManager(_h.Services with { Alerts = new RefusingAlerts(_h.Alerts!) });
        slots[1].Connect(1);
        var layer = slots[1].Mount.Layer;
        layer.ReSyncToPark(new AxisPosition(200.5, 160));

        layer.Tracking = true;

        // Saved on arrival, and so after the name.
        SessionHarness.Until(() => _h.Settings.GetSlot(1).Park.AtPark, "the mount to park");
        _h.Settings.GetSlot(1).Park.Name.ShouldBe("Safe");
        // Which reads true a moment after it is saved, once the park has ended.
        SessionHarness.Until(() => layer.AtPark, "the park to end");
        _h.Monitor.Entries.ShouldContain(e => e.Slot == 1 && e.Message == "Error telling of a park at a limit: no");
    }
}
