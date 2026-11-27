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
using System.Collections;
using System.Runtime.InteropServices;
using ASCOM;
using ASCOM.DeviceInterface;

namespace GS.Mounts.LocalServer.Com;

/// <summary>A range of move-axis rates in degrees per second.</summary>
[ComVisible(true), Guid(ComIds.Rate)]
[ClassInterface(ClassInterfaceType.None), ComDefaultInterface(typeof(IRate))]
public sealed class Rate(double minimum, double maximum) : IRate
{
    public double Minimum { get; set; } = minimum;
    public double Maximum { get; set; } = maximum;

    public void Dispose()
    {
    }
}

/// <summary>The rates of one axis, indexed from 1; empty for an axis that cannot be moved.</summary>
[ComVisible(true), Guid(ComIds.AxisRates)]
[ClassInterface(ClassInterfaceType.None), ComDefaultInterface(typeof(IAxisRates))]
public sealed class AxisRates(params IRate[] rates) : IAxisRates
{
    public int Count => rates.Length;

    public IRate this[int index] => index >= 1 && index <= rates.Length
        ? rates[index - 1]
        : throw new InvalidValueException($"No axis rate {index}");

    public IEnumerator GetEnumerator() => rates.GetEnumerator();

    public void Dispose()
    {
    }
}

/// <summary>The tracking rates, indexed from 1.</summary>
[ComVisible(true), Guid(ComIds.TrackingRates)]
[ClassInterface(ClassInterfaceType.None), ComDefaultInterface(typeof(ITrackingRates))]
public sealed class TrackingRates : ITrackingRates
{
    private static readonly DriveRates[] All =
        [DriveRates.driveSidereal, DriveRates.driveLunar, DriveRates.driveSolar, DriveRates.driveKing];

    public int Count => All.Length;

    public DriveRates this[int index] => index >= 1 && index <= All.Length
        ? All[index - 1]
        : throw new InvalidValueException($"No tracking rate {index}");

    public IEnumerator GetEnumerator() => All.GetEnumerator();

    public void Dispose()
    {
    }
}
