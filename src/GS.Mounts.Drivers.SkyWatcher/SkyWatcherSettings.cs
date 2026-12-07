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
using System.Text.Json.Serialization;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Core.Domain;

namespace GS.Mounts.Drivers.SkyWatcher;

/// <summary>Settings of a Sky-Watcher mount, kept in the slot's driver settings.</summary>
public sealed record SkyWatcherSettings
{
    /// <summary>Mechanical arrangement.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter<AlignmentMode>))]
    public AlignmentMode MountType { get; init; } = AlignmentMode.GermanPolar;

    /// <summary>
    /// The site is in the southern hemisphere, which changes the direction the controller turns for a command. It is
    /// the site's, never a choice of its own.
    /// </summary>
    [JsonIgnore]
    public bool SouthernHemisphere { get; init; }

    /// <summary>
    /// Use the advanced command set (:X commands, 32-bit counts) when the firmware has it. Switch off to use the older
    /// commands on any firmware.
    /// </summary>
    public bool AdvancedCommandSet { get; init; } = true;

    /// <summary>
    /// Turn the periodic error correction (pPEC) on when connecting, where the mount has it. Chosen with the hand
    /// control's switch, not on the setup page.
    /// </summary>
    public bool PPec { get; init; }

    /// <summary>Switch pPEC off while an RA guide pulse runs and on again after, so the correction does not fight it.</summary>
    public bool AlternatePPec { get; init; }

    /// <summary>Turn the encoders on when connecting, where the mount has them.</summary>
    public bool Encoders { get; init; }

    /// <summary>Run low-speed motion at full current, where the mount can, for more torque.</summary>
    public bool FullCurrent { get; init; }

    /// <summary>
    /// The choices for the ST-4 guide rate: the first leaves the mount's own, the others are a fraction of the sidereal
    /// rate, in the order the controller numbers them (0 to 4).
    /// </summary>
    public static IReadOnlyList<string> St4Rates { get; } = ["Mount's own", "1", "0.75", "0.5", "0.25", "0.125"];

    /// <summary>
    /// The speed the ST-4 autoguide port moves the mount at, as a fraction of sidereal, set when connecting. The mount
    /// keeps its own until a rate is chosen, for when a guider is connected to the port; GSServer sends 0.5 to every
    /// mount whether asked for or not.
    /// </summary>
    public string St4GuideRate { get; init; } = St4Rates[0];

    /// <summary>The controller's digit for the chosen ST-4 rate (0 to 4), or null to leave the mount's own.</summary>
    [JsonIgnore]
    public int? St4Digit => St4Rates.ToList().IndexOf(St4GuideRate) is > 0 and var at ? at - 1 : null;

    /// <summary>Make a Dec guide pulse a goto of the steps it covers, which is quicker than a guide rate.</summary>
    public bool GoToDecPulse { get; init; }

    /// <summary>Steps for one turn of axis 1 when the mount's own figure is wrong; 0 uses the mount's.</summary>
    public long CustomStepsAxis1 { get; init; }

    /// <summary>Steps for one turn of axis 2 when the mount's own figure is wrong; 0 uses the mount's.</summary>
    public long CustomStepsAxis2 { get; init; }

    /// <summary>
    /// With custom steps for axis 1: how much to add to the sidereal register value (:I) to work out an extra tracking
    /// rate, as GSServer's custom RA tracking offset. 0 adds nothing.
    /// </summary>
    public int CustomRaTrackingOffset { get; init; }

    /// <summary>Microsteps from the target where a goto begins to slow down (:M), 0 to 100000.</summary>
    public int BreakSteps { get; init; } = 3500;

    /// <summary>Longest wait for a reply to begin, in milliseconds; a Wi-Fi adapter needs longer than a cable.</summary>
    public int ReplyTimeoutMilliseconds { get; init; } = 500;

    /// <summary>
    /// Wait for reads by how fast the mount has been answering, up to the reply timeout, so that a dead line is found
    /// sooner. Switch off to wait the whole timeout every time.
    /// </summary>
    public bool AdaptiveReplyTimeout { get; init; } = true;

    /// <summary>Serial speed, from the slot's connection.</summary>
    [JsonIgnore]
    public int BaudRate { get; init; } = 115200;

    /// <summary>Time a number of bytes takes on a serial line: ten bits each.</summary>
    public TimeSpan WireTime(int bytes) => TimeSpan.FromSeconds(bytes * 10.0 / Math.Max(1, BaudRate));

    /// <summary>The settings of a slot, with defaults for whatever it does not say.</summary>
    public static SkyWatcherSettings From(SlotSettings slot)
    {
        var settings = slot.DriverSettings.Deserialize<SkyWatcherSettings>(JsonSerializerOptions.Web) ?? new SkyWatcherSettings();
        settings = settings with { SouthernHemisphere = slot.Site?.Custom is { LatitudeDeg: < 0 } };
        return slot.Transport is { } transport ? settings with { BaudRate = transport.Baud } : settings;
    }
}
