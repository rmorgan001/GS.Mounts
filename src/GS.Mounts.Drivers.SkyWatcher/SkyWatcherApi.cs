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
using GS.Mounts.Core.Domain;

namespace GS.Mounts.Drivers.SkyWatcher;

/// <summary>The Sky-Watcher driver's own controls, for programs that reach the mount through its API.</summary>
[ComVisible(true), Guid("BB9F70EA-A065-4D47-82F1-96176EE5927A")]
[ClassInterface(ClassInterfaceType.None), ComDefaultInterface(typeof(ISkyWatcherApi))]
public sealed class SkyWatcherApi(SkyWatcherDriver driver) : DescribedObject, ISkyWatcherApi
{
    /// <inheritdoc />
    public string ModelName => driver.ReadMountInformation().Name;

    /// <inheritdoc />
    public string FirmwareVersion(int axis) => driver.FirmwareVersion(ToAxis(axis));

    /// <inheritdoc />
    public bool FirmwareHasAdvancedCommandSet => driver.SupportsAdvancedCommandSet;

    /// <inheritdoc />
    public bool AdvancedCommandSetInUse => driver.AdvancedInUse;

    /// <inheritdoc />
    public bool CanPPec => driver.CanPPec;

    /// <inheritdoc />
    public bool CanDualEncoders => driver.CanDualEncoders;

    /// <inheritdoc />
    public bool CanFullCurrent => driver.CanFullCurrent;

    /// <inheritdoc />
    public bool CanPolarLed => driver.CanPolarLed;

    /// <inheritdoc />
    public bool HasWifi => driver.HasWifi;

    /// <inheritdoc />
    public bool PPecOn => driver.PPecOn;

    /// <inheritdoc />
    public void SetPPec(bool on)
    {
        // Off is always allowed; on, the server may be correcting the same error itself.
        if (on) driver.ClientSwitchingOn?.Invoke();
        driver.SetPPec(on);
    }

    /// <inheritdoc />
    public void SetPPecTraining(bool on)
    {
        if (on) driver.ClientSwitchingOn?.Invoke();
        driver.SetPPecTraining(on);
    }

    /// <inheritdoc />
    public void SetEncoders(int axis, bool on) => driver.SetEncoders(ToAxis(axis), on);

    /// <inheritdoc />
    public void SetFullCurrent(int axis, bool on) => driver.SetFullCurrent(ToAxis(axis), on);

    /// <inheritdoc />
    public void SetPolarLedLevel(int level) => driver.SetPolarLedLevel(level);

    /// <inheritdoc />
    // The count is 24 bits, and scripts have no 64-bit integer.
    public int ReadEncoderCount(int axis) => checked((int)driver.ReadEncoderCount(ToAxis(axis)));

    private static Axis ToAxis(int axis) => axis switch
    {
        1 => Axis.Axis1,
        2 => Axis.Axis2,
        _ => throw new ArgumentOutOfRangeException(nameof(axis), axis, "The axes are 1 and 2")
    };
}
