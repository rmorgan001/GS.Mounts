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
using System.Net;
using System.Text.RegularExpressions;
using GS.Mounts.Abstractions.Drivers;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Domain;
using GS.Mounts.Drivers.SkyWatcher;
using GS.Mounts.Drivers.Tests.SkyWatcher;
using GS.Mounts.LocalServer.Sessions;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The supply voltage on a mount's page (docs/specs/mount-gauges.md).</summary>
public sealed class SupplyVoltageTests : IDisposable
{
    private readonly SessionHarness _h = new();
    private readonly FakeSkyWatcher _mount = new();
    private readonly SlotManager _slots;

    public SupplyVoltageTests()
    {
        _slots = new SlotManager(_h.Services with { Drivers = [.. _h.Services.Drivers, new FakeSkyWatcherFactory(_mount)] });
        _h.Settings.Save(SessionHarness.Simulated(6) with { DriverId = "SkyWatcher" });
    }

    public void Dispose()
    {
        _slots.Dispose();
        _h.Dispose();
    }

    // A figure nobody has read lately is not the voltage now.
    [Fact]
    public void A_voltage_that_can_no_longer_be_read_is_not_shown()
    {
        _mount.Axis1.Voltage = 1250;
        _slots[6].Connect(1);
        var panel = new SlotDirectory(_slots, _h.Settings).Panel(6);
        SpinWait.SpinUntil(() => panel.Read().Supply?.Volts == 12.5, TimeSpan.FromSeconds(30)).ShouldBeTrue();

        _mount.Silent.Add(":q1030000");

        // It is asked every ten seconds.
        SpinWait.SpinUntil(() => panel.Read().Supply?.Volts is null, TimeSpan.FromSeconds(40)).ShouldBeTrue();

        _mount.Silent.Clear();
        SpinWait.SpinUntil(() => panel.Read().Supply?.Volts == 12.5, TimeSpan.FromSeconds(40)).ShouldBeTrue();
    }

    // A link that is not answering well is not asked, so what was read before is not the voltage now.
    [Theory]
    [InlineData(LinkState.Degraded)]
    [InlineData(LinkState.SerialFault)]
    public void A_voltage_not_asked_while_the_link_is_poor_is_not_shown(LinkState poor)
    {
        _mount.Axis1.Voltage = 1050;
        _slots[6].Connect(1);
        var panel = new SlotDirectory(_slots, _h.Settings).Panel(6);
        SpinWait.SpinUntil(() => panel.Read().Supply?.Volts == 10.5, TimeSpan.FromSeconds(30)).ShouldBeTrue();
        var mount = _slots[6].Mount;
        var supply = (ISupplyVoltage)mount.Driver;

        // As the ten-second timer does, finding the link so.
        MountConnection.AskSupply(mount, supply, poor);

        var unread = panel.Read().Supply.ShouldNotBeNull();
        (unread.Volts, unread.Low).ShouldBe((null, true));

        MountConnection.AskSupply(mount, supply, LinkState.Connected);
        panel.Read().Supply.ShouldBe(new SupplyReading(10.5, false));
    }

    // A supply last read as low is still said to have been, when it can no longer be read.
    [Fact]
    public void A_low_supply_that_can_no_longer_be_read_is_still_marked_low()
    {
        _mount.Axis1.Voltage = 1050;
        _slots[6].Connect(1);
        var panel = new SlotDirectory(_slots, _h.Settings).Panel(6);
        SpinWait.SpinUntil(() => panel.Read().Supply?.Volts == 10.5, TimeSpan.FromSeconds(30)).ShouldBeTrue();
        panel.Read().Supply.ShouldBe(new SupplyReading(10.5, false));

        _mount.Silent.Add(":q1030000");

        SpinWait.SpinUntil(() => panel.Read().Supply?.Volts is null, TimeSpan.FromSeconds(40)).ShouldBeTrue();
        var unread = panel.Read().Supply.ShouldNotBeNull();
        (unread.Volts, unread.Low).ShouldBe((null, true));
    }
}
