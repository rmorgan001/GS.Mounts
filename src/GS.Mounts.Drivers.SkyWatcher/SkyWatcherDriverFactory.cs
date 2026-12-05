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
using GS.Mounts.Abstractions.Drivers;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Timing;

namespace GS.Mounts.Drivers.SkyWatcher;

/// <summary>
/// Creates Sky-Watcher mounts. The transport is left to the host, which opens the slot's serial port, USB adapter or
/// network address (a Wi-Fi adapter is a UDP address).
/// </summary>
public sealed class SkyWatcherDriverFactory : IMountDriverFactory
{
    /// <inheritdoc />
    public string DriverId => "SkyWatcher";

    /// <inheritdoc />
    public bool NorthernDeclinationMirrored => true;

    /// <inheritdoc />
    public IDriverSettingsDescriptor Settings { get; } = new SkyWatcherSettingsDescriptor();

    /// <inheritdoc />
    public void Validate(SlotSettings slot)
    {
        SkyWatcherSettings settings;
        try
        {
            settings = SkyWatcherSettings.From(slot);
        }
        catch (JsonException e)
        {
            throw new ArgumentException("The Sky-Watcher settings cannot be read: " + e.Message, e);
        }
        if (settings.BreakSteps is < 0 or > 100000)
            throw new ArgumentException("The break steps must be 0 to 100000");
        if (settings.CustomStepsAxis1 < 0 || settings.CustomStepsAxis2 < 0)
            throw new ArgumentException("The steps for one turn cannot be negative");
        if (settings.ReplyTimeoutMilliseconds is < 50 or > 5000)
            throw new ArgumentException("The reply timeout must be 50 to 5000 ms");
    }

    /// <inheritdoc />
    public MountDevice Create(SlotSettings slot, IMountClock clock, IHighResolutionWaiter waiter)
    {
        var settings = SkyWatcherSettings.From(slot);
        // A UDP adapter has no serial line, so its bytes take no time of their own.
        var udp = slot.Transport?.Kind == TransportKind.Udp;
        Func<int, TimeSpan> wire = udp ? _ => TimeSpan.Zero : settings.WireTime;
        // Wide enough for a USB serial adapter's own delays, and for a datagram over Wi-Fi.
        TimeSpan? floor = settings.AdaptiveReplyTimeout ? TimeSpan.FromMilliseconds(udp ? 150 : 100) : null;
        return new MountDevice(new SkyWatcherDriver(), Transport: null, wire, TimeSpan.FromMilliseconds(5), floor);
    }
}
