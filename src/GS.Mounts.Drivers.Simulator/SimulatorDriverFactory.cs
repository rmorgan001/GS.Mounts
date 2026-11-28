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
using GS.Mounts.Abstractions;
using System.Text.Json;
using GS.Mounts.Abstractions.Drivers;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Timing;

namespace GS.Mounts.Drivers.Simulator;

/// <summary>
/// Creates simulated mounts. The controller of each slot lasts as long as the factory, so that a simulated mount
/// keeps its position between connections, as a real one does. It is replaced when its settings change.
/// </summary>
public sealed class SimulatorDriverFactory : IMountDriverFactory
{
    private sealed record Mount(string Key, SimulatorSettings Settings, VirtualController Controller);

    private readonly Dictionary<int, Mount> _mounts = [];

    /// <inheritdoc />
    public string DriverId => "Simulator";

    /// <inheritdoc />
    public bool UsesPort => false;

    /// <inheritdoc />
    public IDriverSettingsDescriptor Settings { get; } = new SimulatorSettingsDescriptor();

    /// <inheritdoc />
    public void Validate(SlotSettings slot)
    {
        try
        {
            _ = SimulatorSettings.From(slot);
        }
        catch (JsonException e)
        {
            throw new ArgumentException("The simulator's settings cannot be read: " + e.Message, e);
        }
    }

    /// <summary>The faults of a slot's simulated connection, which can change while it runs.</summary>
    /// <exception cref="InvalidOperationException">The slot has not been connected.</exception>
    public SimulatorFaults Faults(int slot)
    {
        lock (_mounts)
            return _mounts.TryGetValue(slot, out var mount)
                ? mount.Settings.Faults
                : throw new InvalidOperationException($"{SlotLabel.ChooserName(slot)} has no simulated mount yet");
    }

    /// <summary>The simulated controller of a slot, which is the mount itself.</summary>
    /// <exception cref="InvalidOperationException">The slot has not been connected.</exception>
    public VirtualController Controller(int slot)
    {
        lock (_mounts)
            return _mounts.TryGetValue(slot, out var mount)
                ? mount.Controller
                : throw new InvalidOperationException($"{SlotLabel.ChooserName(slot)} has no simulated mount yet");
    }

    /// <inheritdoc />
    public MountDevice Create(SlotSettings slot, IMountClock clock, IHighResolutionWaiter waiter)
    {
        var settings = SimulatorSettings.From(slot);
        var key = JsonSerializer.Serialize(settings);
        Mount? mount;
        lock (_mounts)
        {
            if (!_mounts.TryGetValue(slot.Slot, out mount) || mount.Key != key)
                _mounts[slot.Slot] = mount = new Mount(key, settings, new VirtualController(clock, settings));
        }
        return new MountDevice(
            new SimulatorDriver { Extension = new SimulatorApi(mount.Settings) },
            new SimulatedTransport(mount.Controller, mount.Settings, clock, waiter),
            mount.Settings.WireTime, TimeSpan.Zero);
    }
}
