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
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Gym;
using GS.Mounts.Core.Pointing;

namespace GS.Mounts.LocalServer.Sessions;

/// <summary>What is looked at before a run of Gym may start.</summary>
/// <param name="Mount">The mount, or null if it is not connected.</param>
/// <param name="InForce">The options in force, or null while what is saved is not what is in force.</param>
/// <param name="Range">The user's range.</param>
/// <param name="Origin">Where the range is counted from, or null if no place near home will do.</param>
/// <param name="Ready">The user says that the cables are free and the mount is ready.</param>
/// <param name="Agreed">The user agreed to the risks, for this start.</param>
/// <param name="Tests">The tests chosen.</param>
/// <param name="CablesChecked">A cable check was made of the mount as it is, or a part of one.</param>
/// <param name="OnlyToOrigin">It is the one trip back to the origin, in short hops.</param>
public sealed record GymStartFacts(
    GymMountInfo? Mount, PointingOptions? InForce, GymRange Range, AxisPosition? Origin, bool Ready, bool Agreed,
    IReadOnlyList<GymChoice> Tests, bool CablesChecked, bool OnlyToOrigin = false);

/// <summary>Whether a run of Gym may start.</summary>
public static class GymStart
{
    /// <summary>How far from the origin still is at it, in degrees: a mount that tracks is soon a little way off.</summary>
    public const double AtOrigin = 1;

    /// <summary>Every reason why not; none if it may. A mount that is not connected is the only reason given.</summary>
    public static IReadOnlyList<GymReason> Refusals(GymStartFacts facts)
    {
        // Nothing else that is known of the mount would be true.
        if (facts.Mount is not { Linked: true } mount) return [new GymReason("GymNotConnected")];

        var reasons = new List<GymReason>();
        void If(bool refused, string key)
        {
            if (refused) reasons.Add(new GymReason(key));
        }

        If(mount.Parked, "GymParked");
        if (mount.Fault is { } fault) reasons.Add(new GymReason("GymFault", fault));
        If(mount.Moving, "GymMoving");
        var known = !mount.Stale && double.IsFinite(mount.At.Axis1Degrees) && double.IsFinite(mount.At.Axis2Degrees);
        If(!known, "GymStale");
        If(mount.OtherClient, "GymOtherClient");
        if (mount.Busy is { } busy) reasons.Add(new GymReason(busy));

        If(facts.InForce is null, "GymSettingsWaiting");
        If(facts.InForce is { LimitsOn: false }, "GymLimitsOff");
        If(facts.InForce is { MeridianAction: LimitAction.Park } or { HorizonAction: LimitAction.Park }
           && facts.Tests.Any(t => Tracks(t.Test)), "GymLimitParks");

        If(facts.Origin is null, "GymNoPlaceToStart");
        if (!facts.OnlyToOrigin)
        {
            If(known && facts.Origin is { } origin && (Math.Abs(mount.At.Axis1Degrees - origin.Axis1Degrees) > AtOrigin
                || Math.Abs(mount.At.Axis2Degrees - origin.Axis2Degrees) > AtOrigin), "GymNotHome");
            If(facts.Tests.Count == 0, "GymNothingChosen");
            // The cable check answers it, if it comes first: the tests after it keep to what it cleared.
            If(!facts.CablesChecked && facts.Tests is [{ Test: not GymTest.CableCheck }, ..], "GymCablesNotChecked");
        }
        If(!facts.Ready, "GymTickMissing");
        If(!facts.Agreed, "GymNotAgreed");
        return reasons;
    }

    // Tests 16 to 20 track, and a limit that parks would take the mount away by itself.
    private static bool Tracks(GymTest test) => test is >= GymTest.Tracking and <= GymTest.StarPattern;

    /// <summary>What the user is told of first, and may go on all the same.</summary>
    public static IReadOnlyList<GymReason> Warnings(GymMountInfo? mount, PointingOptions? inForce)
    {
        var reasons = new List<GymReason>();
        if (inForce is { MinimumAltitudeDegrees: null }) reasons.Add(new GymReason("GymWarnNoHorizon"));
        // No danger, but why a run may turn the axes less than the range says.
        if (inForce is { LimitsOn: true, MinimumAltitudeDegrees: { } lowest }) reasons.Add(new GymReason("GymWarnHorizon", lowest));
        if (mount is { SupplyLow: true }) reasons.Add(new GymReason("GymWarnSupply"));
        return reasons;
    }
}
