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
using System.Globalization;
using ASCOM.DeviceInterface;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Pointing;
using GS.Mounts.Infrastructure.Pulse;

namespace GS.Mounts.LocalServer.Sessions;

/// <summary>
/// What a connected mount writes to the monitor, under GSServer's devices, categories, types, method names and
/// messages, so that tools made for GSServer's logs read these.
/// </summary>
internal sealed class MountRecords(IMonitor monitor, int slot)
{
    private readonly Dictionary<string, string> _settings = [];
    // What the line of the GoTo side's settings was last written of.
    private object? _side;

    /// <summary>A server entry, as GSServer's SkyServer writes.</summary>
    public void Server(string method, string message, MonitorType type = MonitorType.Information) =>
        monitor.Log(MonitorDevice.Server, MonitorCategory.Server, type, slot, message, method);

    /// <summary>A server entry filed under the mount.</summary>
    public void OfMount(string method, string message, MonitorType type = MonitorType.Information) =>
        monitor.Log(MonitorDevice.Server, MonitorCategory.Mount, type, slot, message, method);

    /// <summary>What the pointing layer did.</summary>
    public void Note(LayerNote note)
    {
        var type = note.Level switch
        {
            NoteLevel.Data => MonitorType.Data,
            NoteLevel.Warning => MonitorType.Warning,
            _ => MonitorType.Information
        };
        if (note.OfMount) OfMount(note.Method, note.Message, type);
        else Server(note.Method, note.Message, type);
    }

    /// <summary>The settings in use, each as GSServer writes a changed one; only what is new since the last time.</summary>
    /// <param name="saved">The slot's settings.</param>
    /// <param name="options">What the layer was given of them.</param>
    /// <param name="serialPort">The serial port, if the mount is on one.</param>
    /// <param name="layer">The mount's layer, which has the options already and writes the GoTo side's line.</param>
    public void Settings(SlotSettings saved, PointingOptions options, string? serialPort, PointingLayer layer)
    {
        Setting("Mount", saved.DriverId);
        Setting("Port", serialPort ?? saved.Transport?.Udp?.Address);
        // By ASCOM's names, as GSServer writes it.
        Setting("AlignmentMode", (AlignmentModes)(int)options.Geometry.Mode);
        Setting("EquatorialCoordinateType", options.EquatorialSystem);
        Setting("SiteLatitude", options.Site.LatitudeDegrees);
        Setting("SiteLongitude", options.Site.LongitudeDegrees);
        Setting("SiteElevation", options.Site.ElevationMetres);
        Setting("Refraction", options.Refraction);
        Setting("DecBacklash", options.DecBacklashSteps);
        Setting("GuideRateRa", options.GuideRateRightAscensionDegreesPerSecond);
        Setting("GuideRateDec", options.GuideRateDeclinationDegreesPerSecond);
        var park = SelectedPark(saved);
        var geometry = options.Geometry;
        var side = (
            (geometry.GotoSideNearMeridian, geometry.KeepSideMaxMoveDegrees, geometry.HourAngleLimitEastDegrees,
                geometry.HourAngleLimitWestDegrees, geometry.LatitudeDegrees),
            (options.TrackingLimitMarginMinutes, options.TrackingLimitDegrees, options.LimitsOn, options.MeridianAction,
                options.MeridianPark?.Name),
            (options.ParkPosition, park));
        if (side.Equals(_side)) return;
        _side = side;
        layer.NoteSideSettings(park);
    }

    /// <summary>
    /// The name of the park position selected, for the line of the GoTo side's settings; null for the built-in one. As
    /// the options are made: a name with no position saved under it is that of none.
    /// </summary>
    public static string? SelectedPark(SlotSettings saved) =>
        saved.Park.Positions.FirstOrDefault(p => p.Name == saved.Park.Name)?.Name;

    private void Setting(string name, object? value)
    {
        if (value is null) return;
        var text = Convert.ToString(value, CultureInfo.InvariantCulture)!;
        if (_settings.TryGetValue(name, out var before) && before == text) return;
        _settings[name] = text;
        Server("set_" + name, text);
    }

    /// <summary>
    /// A guide pulse beginning or ending, on the pulse thread: GSServer's AxisPulse_Enter and AxisPulse_Exit.
    /// The columns after the rate are the length asked for, the backlash steps, the shortest pulses of both axes
    /// (none here) and GSServer's declination pulse by slewing (not done here).
    /// </summary>
    public void Pulse(PulseRecord pulse, int backlashSteps, bool ended)
    {
        if (!monitor.Wants(MonitorDevice.Telescope, MonitorCategory.Mount, MonitorType.Debug)) return;
        var steps = pulse.BacklashMilliseconds > 0 ? backlashSteps : 0;
        var what = string.Create(CultureInfo.InvariantCulture,
            $"{pulse.Axis}|{pulse.GuideRateDegreesPerSecond}|{pulse.RequestedMilliseconds - pulse.BacklashMilliseconds}|{steps}|0|0|False");
        if (ended) what = string.Create(CultureInfo.InvariantCulture, $"{pulse.ActualMilliseconds:F1}|{what}");
        monitor.Log(MonitorDevice.Telescope, MonitorCategory.Mount, MonitorType.Debug, slot, what,
            ended ? "AxisPulse_Exit" : "AxisPulse_Enter");
    }
}
