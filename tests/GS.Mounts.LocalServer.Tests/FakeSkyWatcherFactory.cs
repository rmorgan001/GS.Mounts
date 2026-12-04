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
using GS.Mounts.Abstractions.Drivers;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Timing;
using GS.Mounts.Drivers.SkyWatcher;
using GS.Mounts.Drivers.Tests.SkyWatcher;

namespace GS.Mounts.LocalServer.Tests;

// A Sky-Watcher whose controller is the fake one.
internal sealed class FakeSkyWatcherFactory(FakeSkyWatcher mount) : IMountDriverFactory
{
    private readonly SkyWatcherDriverFactory _real = new();
    public string DriverId => _real.DriverId;
    public IDriverSettingsDescriptor Settings => _real.Settings;
    public void Validate(SlotSettings slot) => _real.Validate(slot);

    public MountDevice Create(SlotSettings slot, IMountClock clock, IHighResolutionWaiter waiter) =>
        _real.Create(slot, clock, waiter) with { Transport = mount };
}
