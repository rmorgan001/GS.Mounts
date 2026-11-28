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
using GS.Mounts.Core.Astronomy;
using GS.Mounts.Core.Domain;

namespace GS.Mounts.Abstractions.Settings;

/// <summary>One value that cannot be used.</summary>
/// <param name="Path">Where it is in the slot or server object, as the file names it, such as <c>limits.x</c>.</param>
/// <param name="Message">What is wrong, in words for the user.</param>
public sealed record SettingsProblem(string Path, string Message);

/// <summary>
/// What each setting may be. A save is refused for the first problem; loading resets the value at each problem's
/// path to its default.
/// </summary>
public static class SettingsValidator
{
    /// <summary>The languages of the user interface.</summary>
    public static IReadOnlyList<string> Languages { get; } = ["en-US", "de-DE", "fr-FR", "it-IT", "zh-CN"];

    /// <summary>Everything wrong with a slot.</summary>
    public static IEnumerable<SettingsProblem> Check(SlotSettings slot)
    {
        // A file can hold null where the classes expect none.
        if (slot.DisplayName is null) yield return new("displayName", "The name is missing");
        if (slot.DriverSettings is null) yield return new("driverSettings", "The driver settings are missing");
        if (slot.Park is null) yield return new("park", "The park settings are missing");
        else if (slot.Park.Positions is null) yield return new("park.positions", "The park positions are missing");
        else
        {
            for (var i = 0; i < slot.Park.Positions.Count; i++)
                if (string.IsNullOrWhiteSpace(slot.Park.Positions[i]?.Name))
                    yield return new($"park.positions[{i}]", "A park position needs a name");
        }
        // No driver moves faster than 20 degrees a second.
        if (slot.MoveRates is not { Count: SlotSettings.MoveRateCount })
            yield return new("moveRates", "Ten move rates are needed");
        else if (!slot.MoveRates.All(rate => rate is > 0 and <= 20))
            yield return new("moveRates", "Move rates must be above 0 and at most 20 degrees a second");
        if (slot.GuidePulses is not { Count: SlotSettings.MoveRateCount } pulses || pulses.Any(p => p is null))
            yield return new("guidePulses", "Ten guide pulses are needed");
        else if (!pulses.All(p => p.DegreesPerSecond is > 0 and <= 20))
            yield return new("guidePulses", "Pulse rates must be above 0 and at most 20 degrees a second");
        else if (!pulses.All(p => p.DurationMs is >= 1 and <= 30000))
            yield return new("guidePulses", "A pulse lasts 1 to 30000 ms");
        else if (!pulses.All(p => p.IntervalMs is >= 0 and <= 60000))
            yield return new("guidePulses", "The interval between pulses is 0 to 60000 ms");
        if (slot.BaseRates is not { } speeds
            || !new[] { speeds.Sidereal, speeds.Lunar, speeds.Solar, speeds.King }.All(r => r is >= 10 and <= 20))
            yield return new("baseRates", "Tracking rates must be 10 to 20 arc seconds a second");
        if (slot.PollIntervalActiveMs is < 10 or > 500)
            yield return new("pollIntervalActiveMs", "The active poll interval must be 10 to 500 ms");
        if (slot.PollIntervalIdleMs is < 10 or > 500)
            yield return new("pollIntervalIdleMs", "The idle poll interval must be 10 to 500 ms");
        if (slot.SyncLimitDegrees is not (null or >= 20 and <= 60))
            yield return new("syncLimitDegrees", "The largest sync must be 20 to 60 degrees");
        if (slot.Site is { } site)
        {
            if (site.Mode == SiteMode.Linked)
            {
                if (site.SiteId is not > 0) yield return new("site", "A linked site needs the site's number");
            }
            else if (site.Custom is not { } own)
                yield return new("site", "The site's values are missing");
            else if (own.LatitudeDeg is not (>= -90 and <= 90))
                yield return new("site", "Latitude must be between -90 and 90 degrees");
            else if (own.LongitudeDeg is not (>= -180 and < 180))
                yield return new("site", "Longitude must be between -180 and 180 degrees");
            else if (own.ElevationM is not (>= -500 and <= 10000))
                yield return new("site", "Elevation must be -500 to 10000 metres");
            else if (own.TemperatureC is not (>= -50 and <= 60))
                yield return new("site", "Temperature must be -50 to 60 degrees Celsius");
            else if (own.Name is { Length: > 64 })
                yield return new("site", "A site's name is at most 64 characters");
        }
        if (slot.Limits is { } limits)
        {
            // -90 is no horizon limit.
            if (limits.MinimumAltitudeDegrees is not (-90 or >= -45 and <= 45))
                yield return new("limits.minimumAltitudeDegrees", "The lowest altitude must be -45 to 45 degrees");
            if (limits.HourAngleLimitEastDegrees is not (>= 0 and <= 45))
                yield return new("limits.hourAngleLimitEastDegrees", "Flip Angle East of meridian must be 0 to 45 degrees");
            if (limits.HourAngleLimitWestDegrees is not (>= 0 and <= 45))
                yield return new("limits.hourAngleLimitWestDegrees", "Flip Angle West of meridian must be 0 to 45 degrees");
        }
        if (slot.AxisTravel is { } travel)
        {
            if (travel.Axis1Degrees is not (> 0 and <= 360))
                yield return new("axisTravel", "Axis 1 travel must be above 0 and at most 360 degrees");
            else if (!(travel.Axis2LowerDegrees >= -90 && travel.Axis2UpperDegrees <= 180
                       && travel.Axis2LowerDegrees < travel.Axis2UpperDegrees))
                yield return new("axisTravel", "Axis 2 travel must run upwards within -90 to 180 degrees");
        }
        if (slot.VoiceName is null) yield return new("voiceName", "The voice's name is missing");
        if (slot.VoiceVolume is < 0 or > 100)
            yield return new("voiceVolume", "The voice volume must be 0 to 100");
        if (slot.GuideRates is { } rates
            && !(IsGuideRate(rates.RightAscensionDegreesPerSecond) && IsGuideRate(rates.DeclinationDegreesPerSecond)))
            yield return new("guideRates", "Guide rates must be 0 to 100 % of the sidereal rate");
        if (slot.Transport is { Kind: TransportKind.Serial } serial)
        {
            if (serial.Usb is null && string.IsNullOrWhiteSpace(serial.FallbackPort))
                yield return new("transport", "A serial connection needs a USB adapter or a COM port");
            else if (serial.Baud <= 0)
                yield return new("transport.baud", "The baud rate must be above zero");
        }
        if (slot.Transport is { Kind: TransportKind.Udp } network)
        {
            if (string.IsNullOrWhiteSpace(network.Udp?.Address))
                yield return new("transport", "A network connection needs an address");
            else if (network.Udp.Port is < 1 or > 65535)
                yield return new("transport", "The network port must be 1 to 65535");
        }
    }

