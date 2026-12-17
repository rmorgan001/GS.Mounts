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
using GS.Mounts.Infrastructure.Tests.Fakes;
using Shouldly;

namespace GS.Mounts.Infrastructure.Tests;

/// <summary>The Updates group of the server settings (docs/specs/update-check.md).</summary>
public sealed class UpdateSettingsTests : IDisposable
{
    private readonly TempDirectory _folder = new();

    public void Dispose() => _folder.Dispose();

    [Fact]
    public void The_check_is_on_to_start_with_and_pre_releases_are_off()
    {
        var updates = new ServerSettings().Updates;

        (updates.CheckDaily, updates.IncludePreReleases).ShouldBe((true, false));
    }

    [Fact]
    public void A_settings_file_from_before_the_group_gets_the_defaults()
    {
        File.WriteAllText(_folder.File("settings.json"), """{ "schemaVersion": 3, "server": {}, "slots": [] }""");

        var service = new SettingsService(_folder.File(""));

        service.Warning.ShouldBeNull();
        (service.Server.Updates.CheckDaily, service.Server.Updates.IncludePreReleases).ShouldBe((true, false));
    }

    [Fact]
    public void The_choices_survive_saving_and_loading()
    {
        var service = new SettingsService(_folder.File(""));
        service.UpdateServer(service.Server with { Updates = new UpdateSettings { CheckDaily = false, IncludePreReleases = true } });

        var read = new SettingsService(_folder.File("")).Server.Updates;

        (read.CheckDaily, read.IncludePreReleases).ShouldBe((false, true));
    }
}
