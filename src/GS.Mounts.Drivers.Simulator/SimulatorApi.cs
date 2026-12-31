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
using System.Runtime.InteropServices;
using GS.Mounts.Abstractions.Com;
using GS.Mounts.Api.Contracts;

namespace GS.Mounts.Drivers.Simulator;

/// <summary>Changes a simulated mount while it runs. The changes last until the slot's settings change.</summary>
[ComVisible(true), Guid("2C260DF6-33CE-4AEC-B36D-14DCC711E9F1")]
[ClassInterface(ClassInterfaceType.None), ComDefaultInterface(typeof(ISimulatorApi))]
public sealed class SimulatorApi(SimulatorSettings settings, VirtualController? controller = null)
    : DescribedObject, ISimulatorApi
{
    private SimulatorFaults Faults => settings.Faults;

    private SimulatedPointingErrors Errors => settings.PointingErrors;

    /// <inheritdoc />
    public double IndexHourAngleArcseconds { get => Errors.IndexHourAngleArcseconds; set => Errors.IndexHourAngleArcseconds = Finite(value); }

    /// <inheritdoc />
    public double IndexDeclinationArcseconds { get => Errors.IndexDeclinationArcseconds; set => Errors.IndexDeclinationArcseconds = Finite(value); }

    /// <inheritdoc />
    public double ConeArcseconds { get => Errors.ConeArcseconds; set => Errors.ConeArcseconds = Finite(value); }

    /// <inheritdoc />
    public double NonPerpendicularArcseconds { get => Errors.NonPerpendicularArcseconds; set => Errors.NonPerpendicularArcseconds = Finite(value); }

    /// <inheritdoc />
    public double PolarAzimuthArcseconds { get => Errors.PolarAzimuthArcseconds; set => Errors.PolarAzimuthArcseconds = Finite(value); }

    /// <inheritdoc />
    public double PolarElevationArcseconds { get => Errors.PolarElevationArcseconds; set => Errors.PolarElevationArcseconds = Finite(value); }

    /// <inheritdoc />
    public double FlexureArcseconds { get => Errors.FlexureArcseconds; set => Errors.FlexureArcseconds = Finite(value); }

    /// <inheritdoc />
    public double RefractionArcseconds { get => Errors.RefractionArcseconds; set => Errors.RefractionArcseconds = NotNegative(value); }

    /// <inheritdoc />
    public void LosePower() => (controller ?? throw new InvalidOperationException("The simulated mount is not running")).LosePower();

    /// <inheritdoc />
    public void SlipClutch(int axis, double degrees) =>
        (controller ?? throw new InvalidOperationException("The simulated mount is not running")).SlipClutch(axis, Finite(degrees));

    private static double Finite(double value) => double.IsFinite(value)
        ? value
        : throw new ArgumentOutOfRangeException(nameof(value), value, "The value must be a finite number");

    /// <inheritdoc />
    public double MissingTerminatorPercent
    {
        get => Faults.MissingTerminatorPercent;
        set => Faults.MissingTerminatorPercent = Percent(value);
    }

    /// <inheritdoc />
    public double LatePercent { get => Faults.LatePercent; set => Faults.LatePercent = Percent(value); }

    /// <inheritdoc />
    public double LateMilliseconds
    {
        get => Faults.LateMilliseconds;
        set => Faults.LateMilliseconds = NotNegative(value);
    }

    /// <inheritdoc />
    public double GarbagePercent { get => Faults.GarbagePercent; set => Faults.GarbagePercent = Percent(value); }

    /// <inheritdoc />
    public double PartialPercent { get => Faults.PartialPercent; set => Faults.PartialPercent = Percent(value); }

    /// <inheritdoc />
    public double ErrorPercent { get => Faults.ErrorPercent; set => Faults.ErrorPercent = Percent(value); }

    /// <inheritdoc />
    public double DropPercent { get => Faults.DropPercent; set => Faults.DropPercent = Percent(value); }

    /// <inheritdoc />
    public double DropSeconds { get => Faults.DropSeconds; set => Faults.DropSeconds = NotNegative(value); }

    /// <inheritdoc />
    public double LatencyMilliseconds
    {
        get => settings.LatencyMilliseconds;
        set => settings.LatencyMilliseconds = NotNegative(value);
    }

    /// <inheritdoc />
    public double JitterMilliseconds
    {
        get => settings.JitterMilliseconds;
        set => settings.JitterMilliseconds = NotNegative(value);
    }

    /// <inheritdoc />
    public double MaximumRate { get => settings.MaximumRate; set => settings.MaximumRate = Positive(value); }

    /// <inheritdoc />
    public double Acceleration { get => settings.Acceleration; set => settings.Acceleration = Positive(value); }

    private static double Percent(double value) => value is >= 0 and <= 100
        ? value
        : throw new ArgumentOutOfRangeException(nameof(value), value, "A percentage is 0 to 100");

    private static double NotNegative(double value) => value >= 0 && double.IsFinite(value)
        ? value
        : throw new ArgumentOutOfRangeException(nameof(value), value, "The value cannot be negative");

    private static double Positive(double value) => value > 0 && double.IsFinite(value)
        ? value
        : throw new ArgumentOutOfRangeException(nameof(value), value, "The value must be above zero");
}
