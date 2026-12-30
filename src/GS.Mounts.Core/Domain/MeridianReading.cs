/* Copyright(C) 2019-2026 Rob Morgan (robert.morgan.e@gmail.com). Licensed under the GNU GPL v3 or later. */
namespace GS.Mounts.Core.Domain;

/// <summary>A German equatorial mount set against its hour angle limits.</summary>
/// <param name="HourAngleHours">Where it points, hours west of the meridian, -12 to 12.</param>
/// <param name="EastDegrees">The limit east of the meridian.</param>
/// <param name="WestDegrees">The limit west of the meridian.</param>
/// <param name="SecondsLeft">Time until tracking reaches the limit, or what is allowed past it; null when not tracking.</param>
/// <param name="Action">What happens then; <see cref="LimitAction.Nothing"/> with limits off.</param>
/// <param name="CounterweightUp">It stands with the counterweight up.</param>
public sealed record MeridianReading(
    double HourAngleHours, double EastDegrees, double WestDegrees, double? SecondsLeft, LimitAction Action,
    bool CounterweightUp = false);
