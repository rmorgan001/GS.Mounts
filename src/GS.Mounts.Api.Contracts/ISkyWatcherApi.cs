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

namespace GS.Mounts.Api.Contracts
{
    /// <summary>A Sky-Watcher mount's own controls, beyond what every mount offers.</summary>
    [ComVisible(true), Guid(ApiIds.SkyWatcher), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    public interface ISkyWatcherApi
    {
        /// <summary>The motor controller's model, such as "EQ6-R".</summary>
        [DispId(1)] string ModelName { get; }

        /// <summary>The firmware version of an axis (1 or 2), such as "3.39".</summary>
        [DispId(2)] string FirmwareVersion(int axis);

        /// <summary>The firmware has the advanced command set.</summary>
        [DispId(3)] bool FirmwareHasAdvancedCommandSet { get; }

        /// <summary>The advanced command set is the one in use.</summary>
        [DispId(4)] bool AdvancedCommandSetInUse { get; }

        [DispId(5)] bool CanPPec { get; }
        [DispId(6)] bool CanDualEncoders { get; }
        [DispId(7)] bool CanFullCurrent { get; }
        [DispId(8)] bool CanPolarLed { get; }
        [DispId(9)] bool HasWifi { get; }

        /// <summary>Periodic error correction is on.</summary>
        [DispId(10)] bool PPecOn { get; }

        /// <summary>Turns pPEC on or off.</summary>
        [DispId(11)] void SetPPec(bool on);

        /// <summary>Starts or stops training pPEC.</summary>
        [DispId(12)] void SetPPecTraining(bool on);

        /// <summary>Turns the encoder of an axis (1 or 2) on or off.</summary>
        [DispId(13)] void SetEncoders(int axis, bool on);

        /// <summary>Full current at low speed on an axis (1 or 2).</summary>
        [DispId(14)] void SetFullCurrent(int axis, bool on);

        /// <summary>The polar-scope LED's brightness, 0 to 255.</summary>
        [DispId(15)] void SetPolarLedLevel(int level);

        /// <summary>The encoder count of an axis (1 or 2).</summary>
        [DispId(16)] long ReadEncoderCount(int axis);
    }
}
