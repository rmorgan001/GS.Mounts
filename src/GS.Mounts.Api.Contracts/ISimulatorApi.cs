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
    /// <summary>The simulated mount's faults and physics, changeable while it runs (spec section 9.3).</summary>
    [ComVisible(true), Guid(ApiIds.Simulator), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    public interface ISimulatorApi
    {
        [DispId(1)] double MissingTerminatorPercent { get; set; }
        [DispId(2)] double LatePercent { get; set; }
        [DispId(3)] double LateMilliseconds { get; set; }
        [DispId(4)] double GarbagePercent { get; set; }
        [DispId(5)] double PartialPercent { get; set; }
        [DispId(6)] double ErrorPercent { get; set; }
        [DispId(7)] double DropPercent { get; set; }
        [DispId(8)] double DropSeconds { get; set; }
        [DispId(9)] double LatencyMilliseconds { get; set; }
        [DispId(10)] double JitterMilliseconds { get; set; }

        /// <summary>Fastest axis rate in degrees per second.</summary>
        [DispId(11)] double MaximumRate { get; set; }

        /// <summary>Degrees per second squared.</summary>
        [DispId(12)] double Acceleration { get; set; }

        /// <summary>Index error in hour angle, arcseconds (pointing model spec section 15).</summary>
        [DispId(13)] double IndexHourAngleArcseconds { get; set; }

        /// <summary>Index error in declination, arcseconds.</summary>
        [DispId(14)] double IndexDeclinationArcseconds { get; set; }

        /// <summary>Cone error, arcseconds.</summary>
        [DispId(15)] double ConeArcseconds { get; set; }

        /// <summary>Non-perpendicularity of the axes, arcseconds.</summary>
        [DispId(16)] double NonPerpendicularArcseconds { get; set; }

        /// <summary>Polar azimuth error, arcseconds: positive puts the mount's pole east of the true pole.</summary>
        [DispId(17)] double PolarAzimuthArcseconds { get; set; }

        /// <summary>Polar elevation error, arcseconds: positive puts the mount's pole above the true pole.</summary>
        [DispId(18)] double PolarElevationArcseconds { get; set; }

        /// <summary>Flexure-like sag, arcseconds at the horizon.</summary>
        [DispId(19)] double FlexureArcseconds { get; set; }

        /// <summary>Refraction, arcseconds at 45 degrees altitude; 0 is no atmosphere.</summary>
        [DispId(20)] double RefractionArcseconds { get; set; }

        /// <summary>Loses power: the axes stop and each counter reads zero where its axis is.</summary>
        [DispId(21)] void LosePower();

        /// <summary>Moves an axis (1 or 2) by hand with its clutch released: the true angle jumps by degrees and the counter does not.</summary>
        [DispId(22)] void SlipClutch(int axis, double degrees);
    }
}
