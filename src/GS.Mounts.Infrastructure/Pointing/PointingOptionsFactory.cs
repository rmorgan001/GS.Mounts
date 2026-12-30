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
using GS.Mounts.Abstractions;
using GS.Mounts.Abstractions.Drivers;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Pointing;
using GS.Mounts.Infrastructure.Settings;

namespace GS.Mounts.Infrastructure.Pointing;

/// <summary>Builds what a pointing layer works from out of a slot's settings.</summary>
public static class PointingOptionsFactory
{
    // What a slot with no limits saved has.
    private static readonly LimitSettings Unchosen = new();

    /// <summary>The options of a slot for a mount of a type and capabilities, which come from its driver.</summary>
    /// <exception cref="SettingsException">The slot has no observing site.</exception>
    public static PointingOptions From(
        SlotSettings slot, AlignmentMode mode, MountCapabilities capabilities, AxisSpeed? speed = null,
        bool northernDeclinationMirrored = false)
    {
        var site = slot.Site?.Custom?.ToObservingSite()
                   ?? throw new SettingsException($"{SlotLabel.ChooserName(slot.Slot)} has no observing site \u2014 open Setup");
        var limits = slot.Limits ?? Unchosen;
        var geometry = Travel(new GeometryOptions(mode, site.LatitudeDegrees)
        {
            NorthernDeclinationMirrored = northernDeclinationMirrored,
            HourAngleLimitEastDegrees = limits.HourAngleLimitEastDegrees,
            HourAngleLimitWestDegrees = limits.HourAngleLimitWestDegrees,
            GotoSideNearMeridian = limits.GotoSideNearMeridian,
            KeepSideMaxMoveDegrees = limits.KeepSideMaxMoveDegrees
        }, slot.AxisTravel);
        var axes = new AxisGeometry(geometry);
        // By the type the driver reports, which the saved one may not agree with.
        var usualPark = DefaultPositions.Park(axes);
        var options = new PointingOptions
        {
            Geometry = geometry,
            Site = site,
            Capabilities = capabilities.Limited(slot.Can),
            HomePosition = slot.HomePosition ?? DefaultPositions.Home(axes),
            ParkPosition = DefaultPark.Find(slot.Park, slot.Park.Name, usualPark) ?? usualPark,
            AtPark = slot.Park.AtPark,
            TrackAfterUnpark = slot.Park.TrackAfterUnpark,
            SyncLimitDegrees = slot.SyncLimitDegrees,
            NoSyncPastMeridian = slot.NoSyncPastMeridian,
            // -90 degrees is the setting for no horizon limit.
            MinimumAltitudeDegrees = slot.Limits?.MinimumAltitudeDegrees is > -90 and var lowest ? lowest : null,
            EquatorialSystem = slot.EquatorialSystem,
            Refraction = slot.Refraction,
            BaseRates = slot.BaseRates
        };
        // How long a slew may take, and how fast an axis may be told to go.
        if (speed is not null)
        {
            options = options with
            {
                MaximumAxisRate = speed.MaximumDegreesPerSecond,
                Slew = options.Slew with
                {
                    RateDegreesPerSecond = speed.MaximumDegreesPerSecond,
                    AccelerationDegreesPerSecondSquared = speed.AccelerationDegreesPerSecondSquared
                }
            };
        }
        var actions = slot.LimitActions;
        // A position deleted since it was chosen leaves the mount only stopping, as GSServer does.
        LimitPark? Park(string? name) => name is not null && DefaultPark.Find(slot.Park, name, usualPark) is { } at
            ? new LimitPark(DefaultPark.Is(name) ? DefaultPark.Name : name, at, Usual: DefaultPark.Is(name))
            : null;
        options = options with
        {
            DecBacklashSteps = slot.DecBacklashSteps,
            AltAzInterval = TimeSpan.FromMilliseconds(slot.AltAzIntervalMs),
            MinPulseRaMilliseconds = slot.MinPulseRaMs,
            MinPulseDecMilliseconds = slot.MinPulseDecMs,
            RaTrackingOffset = slot.RaTrackingOffset,
            Slew = options.Slew with { PrecisionDegrees = slot.GotoPrecisionDegrees },
            LimitsOn = actions.On,
            TrackingLimitDegrees = actions.TrackingLimitDegrees,
            TrackingLimitMarginMinutes = actions.TrackingLimitMarginMinutes,
            MeridianAction = actions.Meridian,
            MeridianPark = Park(actions.MeridianPark),
            HorizonAction = actions.Horizon,
            HorizonPark = Park(actions.HorizonPark),
            HorizonLimitsSlews = actions.HorizonLimitsSlews
        };
        return slot.GuideRates is { } rates
            ? options with
            {
                GuideRateRightAscensionDegreesPerSecond = rates.RightAscensionDegreesPerSecond,
                GuideRateDeclinationDegreesPerSecond = rates.DeclinationDegreesPerSecond
            }
            : options;
    }

    // A slot that saves no axis travel has GSServer's profile values for its mount type.
    private static GeometryOptions Travel(GeometryOptions geometry, AxisTravelSettings? saved)
    {
        if (saved is not null)
        {
            return geometry with
            {
                AxisLimitXDegrees = saved.Axis1Degrees,
                LowerLimitYDegrees = saved.Axis2LowerDegrees,
                UpperLimitYDegrees = saved.Axis2UpperDegrees
            };
        }
        return geometry.Mode == AlignmentMode.Polar
            ? geometry with { AxisLimitXDegrees = 115, LowerLimitYDegrees = -90, UpperLimitYDegrees = 90 }
            : geometry;
    }
}
