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
using GS.Mounts.Abstractions.Health;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Core.Domain;
using GS.Mounts.Infrastructure.Health;
using GS.Mounts.LocalServer.Sessions;

namespace GS.Mounts.LocalServer.Health;

/// <summary>Gathers what a slot's health is found from, out of what the server holds: the mount is asked nothing.</summary>
internal static class SlotHealthSource
{
    public static HealthInputs Read(MountSession session, SessionServices services)
    {
        var mount = session.ActiveOrNull;
        try
        {
            var inputs = Read(session, services, mount);
            // Closed while being read, its link shows as lost, which a disconnection by choice is not.
            if (mount is null || session.ActiveOrNull == mount) return inputs;
            return Read(session, services, session.ActiveOrNull);
        }
        catch (Exception) when (mount is not null && session.ActiveOrNull != mount)
        {
            // It closed while being read.
            return Read(session, services, session.ActiveOrNull);
        }
    }

    private static HealthInputs Read(MountSession session, SessionServices services, ActiveMount? mount)
    {
        var slot = session.Slot;
        var settings = services.Settings.GetSlot(slot);
        MountSnapshot? snapshot = null;
        try
        {
            snapshot = mount?.State.Current;
        }
        catch (Abstractions.State.PositionStaleException)
        {
            // Not polled yet.
        }
        var statistics = mount?.Link.Statistics;
        var now = services.Time.GetUtcNow().UtcDateTime;
        return new HealthInputs(
            slot, settings, settings.IsConfigured, mount is not null, session.LostToFault, session.IsSuspended,
            session.ComClientCount, session.ConnectedSinceUtc, mount?.Link.State ?? LinkState.Disconnected,
            mount?.State.SampleAge, mount?.State.SampleInterval ?? TimeSpan.Zero,
            mount?.State.StaleLimit ?? TimeSpan.Zero, mount?.State.Timing, mount?.Link.Window,
            services.Pulses?.Since(slot, now - HealthChecks.PulsesOver) ?? [], services.Alerts?.All() ?? [],
            snapshot is null
                ? null
                : mount!.Layer.LimitMargin(new AxisPosition(snapshot.Axis1.Degrees, snapshot.Axis2.Degrees)),
            Configuration(slot, settings, services), services.ClockSync?.SourceKnown,
            new SlotContext(slot, settings, snapshot, statistics),
            mount?.Driver is IHealthCheckProvider provider ? [provider] : [],
            // Of every limit reached, not the deepest alone: past two, what either does is done.
            snapshot is null
            || mount!.Layer.TrackingStopsAtLimitReached(new AxisPosition(snapshot.Axis1.Degrees, snapshot.Axis2.Degrees)));
    }

    // The worst of what is wrong.
    private static ConfigurationFault Configuration(int slot, SlotSettings settings, SessionServices services)
    {
        if (!settings.IsConfigured) return ConfigurationFault.None;
        if (SettingsValidator.Check(settings).Any()) return ConfigurationFault.Invalid;
        var driver = services.Drivers.FirstOrDefault(d => d.DriverId == settings.DriverId);
        if (driver?.UsesPort != false && services.SerialPorts is { } ports
            && settings.Transport is { Kind: TransportKind.Serial } serial
            && (serial.Usb is not null || serial.FallbackPort is { Length: > 0 })
            && (services.SerialPortOf(serial) is not { } port || !ports().Contains(port, StringComparer.OrdinalIgnoreCase)))
            return ConfigurationFault.MissingAdapter;
        if (services.Sites.Resolve(settings.Site) is null) return ConfigurationFault.MissingSite;
        return services.Settings.ResetSlots.Contains(slot)
            ? ConfigurationFault.ResetToDefault
            : ConfigurationFault.None;
    }
}
