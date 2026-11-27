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
using GS.Mounts.Abstractions.Settings;

namespace GS.Mounts.Drivers.Simulator;

/// <summary>Faults the simulated connection injects. All are off by default and can change while running.</summary>
public sealed class SimulatorFaults
{
    /// <summary>Replies sent without their terminator.</summary>
    public double MissingTerminatorPercent { get; set; }

    /// <summary>Replies delayed by <see cref="LateMilliseconds"/>.</summary>
    public double LatePercent { get; set; }

    /// <summary>Delay of a late reply.</summary>
    public double LateMilliseconds { get; set; } = 100;

    /// <summary>Replies replaced by noise.</summary>
    public double GarbagePercent { get; set; }

    /// <summary>Replies cut short.</summary>
    public double PartialPercent { get; set; }

    /// <summary>Commands answered with an error.</summary>
    public double ErrorPercent { get; set; }

    /// <summary>Commands that begin a period of silence.</summary>
    public double DropPercent { get; set; }

    /// <summary>Length of that silence.</summary>
    public double DropSeconds { get; set; } = 1;
}

/// <summary>Settings of one simulated mount (spec section 9.3).</summary>
public sealed record SimulatorSettings
{
    /// <summary>Steps for one turn of either axis; the GSServer simulator's value.</summary>
    public long StepsPerRevolution { get; init; } = 12_960_000;

    /// <summary>Fastest axis rate in degrees per second.</summary>
    public double MaximumRate { get; init; } = 4;

    /// <summary>Acceleration of a slew in degrees per second squared.</summary>
    public double Acceleration { get; init; } = 2;

    /// <summary>Simulated serial speed.</summary>
    public int BaudRate { get; init; } = 115200;

    /// <summary>Time the controller takes to answer.</summary>
    public double LatencyMilliseconds { get; init; } = 2;

    /// <summary>Random variation of that time, either way.</summary>
    public double JitterMilliseconds { get; init; } = 1;

    /// <summary>Injected faults.</summary>
    public SimulatorFaults Faults { get; init; } = new();

    /// <summary>Time a number of bytes takes on the line: ten bits each.</summary>
    public TimeSpan WireTime(int bytes) => TimeSpan.FromSeconds(bytes * 10.0 / BaudRate);

    /// <summary>The settings of a slot, with defaults for whatever it does not say.</summary>
    public static SimulatorSettings From(SlotSettings slot)
    {
        var settings = slot.DriverSettings.Deserialize<SimulatorSettings>(JsonSerializerOptions.Web)!;
        return slot.Transport is { } transport ? settings with { BaudRate = transport.BaudRate } : settings;
    }
}
