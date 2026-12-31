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
using GS.Mounts.Abstractions.Link;
using GS.Mounts.Api.Contracts;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Pointing;

namespace GS.Mounts.LocalServer.Com;

[ComVisible(true), Guid(ComIds.ApiCapabilities)]
[ClassInterface(ClassInterfaceType.None), ComDefaultInterface(typeof(IMountApiCapabilities))]
public sealed class ApiCapabilities(MountCapabilities can, int alignmentMode, bool hasHomeSensor)
    : DescribedObject, IMountApiCapabilities
{
    public int AlignmentMode => alignmentMode;
    public bool HasHomeSensor => hasHomeSensor;
    public bool CanFindHome => can.CanFindHome;
    public bool CanPark => can.CanPark;
    public bool CanUnpark => can.CanUnpark;
    public bool CanSetPark => can.CanSetPark;
    public bool CanPulseGuide => can.CanPulseGuide;
    public bool CanSetGuideRates => can.CanSetGuideRates;
    public bool CanSetTracking => can.CanSetTracking;
    public bool CanSetRightAscensionRate => can.CanSetRightAscensionRate;
    public bool CanSetDeclinationRate => can.CanSetDeclinationRate;
    public bool CanSetPierSide => can.CanSetPierSide;
    public bool CanSlew => can.CanSlew;
    public bool CanSlewAsync => can.CanSlewAsync;
    public bool CanSlewAltAz => can.CanSlewAltAz;
    public bool CanSlewAltAzAsync => can.CanSlewAltAzAsync;
    public bool CanSync => can.CanSync;
    public bool CanSyncAltAz => can.CanSyncAltAz;
    public bool CanMoveAxis1 => can.CanMoveAxis1;
    public bool CanMoveAxis2 => can.CanMoveAxis2;
}

[ComVisible(true), Guid(ComIds.ApiSnapshot)]
[ClassInterface(ClassInterfaceType.None), ComDefaultInterface(typeof(IMountApiSnapshot))]
public sealed class ApiSnapshot(MountSnapshot state) : DescribedObject, IMountApiSnapshot
{
    public int Version => unchecked((int)state.Version);
    public DateTime SampleUtc => state.SampleUtc;
    public double SampleUncertaintyMs => state.SampleUncertaintyMs;
    public double Axis1Degrees => state.Axis1.Degrees;
    public double Axis2Degrees => state.Axis2.Degrees;
    public int Axis1Steps => checked((int)state.Axis1.Steps);
    public int Axis2Steps => checked((int)state.Axis2.Steps);
    public double Axis1Rate => state.Axis1.RateDegreesPerSecond;
    public double Axis2Rate => state.Axis2.RateDegreesPerSecond;
    public double RightAscension => state.RaDec.RightAscensionHours;
    public double Declination => state.RaDec.DeclinationDegrees;
    public double Altitude => state.AltAz.AltitudeDegrees;
    public double Azimuth => state.AltAz.AzimuthDegrees;
    public double SiderealTime => state.SiderealTimeHours;
    public int SideOfPier => (int)state.SideOfPier;
    public bool Tracking => state.Tracking;
    public int TrackingRate => (int)state.TrackingRate;
    public bool Slewing => state.Slew != SlewState.None;
    public bool AtPark => state.AtPark;
    public bool AtHome => state.AtHome;
    public bool IsPulseGuiding => state.IsPulseGuidingRa || state.IsPulseGuidingDec;
    public string LinkState => state.Link.ToString();
    public string FaultMessage => state.FaultMessage ?? "";
}

[ComVisible(true), Guid(ComIds.ApiPositions)]
[ClassInterface(ClassInterfaceType.None), ComDefaultInterface(typeof(IMountApiPositions))]
public sealed class ApiPositions(MountSnapshot state) : DescribedObject, IMountApiPositions
{
    public DateTime SampleUtc => state.SampleUtc;
    public double SampleUncertaintyMs => state.SampleUncertaintyMs;
    public double Axis1Degrees => state.Axis1.Degrees;
    public double Axis2Degrees => state.Axis2.Degrees;
}

[ComVisible(true), Guid(ComIds.ApiGotoSide)]
[ClassInterface(ClassInterfaceType.None), ComDefaultInterface(typeof(IMountApiGotoSide))]
public sealed class ApiGotoSide(SlewPreview preview, bool german) : DescribedObject, IMountApiGotoSide
{
    public int Side => (int)preview.Side;
    // Only a German mount has a side chosen for it.
    public string Reason => german ? preview.Reason?.ToString() ?? "" : "";
    public bool Guarded => german && preview.Guarded;
    public string Problem => preview.Problem ?? "";
}

[ComVisible(true), Guid(ComIds.ApiLaneStatistics)]
[ClassInterface(ClassInterfaceType.None), ComDefaultInterface(typeof(IMountApiLaneStatistics))]
public sealed class ApiLaneStatistics(LaneStatistics lane) : DescribedObject, IMountApiLaneStatistics
{
    public double AverageQueueWaitMs => lane.AverageQueueWait.TotalMilliseconds;
    public double MaximumQueueWaitMs => lane.MaximumQueueWait.TotalMilliseconds;
    public double AverageRoundTripMs => lane.AverageRoundTrip.TotalMilliseconds;
    public double Percentile95RoundTripMs => lane.Percentile95RoundTrip.TotalMilliseconds;
    public double MaximumRoundTripMs => lane.MaximumRoundTrip.TotalMilliseconds;
    public int Timeouts => (int)Math.Min(lane.Timeouts, int.MaxValue);
    public int Resyncs => (int)Math.Min(lane.Resyncs, int.MaxValue);
    public int Retries => (int)Math.Min(lane.Retries, int.MaxValue);
    public int LateReplies => (int)Math.Min(lane.LateReplies, int.MaxValue);
}

[ComVisible(true), Guid(ComIds.ApiLinkStatistics)]
[ClassInterface(ClassInterfaceType.None), ComDefaultInterface(typeof(IMountApiLinkStatistics))]
public sealed class ApiLinkStatistics(LinkStatistics statistics) : DescribedObject, IMountApiLinkStatistics
{
    public IMountApiLaneStatistics Express { get; } = new ApiLaneStatistics(statistics.Express);
    public IMountApiLaneStatistics Normal { get; } = new ApiLaneStatistics(statistics.Normal);
}