    // Nothing to the sidereal rate, allowing for rounding.
    private static bool IsGuideRate(double degreesPerSecond) =>
        degreesPerSecond >= 0
        && degreesPerSecond <= TrackingRates.ArcsecondsPerSecond(TrackingRate.Sidereal) / 3600 * 1.000001;

    /// <summary>Everything wrong with the server's settings.</summary>
    public static IEnumerable<SettingsProblem> Check(ServerSettings server)
    {
        if (!Languages.Contains(server.Language))
            yield return new("language", $"{server.Language} is not a supported language");
        if (server.KestrelPort is < 1 or > 65535) yield return new("kestrelPort", "The web port must be 1 to 65535");
        if (server.Logging is null) yield return new("logging", "The monitor switches are missing");
        else
        {
            if (server.Logging.Devices is null) yield return new("logging.devices", "The monitor devices are missing");
            if (server.Logging.Categories is null)
                yield return new("logging.categories", "The monitor categories are missing");
            if (server.Logging.Types is null) yield return new("logging.types", "The monitor types are missing");
        }
        if (server.LanEnabled && string.IsNullOrEmpty(server.AccessCodeHash))
            yield return new("lanEnabled", "Network access needs an access code");
    }

    /// <exception cref="SettingsException">The slot has a problem.</exception>
    public static void Validate(SlotSettings slot) => Refuse(Check(slot));

    /// <exception cref="SettingsException">The server settings have a problem.</exception>
    public static void Validate(ServerSettings server) => Refuse(Check(server));

    /// <summary>No two slots may use one adapter, port or network address.</summary>
    /// <exception cref="SettingsException">Another slot has the connection.</exception>
    public static void RequireFreeConnection(SlotSettings slot, IEnumerable<SlotSettings> others)
    {
        if (slot.Transport is not { } mine) return;
        foreach (var other in others.Where(o => o.Slot != slot.Slot))
        {
            if (other.Transport is not { } theirs || theirs.Kind != mine.Kind) continue;
            var clash = mine.Kind switch
            {
                TransportKind.Serial => SameAdapter(mine.Usb, theirs.Usb) || Same(mine.FallbackPort, theirs.FallbackPort),
                TransportKind.Udp => Same(mine.Udp?.Address, theirs.Udp?.Address) && mine.Udp?.Port == theirs.Udp?.Port,
                _ => false // simulators share nothing
            };
            var what = mine.Kind == TransportKind.Serial ? "adapter" : "network address";
            if (clash) throw new SettingsException($"This {what} is already used by {SlotLabel.ChooserName(other.Slot)}");
        }
    }

    private static bool SameAdapter(UsbAdapter? a, UsbAdapter? b) =>
        a is not null && b is not null && a.Vid == b.Vid && a.Pid == b.Pid && Same(a.Serial, b.Serial);

    private static bool Same(string? a, string? b) =>
        !string.IsNullOrWhiteSpace(a) && string.Equals(a.Trim(), b?.Trim(), StringComparison.OrdinalIgnoreCase);

    private static void Refuse(IEnumerable<SettingsProblem> problems)
    {
        if (problems.FirstOrDefault() is { } problem) throw new SettingsException(problem.Message);
    }
}
