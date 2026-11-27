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
using GS.Mounts.Abstractions.Timing;

namespace GS.Mounts.Drivers.Simulator;

/// <summary>
/// The physics of one simulated mount, speaking the GSServer simulator's commands (spec section 9.3).
/// Positions are computed from clock time; nothing runs in the background.
/// </summary>
public sealed class VirtualController(IMountClock clock, SimulatorSettings settings)
{
    private readonly Lock _gate = new();
    private readonly VirtualAxis[] _axes = [new(), new()];
    private long _time = clock.GetTimestamp();

    /// <summary>
    /// Runs one command as received at a clock timestamp and returns its reply without a terminator:
    /// <c>=value</c>, or <c>!0</c> for an unknown command and <c>!1</c> for bad parameters.
    /// </summary>
    public string Execute(string command, long receivedAt)
    {
        lock (_gate)
        {
            Advance(receivedAt);
            var parts = command.Trim().ToLowerInvariant().Split('|');
            return parts[0] switch
            {
                "mountname" => "=SimScope",
                "mountversion" => "=0100",
                "getrevsteps" or "spr" => $"={settings.StepsPerRevolution}",
                "initialize" or "shutdown" => "=ok",
                "steps" => Axis(parts, a => $"={(long)Math.Round(a.Position * settings.StepsPerRevolution / 360)}"),
                "degrees" => Axis(parts, a => "=" + a.Position.ToString("R", CultureInfo.InvariantCulture)),
                "axisstatus" => Axis(parts, a => $"={a.Slewing}|{a.Stopped}|{a.Forward}"),
                "tracking" => Value(parts, (a, v) => a.Tracking = Limit(v)),
                "pulse" => Value(parts, (a, v) => a.Pulse = Limit(v)),
                "moveaxisrate" => Value(parts, (a, v) => a.MoveRate = Limit(v)),
                "slew" => Value(parts, (a, v) => a.SlewRate = Limit(v)),
                "radecrate" => Value(parts, (a, v) => a.OffsetRate = Limit(v)),
                "setdegrees" => Value(parts, (a, v) => a.Redefine(v)),
                "gototarget" => Value(parts, (a, v) => a.GoTo(v, settings.MaximumRate, settings.Acceleration)),
                "stop" => Axis(parts, a =>
                {
                    var instant = parts.Length > 2 && parts[2] == "true";
                    a.Stop(instant, settings.Acceleration);
                    return "=ok";
                }),
                _ => "!0"
            };
        }
    }

    private void Advance(long to)
    {
        if (to <= _time) return;
        var seconds = clock.GetElapsedTime(_time, to).TotalSeconds;
        foreach (var axis in _axes) axis.Advance(seconds);
        _time = to;
    }

    private double Limit(double rate) => Math.Clamp(rate, -settings.MaximumRate, settings.MaximumRate);

    private string Axis(string[] parts, Func<VirtualAxis, string> action) =>
        parts.Length > 1 && parts[1] is "1" or "2" or "axis1" or "axis2"
            ? action(_axes[parts[1][^1] - '1'])
            : "!1";

    private string Value(string[] parts, Action<VirtualAxis, double> apply) => Axis(parts, axis =>
    {
        if (parts.Length < 3
            || !double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
            || !double.IsFinite(value))
            return "!1";
        apply(axis, value);
        return "=ok";
    });
}
