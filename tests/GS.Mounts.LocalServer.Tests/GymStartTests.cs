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
using System.Globalization;
using System.Resources;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Gym;
using GS.Mounts.Core.Pointing;
using GS.Mounts.LocalServer.Sessions;
using GS.Mounts.Localization;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>When a run of Gym may start.</summary>
public sealed class GymStartTests
{
    private static readonly GymMountInfo Mount = new(
        new object(), new AxisPosition(90, 90), Stale: false, Moving: false, Tracking: false, Parked: false, Fault: null,
        Linked: true, Stops: 0, OtherClient: false, SupplyLow: false, Busy: null);

    private static readonly PointingOptions Options = new()
    {
        Geometry = new GeometryOptions(AlignmentMode.GermanPolar, 40), Site = new ObservingSite(40, 0, 0),
        HomePosition = new(90, 90), ParkPosition = new(90, 90), MinimumAltitudeDegrees = 0
    };

    // One that may start.
    private static readonly GymStartFacts Good = new(
        Mount, Options, new GymRange(30, 30, 30, 30), new AxisPosition(90, 90), Ready: true, Agreed: true,
        [new GymChoice(GymTest.Axis1Sweep)], CablesChecked: true);

    private static GymStartFacts With(Func<GymMountInfo, GymMountInfo> mount) => Good with { Mount = mount(Mount) };

    private static GymStartFacts Testing(GymTest test, Func<PointingOptions, PointingOptions> options) =>
        Good with { Tests = [new GymChoice(GymTest.Axis1Sweep), new GymChoice(test)], InForce = options(Options) };

    [Fact]
    public void A_run_with_nothing_against_it_may_start()
    {
        GymStart.Refusals(Good).ShouldBeEmpty();
        // Only what it is told of any mount with a horizon limit.
        GymStart.Warnings(Good.Mount, Good.InForce).Select(w => w.Key).ShouldBe(["GymWarnHorizon"]);
    }

    public static TheoryData<string, GymStartFacts> Refused => new()
    {
        { "GymNotConnected", Good with { Mount = null } },
        { "GymNotConnected", With(m => m with { Linked = false, Stale = true, Parked = true }) },
        { "GymParked", With(m => m with { Parked = true }) },
        { "GymFault", With(m => m with { Fault = "The link was lost" }) },
        { "GymMoving", With(m => m with { Moving = true }) },
        { "GymStale", With(m => m with { Stale = true }) },
        { "GymStale", With(m => m with { At = new(double.NaN, 90) }) },
        { "GymOtherClient", With(m => m with { OtherClient = true }) },
        { "GymBusyPec", With(m => m with { Busy = GymBusy.Pec }) },
        { "GymBusyDrift", With(m => m with { Busy = GymBusy.Drift }) },
        { "GymBusySpiral", With(m => m with { Busy = GymBusy.Spiral }) },
        { "GymBusySnap", With(m => m with { Busy = GymBusy.Snap }) },
        { "GymBusyAutoHome", With(m => m with { Busy = GymBusy.AutoHome }) },
        { "GymNotHome", With(m => m with { At = new(91.1, 90) }) },
        { "GymNotHome", With(m => m with { At = new(90, 88.9) }) },
        { "GymNoPlaceToStart", Good with { Origin = null } },
        { "GymSettingsWaiting", Good with { InForce = null } },
        { "GymLimitsOff", Good with { InForce = Options with { LimitsOn = false } } },
        { "GymNothingChosen", Good with { Tests = [] } },
        { "GymTickMissing", Good with { Ready = false } },
        { "GymNotAgreed", Good with { Agreed = false } },
        { "GymCablesNotChecked", Good with { CablesChecked = false } },
        {
            "GymCablesNotChecked",
            Good with { CablesChecked = false, Tests = [new GymChoice(GymTest.Axis1Sweep), new GymChoice(GymTest.CableCheck)] }
        },
        { "GymLimitParks", Testing(GymTest.Tracking, o => o with { MeridianAction = LimitAction.Park }) },
        { "GymLimitParks", Testing(GymTest.StarPattern, o => o with { HorizonAction = LimitAction.Park }) }
    };

