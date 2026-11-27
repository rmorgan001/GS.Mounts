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

[ComVisible(true), Guid("F3D3E36E-2CCA-4B10-A47D-CB1A7B42DC48")]
[ClassInterface(ClassInterfaceType.None), ComDefaultInterface(typeof(IAxisRates))]
public sealed class EmptyAxisRates : IAxisRates
{
    public int Count => 0;
    public IRate this[int index] => throw new InvalidValueException($"No axis rate {index}");
    public IEnumerator GetEnumerator() => Array.Empty<IRate>().GetEnumerator();
    public void Dispose() { }
}

[ComVisible(true), Guid("0AD6507B-4718-42A5-A92D-E146A2B98BFC")]
[ClassInterface(ClassInterfaceType.None), ComDefaultInterface(typeof(ITrackingRates))]
public sealed class SiderealOnly : ITrackingRates
{
    private static readonly DriveRates[] Rates = [DriveRates.driveSidereal];
    public int Count => Rates.Length;
    public DriveRates this[int index] =>
        index >= 1 && index <= Rates.Length ? Rates[index - 1] : throw new InvalidValueException($"No tracking rate {index}");
    public IEnumerator GetEnumerator() => Rates.GetEnumerator();
    public void Dispose() { }
}
