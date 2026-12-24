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
using GS.Mounts.Core.Domain;
using GS.Mounts.Drivers.Simulator;
using GS.Mounts.LocalServer.Hosting;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>What a new installation starts with (docs/specs/new-install-defaults.md).</summary>
public sealed class FirstStartTests : IDisposable
{
    private readonly string _base = Path.Combine(Path.GetTempPath(), "gsm-first-" + Guid.NewGuid().ToString("N"));
    private readonly string _folder;

    public FirstStartTests() => _folder = Directory.CreateDirectory(Path.Combine(_base, "data")).FullName;

    public void Dispose()
    {
        if (Directory.Exists(_base)) Directory.Delete(_base, recursive: true);
    }

    private ServerData Open(bool simulateAll = false) => ServerData.Open(
        new DataLocation(_folder, Path.Combine(_base, "logs"), null, null, simulateAll), [new SimulatorDriverFactory()]);

    private string File_(string name) => Path.Combine(_folder, name);

    private static void NothingWasSetUp(ServerData data)
    {
        data.Settings.GetSlot(1).DisplayName.ShouldNotBe("My-Sim");
        data.Sites.GetAll().ShouldNotContain(s => s.Name == "Launch Complex 39");
    }

    [Fact]
    public void A_first_start_sets_up_mount_1()
    {
        using var data = Open();
        var one = data.Settings.GetSlot(1);

        (one.DriverId, one.DisplayName, one.Transport).ShouldBe(("Simulator", "My-Sim", null));
        one.DriverSettings["mountType"]!.GetValue<string>().ShouldBe("GermanPolar");
        (one.Voice, one.VoiceVolume, one.VoiceName).ShouldBe((true, 100, "Microsoft Zira Desktop"));
        (one.Park.Name, one.Park.AtPark).ShouldBe(("Park Home", false));
        one.Park.Positions.ShouldBe([new ParkPosition("Park Home", new AxisPosition(90, 90))]);
        var site = data.Sites.GetAll().ShouldHaveSingleItem();
        (site.Name, site.LatitudeDeg, site.LongitudeDeg, site.ElevationM)
            .ShouldBe(("Launch Complex 39", 28.608389, -80.604333, 3));
        one.Site.ShouldBe(SlotSite.LinkedTo(site.Id));
        Enumerable.Range(2, 5).ShouldAllBe(slot => !data.Settings.GetSlot(slot).IsConfigured);
    }

    [Fact]
    public void A_second_start_leaves_the_users_changes()
    {
        using (var data = Open()) data.Settings.UpdateSlot(1, s => s with { DriverId = null });

        using var again = Open();

        again.Settings.GetSlot(1).IsConfigured.ShouldBeFalse();
        again.Sites.GetAll().ShouldHaveSingleItem();
    }

    [Fact]
    public void A_folder_with_settings_only_is_left_alone()
    {
        File.WriteAllText(File_("settings.json"),
            """{ "schemaVersion": 2, "slots": [ { "slot": 1, "driverId": "Simulator", "displayName": "theirs" } ] }""");

        using var data = Open();

        data.Settings.GetSlot(1).DisplayName.ShouldBe("theirs");
        NothingWasSetUp(data);
    }

    [Fact]
    public void A_folder_with_sites_only_is_left_alone()
    {
        File.WriteAllText(File_("sites.json"), """{ "schemaVersion": 1, "sites": [] }""");

        using var data = Open();

        data.Settings.GetSlot(1).IsConfigured.ShouldBeFalse();
        NothingWasSetUp(data);
    }

    // The site is saved first and the mount after it: a start cut short between leaves only the site.
    [Fact]
    public void A_first_start_cut_short_is_finished_at_the_next()
    {
        int id;
        using (var data = Open()) id = data.Sites.GetAll().ShouldHaveSingleItem().Id;
        foreach (var file in Directory.GetFiles(_folder, "settings.*")) File.Delete(file);

        using var again = Open();

        again.Settings.GetSlot(1).DisplayName.ShouldBe("My-Sim");
        again.Sites.GetAll().ShouldHaveSingleItem().Id.ShouldBe(id);
        again.Settings.GetSlot(1).Site.ShouldBe(SlotSite.LinkedTo(id));
    }

    [Fact]
    public void A_folder_with_the_owners_own_site_and_no_settings_is_left_alone()
    {
        using (var data = Open()) data.Sites.Update(data.Sites.GetAll()[0].Id, new("Back garden", 51.5, -0.12, 40));
        foreach (var file in Directory.GetFiles(_folder, "settings.*")) File.Delete(file);
        foreach (var file in Directory.GetFiles(_folder, "sites.*.bak")) File.Delete(file);
        File.Delete(File_("sites.json.bak"));

        using var again = Open();

        again.Settings.GetSlot(1).IsConfigured.ShouldBeFalse();
        again.Sites.GetAll().ShouldHaveSingleItem().Name.ShouldBe("Back garden");
    }

    [Fact]
    public void A_damaged_settings_file_is_not_a_first_start()
    {
        File.WriteAllText(File_("settings.json"), "damaged");

        using var data = Open();

        data.Settings.GetSlot(1).IsConfigured.ShouldBeFalse();
        data.Sites.GetAll().ShouldBeEmpty();
    }

    // Loading moves a damaged file aside, and with no backup writes nothing in its place.
    [Theory]
    [InlineData("settings.json")]
    [InlineData("sites.json")]
    public void The_start_after_a_damaged_file_is_not_a_first_start(string name)
    {
        File.WriteAllText(File_(name), "damaged");
        using (Open()) { }

        using var again = Open();

        again.Settings.GetSlot(1).IsConfigured.ShouldBeFalse();
        NothingWasSetUp(again);
    }

    [Theory]
    [InlineData("settings.json.bak")]
    [InlineData("settings.v1.bak")]
    [InlineData("sites.json.bak")]
    public void A_folder_with_a_backup_left_is_not_new(string name)
    {
        File.WriteAllText(File_(name), "{}");

        using var data = Open();

        data.Settings.GetSlot(1).IsConfigured.ShouldBeFalse();
        NothingWasSetUp(data);
    }

    [Fact]
    public void Other_files_in_the_folder_do_not_stop_a_first_start()
    {
        File.WriteAllText(File_("support.json"), "{}");

        using var data = Open();

        data.Settings.GetSlot(1).DisplayName.ShouldBe("My-Sim");
    }

    [Fact]
    public void Simulating_every_mount_writes_nothing()
    {
        using var data = Open(simulateAll: true);

        NothingWasSetUp(data);
        File.Exists(File_("settings.json")).ShouldBeFalse();
        File.Exists(File_("sites.json")).ShouldBeFalse();
    }

    [Fact]
    public void A_folder_that_cannot_be_written_still_opens()
    {
        // Saving writes this first.
        Directory.CreateDirectory(File_("settings.json.tmp"));

        using var data = Open();

        data.Settings.GetSlot(1).IsConfigured.ShouldBeFalse();
    }
}
