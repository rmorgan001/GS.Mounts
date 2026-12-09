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
using System.Text.Json;
using System.Text.Json.Nodes;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Domain;
using GS.Mounts.LocalServer.Sessions;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>What PEC reads from the mount, as the back of the PEC card shows it.</summary>
public sealed class PecDataTests : IDisposable
{
    private readonly SessionHarness _h = new();

    public PecDataTests()
    {
        _h.Configure(1, s => s with
        {
            ShowPecTab = true,
            DriverSettings = new JsonObject { ["wormPeriodSeconds"] = 30, ["periodicErrorArcseconds"] = 10 }
        });
    }

    public void Dispose() => _h.Dispose();

    private static void Wait(Func<bool> condition, string what, int seconds = 15)
    {
        var end = DateTime.UtcNow.AddSeconds(seconds);
        while (!condition())
        {
            if (DateTime.UtcNow > end) throw new TimeoutException($"Waited for {what}");
            Thread.Sleep(100);
        }
    }

    [Fact]
    public void Nothing_is_read_before_the_mount_connects()
    {
        var session = _h.Session();

        session.Pec.Read().MountData.ShouldBeNull();
    }

    [Fact]
    public void A_worm_period_set_for_the_slot_takes_the_mounts_place()
    {
        _h.Configure(1, s => s with
        {
            ShowPecTab = true,
            Pec = new GS.Mounts.Abstractions.Settings.PecSettings { WormPeriodSeconds = 40 },
            DriverSettings = new JsonObject { ["wormPeriodSeconds"] = 30, ["periodicErrorArcseconds"] = 10 }
        });
        var session = _h.Session();
        session.Connect(1);
        var pec = session.Pec;
        Wait(() => pec.Read().Available, "the engine to see the mount");

        pec.Read().MountData.ShouldNotBeNull().WormSource.ShouldBe(PecWormSource.Setting);
    }

    [Fact]
    public void A_connected_mount_gives_the_figures_the_card_lists()
    {
        var session = _h.Session();
        session.Connect(1);
        session.Command(layer => layer.Tracking = true);
        var pec = session.Pec;
        Wait(() => pec.Read().Available, "the engine to see the mount");

        var state = pec.Read();
        var data = state.MountData;

        data.ShouldNotBeNull();
        data.StepsPerRevolution.ShouldNotBeNull().ShouldBeGreaterThan(0);
        // The Simulator says how many steps its worm has: the slot's own worm period is not set.
        data.WormSource.ShouldBe(PecWormSource.Mount);
        data.WormSteps.ShouldBe(state.StepsPerWormCycle);
        data.Tracking.ShouldBeTrue();
        data.Rate.ShouldBe(TrackingRate.Sidereal);
        data.Slewing.ShouldBeFalse();
        data.LatitudeDegrees.ShouldBeInRange(-90, 90);
    }
}
