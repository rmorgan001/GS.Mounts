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
using GS.Mounts.Core.Pointing;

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
    /// <summary>Mechanical arrangement.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter<AlignmentMode>))]
    public AlignmentMode MountType { get; init; } = AlignmentMode.GermanPolar;

    /// <summary>
    /// Features offered, for tests that exercise the unsupported path. Setup shows any saved from an earlier build in the
    /// Can section and drops them when the page is saved.
    /// </summary>
    public MountCapabilities Capabilities { get; init; } = new();


    /// <summary>The mount has home sensors.</summary>
    public bool HomeSensor { get; init; } = true;

    /// <summary>Where the sensors are, as true axis angles; null puts them at the home position.</summary>
    public AxisPosition? HomeSensorPosition { get; init; }

    /// <summary>Where the axes really are when the mount is switched on; null is at the sensors.</summary>
    public AxisPosition? PowerOnPosition { get; init; }

    /// <summary>Site latitude, which a fork's home position depends on. Taken from the slot.</summary>
    public double LatitudeDegrees { get; init; } = 51.5;

    /// <summary>Where the sensors are.</summary>
    [JsonIgnore]
    public AxisPosition SensorPosition => HomeSensorPosition
        ?? DefaultPositions.Home(new AxisGeometry(new GeometryOptions(MountType, LatitudeDegrees)));

    /// <summary>Steps for one turn of either axis; the GSServer simulator's value.</summary>
    public long StepsPerRevolution { get; init; } = 12_960_000;

    /// <summary>Fastest axis rate in degrees per second.</summary>
    public double MaximumRate { get; set; } = 4;

    /// <summary>Acceleration of a slew in degrees per second squared.</summary>
    public double Acceleration { get; set; } = 2;

    /// <summary>Simulated serial speed.</summary>
    public int BaudRate { get; init; } = 115200;

    /// <summary>Time the controller takes to answer.</summary>
    public double LatencyMilliseconds { get; set; } = 2;

    /// <summary>Random variation of that time, either way.</summary>
    public double JitterMilliseconds { get; set; } = 1;

    /// <summary>
    /// The simulated worm's periodic error at its own frequency, ± arcseconds; its second and third harmonics are a
    /// third and an eighth of it. 0 makes a perfect worm.
    /// </summary>
    public double PeriodicErrorArcseconds { get; init; } = 10;

    /// <summary>
    /// Seconds the simulated worm takes to turn once while tracking, to try periodic error correction quickly; 0 keeps
    /// GSServer's simulator's worm of 64800 steps, about 431 seconds. Less than 20 is taken as 20, the shortest turn a
    /// capture can fit a curve to.
    /// </summary>
    public double WormPeriodSeconds { get; init; }

    /// <summary>The worm's steps for one turn, as the controller reports them.</summary>
    [JsonIgnore]
    public double WormSteps => WormPeriodSeconds > 0
        ? Math.Round(StepsPerRevolution * Math.Max(20, WormPeriodSeconds) / 86164.0905, 3)
        : 64_800;

    /// <summary>Injected faults.</summary>
    public SimulatorFaults Faults { get; init; } = new();

    /// <summary>Pointing errors of the simulated mount, for the pointing model's tests; all zero by default.</summary>
    public SimulatedPointingErrors PointingErrors { get; init; } = new();

    /// <summary>Time a number of bytes takes on the line: ten bits each.</summary>
    public TimeSpan WireTime(int bytes) => TimeSpan.FromSeconds(bytes * 10.0 / BaudRate);

    /// <summary>The settings of a slot, with defaults for whatever it does not say.</summary>
    public static SimulatorSettings From(SlotSettings slot)
    {
        var settings = slot.DriverSettings.Deserialize<SimulatorSettings>(JsonSerializerOptions.Web)!;
        if (slot.Site?.Custom is { } site) settings = settings with { LatitudeDegrees = site.LatitudeDeg };
        return slot.Transport is { } transport ? settings with { BaudRate = transport.Baud } : settings;
    }
}