    [Theory, MemberData(nameof(Refused))]
    public void Start_is_refused(string reason, GymStartFacts facts)
    {
        GymStart.Refusals(facts).ShouldHaveSingleItem().Key.ShouldBe(reason);
    }

    [Fact]
    public void Every_reason_is_given_at_once()
    {
        var facts = Good with { Agreed = false, Mount = Mount with { Parked = true, OtherClient = true } };

        GymStart.Refusals(facts).Select(r => r.Key).ShouldBe(
            ["GymParked", "GymOtherClient", "GymNotAgreed"], ignoreOrder: true);
    }

    [Fact]
    public void A_fault_is_given_in_its_own_words() =>
        GymStart.Refusals(With(m => m with { Fault = "The link was lost" })).ShouldHaveSingleItem()
            .Figures.ShouldBe(["The link was lost"]);

    public static TheoryData<GymStartFacts> Allowed =>
    [
        // The cable check is what answers the question.
        Good with { CablesChecked = false, Tests = [new GymChoice(GymTest.CableCheck)] },
        // And the tests after it keep to what it cleared.
        Good with { CablesChecked = false, Tests = [new GymChoice(GymTest.CableCheck), new GymChoice(GymTest.Axis1Sweep)] },
        // A limit that parks matters only to the tests that track.
        Testing(GymTest.Axis2Sweep, o => o with { MeridianAction = LimitAction.Park }),
        With(m => m with { At = new(91, 89) }),
        With(m => m with { Tracking = true }),
        // The trip back is for a mount outside the range. It looks at the path as it goes, and runs no test.
        Good with
        {
            OnlyToOrigin = true, Tests = [], CablesChecked = false, Mount = Mount with { At = new(150, 90) }
        }
    ];

    [Theory, MemberData(nameof(Allowed))]
    public void Start_is_allowed(GymStartFacts facts) => GymStart.Refusals(facts).ShouldBeEmpty();

    [Fact]
    public void Start_warns()
    {
        var horizon = Good with { InForce = Options with { MinimumAltitudeDegrees = null } };
        var supply = With(m => m with { SupplyLow = true });

        GymStart.Warnings(horizon.Mount, horizon.InForce).ShouldHaveSingleItem().Key.ShouldBe("GymWarnNoHorizon");
        GymStart.Warnings(supply.Mount, supply.InForce).Select(w => w.Key).ShouldBe(["GymWarnHorizon", "GymWarnSupply"]);
        var limited = GymStart.Warnings(Good.Mount, Options with { MinimumAltitudeDegrees = 15 }).ShouldHaveSingleItem();
        (limited.Key, limited.Figures.ShouldHaveSingleItem()).ShouldBe(("GymWarnHorizon", 15d));
        // Without limits there is no run.
        GymStart.Warnings(Good.Mount, Options with { LimitsOn = false }).ShouldBeEmpty();
        GymStart.Refusals(horizon).ShouldBeEmpty();
        GymStart.Refusals(supply).ShouldBeEmpty();
        GymStart.Warnings(null, null).ShouldBeEmpty();
    }

    // LanguageTests sees to the other languages.
    [Fact]
    public void Every_reason_has_its_text()
    {
        var texts = new ResourceManager(typeof(Strings));
        foreach (var key in Refused.Select(row => (string)((object?[])row)[0]!)
                     .Concat(["GymWarnHorizon", "GymWarnNoHorizon", "GymWarnSupply", "GymWarnSteady", "GymNoRoomToRunOn", "GymValueSection",
                         "GymWormUnknown", "GymHeavyGermanOnly", "GymHeavyNoRoom", "GymSpeedOff", "GymUneven", "GymSlower", "GymNotMeasured"]))
        {
            texts.GetString(key, CultureInfo.InvariantCulture).ShouldNotBeNullOrEmpty(key);
        }
    }
}
