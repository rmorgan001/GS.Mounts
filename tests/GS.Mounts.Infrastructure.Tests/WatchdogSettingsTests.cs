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
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Infrastructure.Settings;
using Shouldly;

namespace GS.Mounts.Infrastructure.Tests;

/// <summary>A slot's client watchdog settings (docs/specs/client-watchdog.md).</summary>
public sealed class WatchdogSettingsTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "gsm-watchdog-" + Guid.NewGuid().ToString("N"));

    public WatchdogSettingsTests() => Directory.CreateDirectory(_folder);

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void The_defaults_are_those_of_the_specification()
    {
        var watchdog = new SlotSettings { Slot = 1 }.Watchdog;

        watchdog.On.ShouldBeFalse();
        watchdog.MoveAxisTimeoutSeconds.ShouldBe(10);
        watchdog.GoneMinutes.ShouldBe(30);
        watchdog.GoneAction.ShouldBe(GoneAction.Park);
        watchdog.WarnMinutes.ShouldBe(5);
        watchdog.UiCountsAsPresence.ShouldBeTrue();
        watchdog.WatchProcesses.ShouldBeTrue();
    }

    [Fact]
    public void Watching_programs_survives_saving_and_loading_when_off()
    {
        var settings = new SettingsService(_folder);
        settings.UpdateSlot(1, settings.GetSlot(1) with { Watchdog = new WatchdogSettings { WatchProcesses = false } });

        new SettingsService(_folder).GetSlot(1).Watchdog.WatchProcesses.ShouldBeFalse();
    }

    [Fact]
    public void An_old_slot_file_loads_with_the_defaults()
    {
        File.WriteAllText(Path.Combine(_folder, "settings.json"), """
            { "schemaVersion": 3, "slots": [ { "slot": 1, "displayName": "EQ6" } ] }
            """);

        new SettingsService(_folder).GetSlot(1).Watchdog.ShouldBe(new WatchdogSettings());
    }

    [Fact]
    public void Settings_survive_saving_and_loading()
    {
        var chosen = new WatchdogSettings
        {
            On = true, MoveAxisTimeoutSeconds = 20, GoneMinutes = null, GoneAction = GoneAction.AlertOnly,
            WarnMinutes = 2, UiCountsAsPresence = false
        };
        var first = new SettingsService(_folder);
        first.UpdateSlot(1, first.GetSlot(1) with { Watchdog = chosen });

        new SettingsService(_folder).GetSlot(1).Watchdog.ShouldBe(chosen);
    }

    [Theory]
    [InlineData(2, 30, 5, "watchdog.moveAxisTimeoutSeconds")]
    [InlineData(121, 30, 5, "watchdog.moveAxisTimeoutSeconds")]
    [InlineData(10, 4, 0, "watchdog.goneMinutes")]
    [InlineData(10, 241, 5, "watchdog.goneMinutes")]
    [InlineData(10, 30, 31, "watchdog.warnMinutes")]
    [InlineData(10, 30, -1, "watchdog.warnMinutes")]
    [InlineData(10, 30, 30, "watchdog.warnMinutes")]
    [InlineData(10, 10, 12, "watchdog.warnMinutes")]
    public void A_value_out_of_its_range_is_refused(int timeout, int gone, int warn, string path)
    {
        var slot = new SlotSettings
        {
            Slot = 1,
            Watchdog = new WatchdogSettings { On = true, MoveAxisTimeoutSeconds = timeout, GoneMinutes = gone, WarnMinutes = warn }
        };

        SettingsValidator.Check(slot).Select(p => p.Path).ShouldContain(path);
    }

    [Theory]
    [InlineData(3, 5, 0)]
    [InlineData(120, 240, 30)]
    [InlineData(10, 30, 5)]
    public void The_ends_of_the_ranges_are_accepted(int timeout, int gone, int warn) =>
        SettingsValidator.Check(new SlotSettings
        {
            Slot = 1,
            Watchdog = new WatchdogSettings { On = true, MoveAxisTimeoutSeconds = timeout, GoneMinutes = gone, WarnMinutes = warn }
        }).Where(p => p.Path.StartsWith("watchdog")).ShouldBeEmpty();

    [Fact]
    public void Off_for_the_gone_time_ignores_the_warning_time() =>
        SettingsValidator.Check(new SlotSettings
        {
            Slot = 1, Watchdog = new WatchdogSettings { On = true, GoneMinutes = null, WarnMinutes = 30 }
        }).Where(p => p.Path.StartsWith("watchdog")).ShouldBeEmpty();

    [Fact]
    public void The_park_position_defaults_to_the_selected_one_and_must_be_a_saved_one()
    {
        new WatchdogSettings().ParkName.ShouldBeNull();
        var saved = new ParkSettings { Positions = [new ParkPosition("Roof", new(0, 90))] };

        SettingsValidator.Check(new SlotSettings { Slot = 1, Park = saved, Watchdog = new() { ParkName = "Roof" } })
            .Where(p => p.Path.StartsWith("watchdog")).ShouldBeEmpty();
        SettingsValidator.Check(new SlotSettings { Slot = 1, Park = saved, Watchdog = new() { ParkName = "Garage" } })
            .Select(p => p.Path).ShouldContain("watchdog.parkName");
    }

    [Theory]
    [InlineData("Default")]
    [InlineData("default")]
    public void The_watchdog_may_name_Default_in_any_case(string name) =>
        SettingsValidator.Check(new SlotSettings { Slot = 1, Watchdog = new() { ParkName = name } })
            .Where(p => p.Path.StartsWith("watchdog")).ShouldBeEmpty();

    [Fact]
    public void A_missing_object_is_a_problem_not_a_crash() =>
        SettingsValidator.Check(new SlotSettings { Slot = 1, Watchdog = null! })
            .Select(p => p.Path).ShouldContain("watchdog");
}
