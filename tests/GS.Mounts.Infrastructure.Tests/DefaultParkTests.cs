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
using System.Text.Json.Nodes;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Pointing;
using Shouldly;

namespace GS.Mounts.Infrastructure.Tests;

/// <summary>The built-in park position: its name, its place, and how a saved one of that name is renamed.</summary>
public sealed class DefaultParkTests
{
    private static readonly ParkPosition Roof = new("Roof", new(60, 70));

    private static SlotSettings Slot(ParkSettings park) => new() { Slot = 1, Park = park };

    private static AxisPosition UsualFork(double latitude) =>
        DefaultPositions.Park(new AxisGeometry(new GeometryOptions(AlignmentMode.Polar, latitude)));

    private static string[] Names(SlotSettings slot) => [.. slot.Park.Positions.Select(p => p.Name)];

    [Theory]
    [InlineData("Default", true)]
    [InlineData("default", true)]
    [InlineData("DEFAULT", true)]
    [InlineData(" Default ", true)]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("  ", false)]
    [InlineData("Default1", false)]
    [InlineData("Defaults", false)]
    public void The_name_is_reserved_in_any_letter_case(string? name, bool reserved) =>
        DefaultPark.Is(name).ShouldBe(reserved);

    [Theory]
    [InlineData(null, null)]
    [InlineData("default", null)]
    [InlineData("Roof", "Roof")]
    public void A_mounts_choice_of_Default_is_stored_as_no_name(string? name, string? stored) =>
        DefaultPark.Stored(name).ShouldBe(stored);

    [Theory]
    [InlineData(new string[0], "Default1")]
    [InlineData(new[] { "Default1" }, "Default2")]
    [InlineData(new[] { "Default1", "Default3" }, "Default2")]
    [InlineData(new[] { "default1" }, "Default2")]
    [InlineData(new[] { "Default2" }, "Default1")]
    [InlineData(new[] { "Default10" }, "Default1")]
    [InlineData(new[] { "Default0", "Default01" }, "Default1")]
    [InlineData(new[] { "Default1", "Default 2", "Default2b" }, "Default2")]
    public void The_lowest_free_number_is_given(string[] taken, string next) =>
        DefaultPark.NextName(taken).ShouldBe(next);

    [Fact]
    public void Where_it_is_follows_the_mount_type_and_latitude()
    {
        DefaultPark.Position(AlignmentMode.GermanPolar, null).ShouldBe(new AxisPosition(90, 90));
        DefaultPark.Position(AlignmentMode.GermanPolar, -33.5).ShouldBe(new AxisPosition(90, 90));
        DefaultPark.Position(AlignmentMode.AltAz, null).ShouldBe(new AxisPosition(0, 0));
        DefaultPark.Position(AlignmentMode.Polar, null).ShouldBeNull();
        DefaultPark.Position(AlignmentMode.Polar, 51.5).ShouldBe(UsualFork(51.5));
        DefaultPark.Position(AlignmentMode.Polar, 10).ShouldNotBe(UsualFork(51.5));
    }

    // The southern horizon on the meridian: hour angle nought, and as far below the equator as the pole is from
    // overhead.
    [Fact]
    public void For_a_fork_it_looks_at_the_horizon_towards_the_equator()
    {
        var at = DefaultPark.Position(AlignmentMode.Polar, 51.5).ShouldNotBeNull();

        at.Axis1Degrees.ShouldBe(0, 1e-9);
        at.Axis2Degrees.ShouldBe(-38.5, 1e-9);
    }

    [Fact]
    public void A_slot_with_a_mount_has_one_by_its_type_and_an_empty_slot_has_none()
    {
        var fork = new SlotSettings
        {
            Slot = 1, DriverId = "simulator", DriverSettings = new JsonObject { ["mountType"] = "Polar" }
        };

        DefaultPark.PositionOf(fork, 51.5).ShouldBe(UsualFork(51.5));
        DefaultPark.PositionOf(fork, null).ShouldBeNull();
        DefaultPark.PositionOf(fork with { DriverSettings = [] }, null).ShouldBe(new AxisPosition(90, 90));
        DefaultPark.PositionOf(fork with { DriverId = null }, 51.5).ShouldBeNull();
    }

    [Fact]
    public void It_is_first_in_the_list_with_its_degrees()
    {
        DefaultPark.Choices([Roof], new AxisPosition(90, 90)).ShouldBe(
            [new ParkChoice("Default", new AxisPosition(90, 90)), new ParkChoice("Roof", new AxisPosition(60, 70))]);
        DefaultPark.Choices([], null).ShouldBe([new ParkChoice("Default", null)]);
    }

    [Theory]
    [InlineData("Roof", "Roof")]
    [InlineData(null, "Default")]
    [InlineData("Gone", "Default")]
    public void The_chosen_name_or_Default(string? chosen, string name) =>
        DefaultPark.NameOf(new ParkSettings { Positions = [Roof], Name = chosen }).ShouldBe(name);

    [Theory]
    [InlineData("Default")]
    [InlineData("dEFAULT")]
    public void The_reserved_name_stands_for_the_usual_position(string name)
    {
        var park = new ParkSettings { Positions = [Roof] };

        DefaultPark.Find(park, name, new AxisPosition(90, 90)).ShouldBe(new AxisPosition(90, 90));
        DefaultPark.Find(park, name, null).ShouldBeNull();
    }

    [Fact]
    public void Any_other_name_stands_for_the_saved_position_of_exactly_that_name()
    {
        var park = new ParkSettings { Positions = [Roof] };
        var usual = new AxisPosition(90, 90);

        DefaultPark.Find(park, "Roof", usual).ShouldBe(new AxisPosition(60, 70));
        DefaultPark.Find(park, "roof", usual).ShouldBeNull();
        DefaultPark.Find(park, "Gone", usual).ShouldBeNull();
        DefaultPark.Find(park, null, usual).ShouldBeNull();
    }

    [Fact]
    public void A_saved_Default_is_renamed_and_everything_that_named_it_follows()
    {
        var slot = Slot(new ParkSettings
        {
            Positions = [new("Roof", new(1, 2)), new("Default", new(10, 20)), new("Default1", new(3, 4))],
            Name = "Default",
            AtPark = true
        }) with
        {
            LimitActions = new LimitActionSettings
            {
                Meridian = LimitAction.Park, MeridianPark = "Default",
                Horizon = LimitAction.Park, HorizonPark = "Roof"
            },
            Watchdog = new WatchdogSettings { ParkName = "Default" }
        };

        var settled = DefaultPark.Settle(slot);

        settled.Park.Positions.ShouldBe(
            [new("Roof", new(1, 2)), new("Default2", new(10, 20)), new("Default1", new(3, 4))]);
        settled.Park.Name.ShouldBe("Default2");
        settled.Park.AtPark.ShouldBeTrue();
        settled.LimitActions.MeridianPark.ShouldBe("Default2");
        settled.LimitActions.HorizonPark.ShouldBe("Roof");
        settled.Watchdog.ParkName.ShouldBe("Default2");
    }

    [Fact]
    public void The_horizon_limits_position_follows_too()
    {
        var slot = Slot(new ParkSettings { Positions = [new("Default", new(10, 20))] }) with
        {
            LimitActions = new LimitActionSettings { HorizonPark = "Default" }
        };

        var settled = DefaultPark.Settle(slot);

        settled.LimitActions.HorizonPark.ShouldBe("Default1");
        settled.LimitActions.MeridianPark.ShouldBeNull();
    }

    [Fact]
    public void Of_two_spelled_the_same_each_gets_a_number_and_what_named_them_follows_the_first()
    {
        var slot = Slot(new ParkSettings
        {
            Positions = [new("Default", new(1, 1)), new("Default", new(2, 2))], Name = "Default"
        }) with { Watchdog = new WatchdogSettings { ParkName = "Default" } };

        var settled = DefaultPark.Settle(slot);

        settled.Park.Positions.ShouldBe([new("Default1", new(1, 1)), new("Default2", new(2, 2))]);
        settled.Park.Name.ShouldBe("Default1");
        settled.Watchdog.ParkName.ShouldBe("Default1");
    }

    [Fact]
    public void Both_spellings_get_a_number_in_their_order()
    {
        var slot = Slot(new ParkSettings
        {
            Positions = [new("Default", new(1, 1)), new("default", new(2, 2))], Name = "default"
        }) with { LimitActions = new LimitActionSettings { MeridianPark = "Default" } };

        var settled = DefaultPark.Settle(slot);

        settled.Park.Positions.ShouldBe([new("Default1", new(1, 1)), new("Default2", new(2, 2))]);
        settled.Park.Name.ShouldBe("Default2");
        settled.LimitActions.MeridianPark.ShouldBe("Default1");
    }

    [Fact]
    public void A_reserved_name_that_matches_nothing_is_the_built_in_one()
    {
        var slot = Slot(new ParkSettings { Positions = [Roof], Name = "DEFAULT" }) with
        {
            LimitActions = new LimitActionSettings { MeridianPark = "default", HorizonPark = "DEFAULT" },
            Watchdog = new WatchdogSettings { ParkName = "default" }
        };

        var settled = DefaultPark.Settle(slot);

        settled.Park.Name.ShouldBeNull();
        settled.LimitActions.MeridianPark.ShouldBe("Default");
        settled.LimitActions.HorizonPark.ShouldBe("Default");
        settled.Watchdog.ParkName.ShouldBe("Default");
    }

    // This is Settle alone: the settings reader and the imports reset such a limit or watchdog before they call it.
    [Fact]
    public void A_spelling_that_does_not_match_does_not_follow()
    {
        var settled = DefaultPark.Settle(
            Slot(new ParkSettings { Positions = [new("Default", new(10, 20))], Name = "default" }) with
            {
                LimitActions = new LimitActionSettings { MeridianPark = "default", HorizonPark = "DEFAULT" },
                Watchdog = new WatchdogSettings { ParkName = "dEFAULT" }
            });

        settled.Park.Positions.ShouldBe([new("Default1", new(10, 20))]);
        settled.Park.Name.ShouldBeNull();
        settled.LimitActions.MeridianPark.ShouldBe("Default");
        settled.LimitActions.HorizonPark.ShouldBe("Default");
        settled.Watchdog.ParkName.ShouldBe("Default");
    }

    [Fact]
    public void Onto_a_mount_the_same_place_keeps_the_mounts_number()
    {
        ParkPosition usual = new("Default", new(90, 90));

        DefaultPark.Renamed([usual], [new("Default1", new(10, 20)), new("Default2", new(90.005, 90))])
            .ShouldBe(["Default2"]);
        DefaultPark.Renamed([usual], [new("Default1", new(10, 20))]).ShouldBe(["Default2"]);
        DefaultPark.Renamed([usual], [new("Default1", new(90, 90))]).ShouldBe(["Default1"]);
        DefaultPark.Renamed([usual, new("Default1", new(5, 5))], [new("Default1", new(90, 90))])
            .ShouldBe(["Default2", "Default1"]);
    }

    [Fact]
    public void Onto_a_mount_a_full_turn_apart_is_the_same_place_and_only_a_numbered_Default_is_taken()
    {
        DefaultPark.Renamed([new("Default", new(-90, 90))], [new("Default4", new(270, 90))]).ShouldBe(["Default4"]);
        DefaultPark.Renamed([new("Default", new(0, 0))], [new("Default4", new(359.995, 0))]).ShouldBe(["Default4"]);
        DefaultPark.Renamed([new("Default", new(90, 90))], [new("Default4", new(90.02, 90))]).ShouldBe(["Default1"]);
        DefaultPark.Renamed([new("Default", new(90, 90))], [new("Home", new(90, 90))]).ShouldBe(["Default1"]);
        DefaultPark.Renamed([new("Default", new(1, 1)), new("default", new(1, 1))], [new("Default4", new(1, 1))])
            .ShouldBe(["Default4", "Default1"]);
    }

    [Theory]
    [InlineData("Default0", "Default0")]
    [InlineData("default01", "default01")]
    [InlineData("Default 2", "Default1")]
    [InlineData("Default2b", "Default1")]
    public void Onto_a_mount_only_Default_and_digits_is_a_numbered_one(string own, string name) =>
        DefaultPark.Renamed([new("Default", new(90, 90))], [new(own, new(90, 90))]).ShouldBe([name]);

    [Fact]
    public void Settled_onto_a_mount_the_chosen_name_follows_to_the_mounts_number()
    {
        var slot = Slot(new ParkSettings { Positions = [new("Default", new(90, 90))], Name = "Default" });

        var settled = DefaultPark.Settle(slot, [new("Default1", new(10, 20)), new("Default2", new(90, 90))]);

        Names(settled).ShouldBe(["Default2"]);
        settled.Park.Name.ShouldBe("Default2");
    }

    [Fact]
    public void Nothing_to_move_gives_the_same_object_back()
    {
        var chosen = Slot(new ParkSettings { Positions = [Roof], Name = "Roof" });
        var named = new SlotSettings { Slot = 1, Watchdog = new WatchdogSettings { ParkName = "Default" } };
        var fresh = new SlotSettings { Slot = 1 };

        DefaultPark.Settle(chosen).ShouldBeSameAs(chosen);
        DefaultPark.Settle(named).ShouldBeSameAs(named);
        DefaultPark.Settle(fresh).ShouldBeSameAs(fresh);
    }

    [Fact]
    public void What_a_file_left_null_is_left_alone()
    {
        var slot = new SlotSettings { Slot = 1 };
        SlotSettings[] left =
        [
            slot with { Park = null! },
            slot with { Park = new ParkSettings { Positions = null! } },
            slot with { Park = new ParkSettings { Positions = [null!, new(null!, new(1, 2))] } },
            slot with { LimitActions = null! },
            slot with { Watchdog = null! }
        ];
        foreach (var one in left) DefaultPark.Settle(one).ShouldBeSameAs(one);

        // What stands beside the null is settled all the same.
        var settled = DefaultPark.Settle(new SlotSettings
        {
            Slot = 1, LimitActions = null!, Watchdog = null!,
            Park = new ParkSettings { Positions = [null!, new("Default", new(1, 2))], Name = "Default" }
        });
        settled.Park.Positions.ShouldBe([null!, new("Default1", new(1, 2))]);
        settled.Park.Name.ShouldBe("Default1");
        DefaultPark.Settle(slot with { Park = null!, Watchdog = new WatchdogSettings { ParkName = "default" } })
            .Watchdog.ParkName.ShouldBe("Default");
    }
}
