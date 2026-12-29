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
}
