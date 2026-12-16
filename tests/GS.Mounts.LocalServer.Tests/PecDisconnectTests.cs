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
using GS.Mounts.Drivers.Tests.SkyWatcher;
using GS.Mounts.LocalServer.Sessions;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>A connection that ends while PEC is first looking at it.</summary>
public sealed class PecDisconnectTests : IDisposable
{
    private readonly SessionHarness _h = new();
    private readonly SlotManager _slots;

    public PecDisconnectTests() =>
        _slots = new SlotManager(_h.Services with
        {
            Drivers = [.. _h.Services.Drivers, new FakeSkyWatcherFactory(new FakeSkyWatcher())]
        });

    public void Dispose()
    {
        _slots.Dispose();
        _h.Dispose();
    }

    [Fact]
    public void A_mount_that_has_gone_before_PEC_asks_about_its_worm_is_not_warned_about()
    {
        _h.Settings.Save(SessionHarness.Simulated(6) with { DriverId = "SkyWatcher", ShowPecTab = true });
        var before = _h.Settings.GetSlot(6).Pec.Lineage;
        var gone = new ManualResetEventSlim();
        // PEC saves a new lineage between taking the mount and asking it about its worm: disconnect just then.
        _h.Settings.SlotChanged += (_, slot) =>
        {
            if (slot != 6 || gone.IsSet || _h.Settings.GetSlot(6).Pec.Lineage == before) return;
            _slots[6].Disconnect(1);
            gone.Set();
        };

        _slots[6].Connect(1);
        _ = _slots[6].Pec;

        gone.Wait(TimeSpan.FromSeconds(10)).ShouldBeTrue();
        // Waits for the look that was under way: the state is read under the same lock.
        _ = _slots[6].Pec.Read();
        _h.Monitor.Entries.Where(e => e.Message.StartsWith("PEC")).ShouldBeEmpty();
    }
}
