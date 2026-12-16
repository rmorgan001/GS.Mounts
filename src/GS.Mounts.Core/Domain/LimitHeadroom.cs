/* Copyright(C) 2019-2026 Rob Morgan (robert.morgan.e@gmail.com). Licensed under the GNU GPL v3 or later. */
namespace GS.Mounts.Core.Domain;

/// <summary>The limits a mount can run into.</summary>
public enum LimitKind
{
    /// <summary>The lowest altitude set.</summary>
    Horizon,
    /// <summary>A German mount's hour angle limit east of the meridian.</summary>
    HourAngleEast,
    /// <summary>The one west of it.</summary>
    HourAngleWest,
    /// <summary>The travel of a fork or altazimuth mount's first axis.</summary>
    Axis1,
    /// <summary>The same of its second.</summary>
    Axis2
}

/// <summary>The nearest limit to a mount.</summary>
/// <param name="Kind">Which it is.</param>
/// <param name="Degrees">How far it is; zero or less once reached.</param>
/// <param name="Acts">Something is done there: limits are on and the action is not nothing.</param>
public sealed record LimitHeadroom(LimitKind Kind, double Degrees, bool Acts);
