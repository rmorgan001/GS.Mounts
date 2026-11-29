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
using ASCOM;
using ASCOM.DeviceInterface;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Core.Astronomy;
using GS.Mounts.Core.Pointing;

namespace GS.Mounts.LocalServer.Com;

/// <summary>
/// The telescope driver's entries, as GSServer's Telescope.cs writes them: device Telescope, category Driver, the
/// member as .NET names it (get_Slewing, set_Tracking, PulseGuide) and GSServer's message and type.
/// </summary>
internal sealed class DriverRecords(IMonitor monitor, int slot, long instance)
{
    // Members whose reading or writing GSServer logs as something other than Data and Information.
    private static MonitorType ReadType(string member) => member switch
    {
        nameof(ITelescopeV4.Connected) => MonitorType.Debug,
        nameof(ITelescopeV4.Connecting) or nameof(ITelescopeV4.DeviceState) => MonitorType.Information,
        _ => MonitorType.Data
    };

    private static MonitorType WriteType(string member) =>
        member is nameof(ITelescopeV4.SideOfPier) or nameof(ITelescopeV4.RightAscensionRate)
            ? MonitorType.Data
            : MonitorType.Information;

    private static MonitorType MethodType(string member) =>
        member is nameof(ITelescopeV4.CanMoveAxis) or nameof(ITelescopeV4.AxisRates)
            ? MonitorType.Data
            : MonitorType.Information;

    /// <summary>Such an entry would be kept.</summary>
    public bool Wants(MonitorType type) =>
        monitor.Wants(MonitorDevice.Telescope, MonitorCategory.Driver, type);

    /// <summary>RightAscension or Declination as the mount holds it.</summary>
    public void Internal(string member, double value) => Write(MonitorType.Data, "get_" + member,
        "Internal|" + (member == nameof(ITelescopeV4.RightAscension)
            ? Sexagesimal.Hours(value)
            : Sexagesimal.Degrees(value)));

    /// <summary>An entry of the driver's.</summary>
    public void Write(MonitorType type, string method, string message)
    {
        if (monitor.Wants(MonitorDevice.Telescope, MonitorCategory.Driver, type))
            monitor.Log(MonitorDevice.Telescope, MonitorCategory.Driver, type, slot, message, method);
    }

    /// <summary>A write or a method, which GSServer logs before acting on it.</summary>
    public void Started(MemberKind kind, string member, string arguments)
    {
        switch (kind)
        {
            case MemberKind.Set:
                var value = member switch
                {
                    nameof(ITelescopeV4.TargetRightAscension) => Number(arguments, v => Sexagesimal.Hours(v)),
                    nameof(ITelescopeV4.TargetDeclination) => Number(arguments, v => Sexagesimal.Degrees(v)),
                    nameof(ITelescopeV4.Connected) => $"{arguments}|{instance}",
                    _ => arguments
                };
                Write(WriteType(member), "set_" + member, value);
                break;
            // Unpark is logged once it has happened; the two answers are logged with what they answer.
            case MemberKind.Method when member is not (nameof(ITelescopeV4.Unpark)
                or nameof(ITelescopeV4.CanMoveAxis) or nameof(ITelescopeV4.Dispose)):
                Write(MethodType(member), member, arguments.Length > 0 ? arguments : "Started");
                break;
        }
    }

    /// <summary>What was read, or a method's answer.</summary>
    public void Finished(MemberKind kind, string member, object? result)
    {
        if (kind == MemberKind.Method)
        {
            if (member == nameof(ITelescopeV4.Unpark)) Write(MonitorType.Information, member, "Finished");
            else if (member == nameof(ITelescopeV4.CanMoveAxis))
                Write(MonitorType.Data, member, Written(result));
            return;
        }
        if (kind != MemberKind.Get) return;
        var type = ReadType(member);
        if (!monitor.Wants(MonitorDevice.Telescope, MonitorCategory.Driver, type)) return;
        var message = member switch
        {
            nameof(ITelescopeV4.RightAscension) when result is double ra => "XForm|" + Sexagesimal.Hours(ra),
            nameof(ITelescopeV4.Declination) when result is double dec => "XForm|" + Sexagesimal.Degrees(dec),
            nameof(ITelescopeV4.SiderealTime) when result is double time => Sexagesimal.Hours(time, ":", 0),
            nameof(ITelescopeV4.SupportedActions) => "Started",
            nameof(ITelescopeV4.DeviceState) when result is IStateValueCollection state => State(state),
            // By its indexer, which counts from 1: enumerating would move the client's own enumerator.
            nameof(ITelescopeV4.TrackingRates) when result is ITrackingRates rates =>
                string.Join(",", Enumerable.Range(1, rates.Count).Select(i => rates[i])),
            _ => Written(result)
        };
        Write(type, "get_" + member, message);
    }

    /// <summary>A refusal, under the name of GSServer's check that would have made it.</summary>
    public void Failed(MemberKind kind, string member, Exception e, Exception cause)
    {
        var method = kind switch
        {
            MemberKind.Get => "get_" + member,
            MemberKind.Set => "set_" + member,
            _ => member
        };
        // GSServer logs every refused pulse under PulseGuide itself, which is where the log tools look.
        if (member == nameof(ITelescopeV4.PulseGuide)) Write(MonitorType.Warning, member, e.Message);
        switch (e)
        {
            case ASCOM.NotConnectedException:
                Write(MonitorType.Warning, "CheckConnected", $"{member}|{instance}|Not connected");
                break;
            case ParkedException:
                Write(MonitorType.Information, "CheckParked", member);
                break;
            case PropertyNotImplementedException:
                Write(MonitorType.Warning, "CheckCapability", $"{member}|{kind == MemberKind.Set}");
                break;
            case MethodNotImplementedException:
                Write(MonitorType.Warning, "CheckCapability", member);
                break;
            case InvalidValueException when cause is RangeException range:
                Write(MonitorType.Warning, "CheckRange", Range(kind, member, range));
                break;
            default:
                if (member != nameof(ITelescopeV4.PulseGuide)) Write(MonitorType.Warning, method, e.Message);
                break;
        }
    }

    // GSServer's columns: value|min|max|member, and for a method the name of the value too.
    private static string Range(MemberKind kind, string member, RangeException range)
    {
        var what = string.Create(CultureInfo.InvariantCulture,
            $"{range.Value}|{range.Minimum}|{range.Maximum}|{member}");
        if (kind != MemberKind.Method) return what;
        // GSServer writes this one in lower case for its alt-az slews alone.
        var name = range.ParamName == "Azimuth" && member.StartsWith("Slew", StringComparison.Ordinal)
            ? "azimuth"
            : range.ParamName;
        return $"{what}|{name}";
    }

    // GSServer's columns: Name-Value| for each, in this order.
    private static string State(IStateValueCollection state)
    {
        string[] order =
        [
            "Altitude", "AtHome", "AtPark", "Azimuth", "Declination", "IsPulseGuiding", "RightAscension",
            "SideOfPier", "SiderealTime", "Slewing", "Tracking", "UTCDate", "TimeStamp"
        ];
        var values = new Dictionary<string, object>();
        foreach (IStateValue value in state) values[value.Name] = value.Value;
        return string.Concat(order.Where(values.ContainsKey).Select(name => $"{name}-{Written(values[name])}|"));
    }

    private static string Written(object? value) =>
        value is DateTime time
            ? time.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture)
            : Convert.ToString(value, CultureInfo.InvariantCulture) ?? "";

    private static string Number(string text, Func<double, string> write) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? write(value) : text;
}
