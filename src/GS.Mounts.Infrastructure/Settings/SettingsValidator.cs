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
using GS.Mounts.Abstractions.Settings;

namespace GS.Mounts.Infrastructure.Settings;

/// <summary>The rules every stored setting obeys (spec section 14.1).</summary>
public static class SettingsValidator
{
    /// <summary>Languages the user interface ships in (spec section 14.3).</summary>
    public static IReadOnlyList<string> Languages { get; } = ["en-US", "de-DE", "fr-FR", "it-IT", "zh-CN"];

    /// <summary>Throws <see cref="SettingsException"/> if a slot's values are impossible.</summary>
    public static void Validate(SlotSettings slot)
    {
        Require(slot.PollIntervalActiveMs is >= 10 and <= 500, "The active poll interval must be 10 to 500 ms");
        Require(slot.PollIntervalIdleMs is >= 10 and <= 500, "The idle poll interval must be 10 to 500 ms");
        Require(slot.SyncLimitDegrees is null or > 0 and <= 180, "The sync limit must be above 0 and at most 180 degrees");
        if (slot.Site is { } site)
        {
            Require(site.LatitudeDegrees is >= -90 and <= 90, "Latitude must be between -90 and 90 degrees");
            Require(site.LongitudeDegrees is >= -180 and <= 180, "Longitude must be between -180 and 180 degrees");
        }
        if (slot.Limits is { } limits)
        {
            Require(limits.MinimumAltitudeDegrees is >= -90 and <= 90, "The horizon limit must be between -90 and 90 degrees");
            Require(limits.HourAngleLimitEastDegrees is >= 0 and <= 90,
                "The east hour angle limit must be 0 to 90 degrees");
            Require(limits.HourAngleLimitWestDegrees is >= 0 and <= 90,
                "The west hour angle limit must be 0 to 90 degrees");
        }
        if (slot.AxisTravel is { } travel)
        {
            Require(travel.Axis1Degrees is > 0 and <= 360, "Axis 1 travel must be above 0 and at most 360 degrees");
            Require(travel.Axis2LowerDegrees >= -90 && travel.Axis2UpperDegrees <= 180
                    && travel.Axis2LowerDegrees < travel.Axis2UpperDegrees,
                "Axis 2 travel must run upwards within -90 to 180 degrees");
        }
        if (slot.GuideRates is { } rates)
            Require(rates is { RightAscensionDegreesPerSecond: > 0, DeclinationDegreesPerSecond: > 0 },
                "Guide rates must be above zero");
        if (slot.Transport is { Kind: TransportKind.Serial } serial)
        {
            Require(serial.Adapter is not null || !string.IsNullOrWhiteSpace(serial.PortName),
                "A serial connection needs a USB adapter or a COM port");
            Require(serial.BaudRate > 0, "The baud rate must be above zero");
        }
        if (slot.Transport is { Kind: TransportKind.Udp } udp)
        {
            Require(!string.IsNullOrWhiteSpace(udp.Address), "A network connection needs an address");
            Require(udp.Port is >= 1 and <= 65535, "The network port must be 1 to 65535");
        }
    }

    /// <summary>Throws <see cref="SettingsException"/> if the server's values are impossible.</summary>
    public static void Validate(ServerSettings server)
    {
        Require(Languages.Contains(server.Language), $"{server.Language} is not a supported language");
        Require(server.KestrelPort is >= 1 and <= 65535, "The web port must be 1 to 65535");
        Require(server.Logging is { Devices: not null, Categories: not null, Types: not null },
            "The monitor switches are incomplete");
        Require(!server.LanEnabled || !string.IsNullOrEmpty(server.AccessCodeHash),
            "Network access needs an access code");
    }

    /// <summary>Throws if another slot is already configured for the same connection.</summary>
    public static void RequireFreeConnection(SlotSettings slot, IEnumerable<SlotSettings> others)
    {
        if (slot.Transport is not { } mine) return;
        foreach (var other in others.Where(o => o.Slot != slot.Slot))
        {
            if (other.Transport is not { } theirs || theirs.Kind != mine.Kind) continue;
            var clash = mine.Kind switch
            {
                TransportKind.Serial =>
                    SameAdapter(mine.Adapter, theirs.Adapter) || Same(mine.PortName, theirs.PortName),
                TransportKind.Udp => Same(mine.Address, theirs.Address) && mine.Port == theirs.Port,
                _ => false // simulators share nothing
            };
            var what = mine.Kind == TransportKind.Serial ? "adapter" : "network address";
            Require(!clash, $"This {what} is already used by slot {other.Slot}");
        }
    }

    private static bool SameAdapter(UsbAdapter? a, UsbAdapter? b) =>
        a is not null && b is not null && a.VendorId == b.VendorId && a.ProductId == b.ProductId
        && Same(a.SerialNumber, b.SerialNumber);

    private static bool Same(string? a, string? b) =>
        !string.IsNullOrWhiteSpace(a) && string.Equals(a.Trim(), b?.Trim(), StringComparison.OrdinalIgnoreCase);

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new SettingsException(message);
    }
}
