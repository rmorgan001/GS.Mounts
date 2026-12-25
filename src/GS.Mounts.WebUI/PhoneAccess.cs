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

    /// <summary>
    /// <see cref="FromAddress"/> with the name asked for: a browser on this computer can be pointed here by a page of
    /// another site under that site's own name (DNS rebinding), and is then no more trusted than the network.
    /// </summary>
    public static bool? FromRequest(IPAddress? address, string? host) =>
        FromAddress(address) switch { false when !IsOwnName(host) => true, var from => from };

    /// <summary>A name no other site can give itself: an address, localhost, or this computer's own.</summary>
    public static bool IsOwnName(string? host)
    {
        var name = (host ?? "").Trim('[', ']').TrimEnd('.');
        return name.Length == 0 || IPAddress.TryParse(name, out _)
            || name.Equals("localhost", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase)
            || name.Equals(Environment.MachineName, StringComparison.OrdinalIgnoreCase)
            || name.Equals(Environment.MachineName + ".local", StringComparison.OrdinalIgnoreCase)
            || name.Equals(Dns.GetHostName(), StringComparison.OrdinalIgnoreCase)
            || name.Equals(Dns.GetHostName() + ".local", StringComparison.OrdinalIgnoreCase);
    }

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

    /// <summary>The PIN in force, or null where there is none to ask for.</summary>
    public IPinStamp? Pin { get; set; }

    /// <summary>The PIN in force when the first page came.</summary>
    public string? PinStamp { get; set; }

    /// <summary>
    /// A phone that was let in by a PIN that has since been changed, or whose circuit never said which PIN it was let
    /// in by: a page started without what the server sent with it is not taken on trust.
    /// </summary>
    public bool Revoked => PhoneAccess.IsPhone(FromNetwork) && Pin is not null && (PinStamp is null || Pin.Stamp != PinStamp);

    /// <summary>The device and address, as the log says who did something.</summary>
    public string Who => $"{Device ?? "device"} {Address ?? "unknown"}";
}

/// <summary>What is carried from the page as it was drawn on the server to the circuit that keeps it.</summary>
public sealed record OriginInfo(bool? FromNetwork, string? Address, string? Device, string? PinStamp = null);

/// <summary>Tells one PIN from the next, without saying what either is.</summary>
public interface IPinStamp
{
    /// <summary>Changes whenever the PIN does.</summary>
    string Stamp { get; }
}
