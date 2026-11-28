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
using GS.Mounts.Abstractions.Sites;
using GS.Mounts.Infrastructure.Settings;
using GS.Mounts.Infrastructure.Sites;
using GS.Mounts.Infrastructure.Tests.Fakes;
using Shouldly;

namespace GS.Mounts.Infrastructure.Tests;

/// <summary>A parked mount's park position, and files that repeat a name.</summary>
public sealed class ParkedAndDuplicateTests : IDisposable
{
    private readonly TempDirectory _folder = new();

    public void Dispose() => _folder.Dispose();

    private static SlotSettings Parked(SlotSettings s) => s with
    {
        Park = new ParkSettings
        {
            AtPark = true, Name = "Wall",
            Positions = [new ParkPosition("Wall", new(1, 2)), new ParkPosition("Roof", new(3, 4))]
        }
    };

    public static TheoryData<string, Func<SlotSettings, SlotSettings>> Moves => new()
    {
        { "another name", s => s with { Park = s.Park with { Name = "Roof" } } },
        { "no name", s => s with { Park = s.Park with { Name = null } } },
        {
            "new angles", s => s with
            {
                Park = s.Park with
                {
                    Positions = [new ParkPosition("Wall", new(9, 9)), new ParkPosition("Roof", new(3, 4))]
                }
            }
        },
        { "gone", s => s with { Park = s.Park with { Positions = [new ParkPosition("Roof", new(3, 4))] } } }
    };

    // The saved position is where a parked mount's axes are taken to be when it next connects.
    [Theory, MemberData(nameof(Moves))]
    public void A_parked_mounts_park_position_cannot_be_changed(
        string what, Func<SlotSettings, SlotSettings> change)
    {
        var settings = new SettingsService(_folder.Path);
        settings.UpdateSlot(1, Parked);

        Should.Throw<SettingsException>(() => settings.UpdateSlot(1, change), what)
            .Message.ShouldContain("Unpark GS Mount 1");

        // Unparked, or unparking with the change, it is free to move.
        Should.NotThrow(() => settings.UpdateSlot(1, s => change(s) with
        {
            Park = change(s).Park with { AtPark = false }
        }));
    }

    [Fact]
    public void Other_park_settings_can_change_while_parked()
    {
        var settings = new SettingsService(_folder.Path);
        settings.UpdateSlot(1, Parked);

        Should.NotThrow(() => settings.UpdateSlot(1, s => s with
        {
            DisplayName = "n",
            Park = s.Park with
            {
                TrackAfterUnpark = false,
                Positions = [new ParkPosition("Wall", new(1, 2)), new ParkPosition("Roof", new(7, 8))]
            }
        }));
    }

    [Theory]
    [InlineData("""{"schemaVersion":2,"slots":[{"slot":1,"displayName":"a","displayName":"b"}]}""")]
    [InlineData("""{"schemaVersion":2,"server":{"kestrelPort":6000,"kestrelPort":6001}}""")]
    [InlineData("""{"schemaVersion":2,"slots":[{"slot":1,"park":{"positions":[{"name":"a","name":"b"}]}}]}""")]
    public void A_settings_file_that_repeats_a_name_is_damaged_not_fatal(string content)
    {
        File.WriteAllText(_folder.File("settings.json"), content);

        var settings = new SettingsService(_folder.Path);

        settings.Warning.ShouldNotBeNull().ShouldContain("damaged");
        Directory.GetFiles(_folder.Path, "settings.corrupt-*.json").ShouldHaveSingleItem();
        Should.NotThrow(() => settings.UpdateSlot(1, s => s with { DisplayName = "x" }));
    }

    [Fact]
    public void So_is_a_sites_file()
    {
        File.WriteAllText(_folder.File("sites.json"),
            """{"schemaVersion":1,"nextId":2,"sites":[{"id":1,"name":"a","name":"b"}]}""");

        var sites = new SiteManager(_folder.Path, new SettingsService(_folder.Path));

        sites.Warning.ShouldNotBeNull().ShouldContain("damaged");
        Should.NotThrow(() => sites.Create(new SiteInput("c", 1, 2, 3)));
    }
}
