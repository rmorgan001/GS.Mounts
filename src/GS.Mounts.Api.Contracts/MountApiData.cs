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
using System;
using System.Runtime.InteropServices;

namespace GS.Mounts.Api.Contracts
{
    /// <summary>What a mount offers.</summary>
    [ComVisible(true), Guid(ApiIds.Capabilities), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    public interface IMountApiCapabilities
    {
        [DispId(1)] int AlignmentMode { get; }
        [DispId(2)] bool HasHomeSensor { get; }
        [DispId(3)] bool CanFindHome { get; }
        [DispId(4)] bool CanPark { get; }
        [DispId(5)] bool CanUnpark { get; }
        [DispId(6)] bool CanSetPark { get; }
        [DispId(7)] bool CanPulseGuide { get; }
        [DispId(8)] bool CanSetGuideRates { get; }
        [DispId(9)] bool CanSetTracking { get; }
        [DispId(10)] bool CanSetRightAscensionRate { get; }
        [DispId(11)] bool CanSetDeclinationRate { get; }
        [DispId(12)] bool CanSetPierSide { get; }
        [DispId(13)] bool CanSlew { get; }
        [DispId(14)] bool CanSlewAsync { get; }
        [DispId(15)] bool CanSlewAltAz { get; }
        [DispId(16)] bool CanSlewAltAzAsync { get; }
        [DispId(17)] bool CanSync { get; }
        [DispId(18)] bool CanSyncAltAz { get; }
        [DispId(19)] bool CanMoveAxis1 { get; }
        [DispId(20)] bool CanMoveAxis2 { get; }
    }

    /// <summary>The state of a mount at one moment.</summary>
    [ComVisible(true), Guid(ApiIds.Snapshot), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    public interface IMountApiSnapshot
    {
        [DispId(1)] int Version { get; }
        [DispId(2)] DateTime SampleUtc { get; }
        [DispId(3)] double SampleUncertaintyMs { get; }
        [DispId(4)] double Axis1Degrees { get; }
        [DispId(5)] double Axis2Degrees { get; }
        [DispId(6)] int Axis1Steps { get; }
        [DispId(7)] int Axis2Steps { get; }
        [DispId(8)] double Axis1Rate { get; }
        [DispId(9)] double Axis2Rate { get; }
        [DispId(10)] double RightAscension { get; }
        [DispId(11)] double Declination { get; }
        [DispId(12)] double Altitude { get; }
        [DispId(13)] double Azimuth { get; }
        [DispId(14)] double SiderealTime { get; }
        [DispId(15)] int SideOfPier { get; }
        [DispId(16)] bool Tracking { get; }
        [DispId(17)] int TrackingRate { get; }
        [DispId(18)] bool Slewing { get; }
        [DispId(19)] bool AtPark { get; }
        [DispId(20)] bool AtHome { get; }
        [DispId(21)] bool IsPulseGuiding { get; }
        [DispId(22)] string LinkState { get; }
        [DispId(23)] string FaultMessage { get; }
    }

    /// <summary>Both axis positions and when they were measured.</summary>
    [ComVisible(true), Guid(ApiIds.Positions), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    public interface IMountApiPositions
    {
        [DispId(1)] DateTime SampleUtc { get; }
        [DispId(2)] double SampleUncertaintyMs { get; }
        [DispId(3)] double Axis1Degrees { get; }
        [DispId(4)] double Axis2Degrees { get; }
    }

    /// <summary>Where a slew would end, asked without making it.</summary>
    [ComVisible(true), Guid(ApiIds.GotoSide), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    public interface IMountApiGotoSide
    {
        /// <summary>
        /// As ASCOM's PierSide: 0 east, 1 west, -1 when the slew would be refused or the mount has no sides.
        /// </summary>
        [DispId(1)] int Side { get; }

        /// <summary>
        /// Why that side, in the words of the session log's GotoSideDecision line, such as KeepCurrent. OutsideLimits
        /// is no refusal: the target is outside the hour angle limits, where only one side can reach it. Empty when
        /// the slew would be refused, and always for a mount that is not German equatorial, which has no choice.
        /// </summary>
        [DispId(2)] string Reason { get; }

        /// <summary>
        /// The side was changed because the other would reach the meridian limit too soon. Never so for a mount that is
        /// not German equatorial.
        /// </summary>
        [DispId(3)] bool Guarded { get; }

        /// <summary>Why the slew would be refused, or an empty string.</summary>
        [DispId(4)] string Problem { get; }
    }

    /// <summary>Counters of one lane of the link.</summary>
    [ComVisible(true), Guid(ApiIds.LaneStatistics), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    public interface IMountApiLaneStatistics
    {
        [DispId(1)] double AverageQueueWaitMs { get; }
        [DispId(2)] double MaximumQueueWaitMs { get; }
        [DispId(3)] double AverageRoundTripMs { get; }
        [DispId(4)] double Percentile95RoundTripMs { get; }
        [DispId(5)] double MaximumRoundTripMs { get; }
        [DispId(6)] int Timeouts { get; }
        [DispId(7)] int Resyncs { get; }
        [DispId(8)] int Retries { get; }
        [DispId(9)] int LateReplies { get; }
    }

    /// <summary>Counters of both lanes.</summary>
    [ComVisible(true), Guid(ApiIds.LinkStatistics), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    public interface IMountApiLinkStatistics
    {
        [DispId(1)] IMountApiLaneStatistics Express { get; }
        [DispId(2)] IMountApiLaneStatistics Normal { get; }
    }
}
