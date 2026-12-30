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
    /// <summary>
    /// Low-level access to one slot's mount, through the same pipeline and state as ASCOM clients (spec section 12).
    /// Axes are numbered 1 (RA or azimuth) and 2 (declination or altitude); angles are mount angles in degrees.
    /// </summary>
    [ComVisible(true), Guid(ApiIds.MountApi), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    public interface IMountApi
    {
        [DispId(1)] int Slot { get; }
        [DispId(2)] string DriverId { get; }
        [DispId(3)] string DisplayName { get; }
        [DispId(4)] IMountApiCapabilities Capabilities { get; }
        [DispId(5)] bool IsConnected { get; }

        /// <summary>Shared, ApiExclusive or AscomOnly. Under AscomOnly this API can only read.</summary>
        [DispId(6)] string ControlMode { get; }

        [DispId(7)] void Connect();
        [DispId(8)] void Disconnect();

        [DispId(10)] double GetAxisPosition(int axis);
        [DispId(11)] int GetAxisSteps(int axis);

        /// <summary>Moves an axis at a rate until stopped, within the limits. Zero stops it.</summary>
        [DispId(12)] void AxisSlew(int axis, double degreesPerSecond);

        /// <summary>Stops an axis, ending any slew and switching tracking off.</summary>
        [DispId(13)] void AxisStop(int axis);

        /// <summary>The same without deceleration.</summary>
        [DispId(14)] void AxisStopInstant(int axis);

        /// <summary>Starts a move of a number of steps, within the limits. Tracking goes off.</summary>
        [DispId(15)] void AxisMoveSteps(int axis, int steps);

        /// <summary>Starts a move to a mount angle, within the limits. Tracking goes off.</summary>
        [DispId(16)] void AxisGoTo(int axis, double degrees);

        /// <summary>Adds a rate in degrees per second to an axis for a time.</summary>
        [DispId(17)] void AxisPulse(int axis, double guideRate, int milliseconds);

        [DispId(20)] IMountApiSnapshot GetSnapshot();

        /// <summary>Both positions, measured now.</summary>
        [DispId(21)] IMountApiPositions GetPositionsAndTime();

        [DispId(30)] IMountApiLinkStatistics GetLinkStatistics();

        /// <summary>The present fault, or the last failed motion, or an empty string.</summary>
        [DispId(31)] string GetLastFault();

        /// <summary>
        /// Sends text to the mount as it is and returns the reply without its terminator. Refused unless the slot
        /// allows raw commands. An expected length of zero accepts any length. Limits are not applied.
        /// </summary>
        [DispId(40)] string SendRaw(string payload, int expectedLength, string terminator);

        /// <summary>The driver's own API object, such as <see cref="ISimulatorApi"/>, or null.</summary>
        [DispId(50)] object Extension { get; }

        // Members are added here, at the end, whatever their number: programs built before find the others by place.

        /// <summary>
        /// The side of the pier a slew to these coordinates would end on now and why, or why it would be refused.
        /// Nothing moves. The coordinates are read as an ASCOM slew's are.
        /// </summary>
        [DispId(22)] IMountApiGotoSide GetGotoSide(double rightAscensionHours, double declinationDegrees);
    }
}
