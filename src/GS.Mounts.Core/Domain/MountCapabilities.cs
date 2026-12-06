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
namespace GS.Mounts.Core.Domain;

/// <summary>
/// What ITelescopeV4 reports through its Can properties. Everything is on unless a driver says otherwise.
/// </summary>
public sealed record MountCapabilities
{
    /// <summary>CanFindHome.</summary>
    public bool CanFindHome { get; init; } = true;

    /// <summary>CanPark.</summary>
    public bool CanPark { get; init; } = true;

    /// <summary>CanUnpark.</summary>
    public bool CanUnpark { get; init; } = true;

    /// <summary>CanSetPark.</summary>
    public bool CanSetPark { get; init; } = true;

    /// <summary>CanPulseGuide.</summary>
    public bool CanPulseGuide { get; init; } = true;

    /// <summary>CanSetGuideRates.</summary>
    public bool CanSetGuideRates { get; init; } = true;

    /// <summary>CanSetTracking.</summary>
    public bool CanSetTracking { get; init; } = true;

    /// <summary>CanSetRightAscensionRate.</summary>
    public bool CanSetRightAscensionRate { get; init; } = true;

    /// <summary>CanSetDeclinationRate.</summary>
    public bool CanSetDeclinationRate { get; init; } = true;

    /// <summary>CanSetPierSide.</summary>
    public bool CanSetPierSide { get; init; } = true;

    /// <summary>CanSlew.</summary>
    public bool CanSlew { get; init; } = true;

    /// <summary>CanSlewAsync.</summary>
    public bool CanSlewAsync { get; init; } = true;

    /// <summary>CanSlewAltAz.</summary>
    public bool CanSlewAltAz { get; init; } = true;

    /// <summary>CanSlewAltAzAsync.</summary>
    public bool CanSlewAltAzAsync { get; init; } = true;

    /// <summary>CanSync.</summary>
    public bool CanSync { get; init; } = true;

    /// <summary>CanSyncAltAz.</summary>
    public bool CanSyncAltAz { get; init; } = true;

    /// <summary>CanMoveAxis for the primary axis.</summary>
    public bool CanMoveAxis1 { get; init; } = true;

    /// <summary>CanMoveAxis for the secondary axis.</summary>
    public bool CanMoveAxis2 { get; init; } = true;

    /// <summary>
    /// What is left when this, which a driver reports, is limited by what a mount's setup allows: a Can is on only if
    /// both have it on.
    /// </summary>
    public MountCapabilities Limited(MountCapabilities allowed) => this with
    {
        CanFindHome = CanFindHome && allowed.CanFindHome,
        CanPark = CanPark && allowed.CanPark,
        CanUnpark = CanUnpark && allowed.CanUnpark,
        CanSetPark = CanSetPark && allowed.CanSetPark,
        CanPulseGuide = CanPulseGuide && allowed.CanPulseGuide,
        CanSetGuideRates = CanSetGuideRates && allowed.CanSetGuideRates,
        CanSetTracking = CanSetTracking && allowed.CanSetTracking,
        CanSetRightAscensionRate = CanSetRightAscensionRate && allowed.CanSetRightAscensionRate,
        CanSetDeclinationRate = CanSetDeclinationRate && allowed.CanSetDeclinationRate,
        CanSetPierSide = CanSetPierSide && allowed.CanSetPierSide,
        CanSlew = CanSlew && allowed.CanSlew,
        CanSlewAsync = CanSlewAsync && allowed.CanSlewAsync,
        CanSlewAltAz = CanSlewAltAz && allowed.CanSlewAltAz,
        CanSlewAltAzAsync = CanSlewAltAzAsync && allowed.CanSlewAltAzAsync,
        CanSync = CanSync && allowed.CanSync,
        CanSyncAltAz = CanSyncAltAz && allowed.CanSyncAltAz,
        CanMoveAxis1 = CanMoveAxis1 && allowed.CanMoveAxis1,
        CanMoveAxis2 = CanMoveAxis2 && allowed.CanMoveAxis2
    };
}
