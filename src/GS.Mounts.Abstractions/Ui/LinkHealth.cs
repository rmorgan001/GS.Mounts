/* Copyright(C) 2019-2026 Rob Morgan (robert.morgan.e@gmail.com). Licensed under the GNU GPL v3 or later. */
using GS.Mounts.Core.Domain;

namespace GS.Mounts.Abstractions.Ui;

/// <summary>How well a mount's link is doing.</summary>
/// <param name="RoundTripMs">Mean time to ask and be answered, over the last five minutes, or null before any.</param>
/// <param name="Percentile95Ms">The same, 95th percentile.</param>
/// <param name="UncertaintyMs">How far out the time of the latest position may be.</param>
/// <param name="Quality">How far the latest position is to be trusted.</param>
/// <param name="SecondsSinceDrop">Since a position was last less than good, or null if none has been.</param>
/// <param name="Lost">No position has arrived lately.</param>
public sealed record LinkHealth(
    double? RoundTripMs, double? Percentile95Ms, double UncertaintyMs, PositionQuality Quality,
    int? SecondsSinceDrop, bool Lost);
