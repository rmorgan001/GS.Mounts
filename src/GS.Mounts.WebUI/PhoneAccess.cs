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
using GS.Mounts.Abstractions.Settings;

namespace GS.Mounts.WebUI;

/// <summary>
/// What a page open on a phone may do. The network guard sees requests; a page that is open makes none when it moves
/// to another page, so the same rules are kept here, where the page is drawn. A circuit whose origin was never seen is
/// taken to be a phone's.
/// </summary>
public static class PhoneAccess
{
    /// <summary>True for an address that is not this computer's, false for one that is, null for none.</summary>
    public static bool? FromAddress(IPAddress? address) =>
        address is null ? null : !IPAddress.IsLoopback(address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address);

    /// <summary>A short name for the device that made a request, from its user agent, for the log.</summary>
    public static string DeviceOf(string? userAgent)
    {
        if (string.IsNullOrWhiteSpace(userAgent)) return "device";
        foreach (var name in new[] { "iPhone", "iPad", "Android", "Windows", "Macintosh", "Linux", "CrOS" })
            if (userAgent.Contains(name, StringComparison.OrdinalIgnoreCase)) return name;
        return "device";
    }

    /// <summary>Whether a circuit is a phone's, from where its first page came.</summary>
    public static bool IsPhone(bool? fromNetwork) => fromNetwork != false;

    /// <summary>Whether a page, as its address relative to the site, may be opened by the circuit.</summary>
    public static bool PageAllowed(bool? fromNetwork, string relativePath)
    {
        if (!IsPhone(fromNetwork)) return true;
        var path = relativePath.Split('?', '#')[0].Trim('/');
        return !path.Contains("..", StringComparison.Ordinal)
               && (path == "hc" || path.StartsWith("hc/", StringComparison.Ordinal));
    }

    /// <summary>Whether a mount's hand control may be used by the circuit: a phone's only when the mount's setup says so.</summary>
    public static bool MountAllowed(bool? fromNetwork, ISettingsService? settings, int slot) =>
        !IsPhone(fromNetwork) || (settings is not null && settings.GetSlot(slot).PhoneAccess);

    /// <summary>The slots a circuit is listed.</summary>
    public static IReadOnlyList<int> Listed(bool? fromNetwork, ISettingsService? settings, IEnumerable<int> slots) =>
        [.. slots.Where(slot => MountAllowed(fromNetwork, settings, slot))];
}

/// <summary>Where a circuit's first page came from, kept for the circuit's life.</summary>
public sealed class CircuitOrigin
{
    /// <summary>True from the network, false from this computer, null if not seen.</summary>
    public bool? FromNetwork { get; set; }

    /// <summary>The address the first page came from, for the log.</summary>
    public string? Address { get; set; }

    /// <summary>A short name for the device, for the log.</summary>
    public string? Device { get; set; }

    /// <summary>The device and address, as the log says who did something.</summary>
    public string Who => $"{Device ?? "device"} {Address ?? "unknown"}";
}

/// <summary>What is carried from the page as it was drawn on the server to the circuit that keeps it.</summary>
public sealed record OriginInfo(bool? FromNetwork, string? Address, string? Device);
