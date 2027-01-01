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
using GS.Mounts.Core.Gym;
using GS.Mounts.Infrastructure.Settings;
using GS.Mounts.Infrastructure.Tests.Fakes;
using Shouldly;

namespace GS.Mounts.Infrastructure.Tests;

/// <summary>What the Gym tab saves with a mount.</summary>
public sealed class GymSettingsTests : IDisposable
{
    private readonly TempDirectory _folder = new();

    public void Dispose() => _folder.Dispose();

    private SettingsService Load(string more = "")
    {
        File.WriteAllText(_folder.File("settings.json"),
            $$"""{ "schemaVersion": 3, "slots": [ { "slot": 1, "driverId": "SkyWatcher", "displayName": "Shed"{{more}} } ] }""");
        return new SettingsService(_folder.Path, []);
    }

    [Fact]
    public void An_older_file_loads_with_the_tab_off_and_30_degrees_each_way()
    {
        var settings = Load();

        settings.LoadMessages.ShouldBeEmpty();
        var slot = settings.GetSlot(1);
        slot.ShowGymTab.ShouldBeFalse();
        slot.Gym.ShouldBe(new GymSettings { Range = new GymRange(30, 30, 30, 30), WatchMinutes = 15, RestSeconds = 10 });
    }

    [Fact]
    public void What_is_saved_is_there_after_a_restart()
    {
        var gym = new GymSettings { Range = new GymRange(0, 180, 45, 60), WatchMinutes = 5, RestSeconds = 0 };
        Load().UpdateSlot(1, s => s with { ShowGymTab = true, Gym = gym });

        var read = new SettingsService(_folder.Path, []).GetSlot(1);

        read.ShowGymTab.ShouldBeTrue();
        read.Gym.ShouldBe(gym);
    }

    public static TheoryData<GymSettings> Bad =>
    [
        new GymSettings { Range = new GymRange(181, 30, 30, 30) },
        new GymSettings { Range = new GymRange(30, 181, 30, 30) },
        new GymSettings { Range = new GymRange(30, 30, 181, 30) },
        new GymSettings { Range = new GymRange(30, 30, 30, 181) },
        new GymSettings { Range = new GymRange(-1, 30, 30, 30) },
        new GymSettings { Range = null! },
        new GymSettings { WatchMinutes = 4 },
        new GymSettings { WatchMinutes = 31 },
        new GymSettings { RestSeconds = -1 },
        new GymSettings { RestSeconds = 601 },
        null!
    ];

    [Theory, MemberData(nameof(Bad))]
    public void A_range_past_180_degrees_or_a_wait_outside_5_to_30_minutes_is_refused(GymSettings gym)
    {
        var settings = Load();

        Should.Throw<SettingsException>(() => settings.UpdateSlot(1, s => s with { Gym = gym }));

        settings.GetSlot(1).Gym.ShouldBe(new GymSettings());
    }

    [Fact]
    public void A_bad_value_in_the_file_is_reset_alone()
    {
        var settings = Load("""
            , "gym": { "range": { "axis1Minus": 400, "axis1Plus": 90, "axis2Minus": 90, "axis2Plus": 90 }, "watchMinutes": 20 }
            """);

        settings.LoadMessages.ShouldHaveSingleItem().ShouldContain("gym.range");
        settings.GetSlot(1).Gym.ShouldBe(new GymSettings { WatchMinutes = 20 });
        settings.GetSlot(1).DisplayName.ShouldBe("Shed");
    }
}
