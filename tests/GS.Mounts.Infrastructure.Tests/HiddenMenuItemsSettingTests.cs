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
using GS.Mounts.Infrastructure.Settings;
using Shouldly;

namespace GS.Mounts.Infrastructure.Tests;

/// <summary>The hidden items of the left menu in the settings file (asked for by the owner, 2026-12-29).</summary>
public sealed class HiddenMenuItemsSettingTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "gsm-menuitems-" + Guid.NewGuid().ToString("N"));

    public HiddenMenuItemsSettingTests() => Directory.CreateDirectory(_folder);

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private string Saved => Path.Combine(_folder, "settings.json");

    private SettingsService Open(string content)
    {
        File.WriteAllText(Saved, content);
        return new SettingsService(_folder);
    }

    private SettingsService OpenHiding(string value) =>
        Open($$"""{ "schemaVersion": 3, "server": { "kestrelPort": 6000, "hiddenMenuItems": {{value}} } }""");

    private IEnumerable<string?> InTheFile() =>
        JsonNode.Parse(File.ReadAllText(Saved))!["server"]!["hiddenMenuItems"]!.AsArray()
            .Select(name => name?.GetValue<string>());

    [Fact]
    public void A_file_from_before_the_setting_hides_nothing()
    {
        var settings = Open("""{ "schemaVersion": 3, "server": { "kestrelPort": 6000 } }""");

        settings.Server.KestrelPort.ShouldBe(6000);
        settings.Server.HiddenMenuItems.ShouldBeEmpty();
        settings.LoadMessages.ShouldBeEmpty();
    }

    [Fact]
    public void What_is_hidden_is_kept_in_the_file()
    {
        var settings = Open("""{ "schemaVersion": 3 }""");

        settings.UpdateServer(settings.Server with { HiddenMenuItems = ["logs", "mount2"] });

        InTheFile().ShouldBe(["logs", "mount2"]);
        new SettingsService(_folder).Server.HiddenMenuItems.ShouldBe(["logs", "mount2"]);
    }

    [Fact]
    public void A_name_not_known_is_kept_and_nothing_is_said_of_it()
    {
        var settings = OpenHiding("""["settings", "gallery", "logs"]""");

        settings.Server.HiddenMenuItems.ShouldBe(["settings", "gallery", "logs"]);
        settings.LoadMessages.ShouldBeEmpty();

        settings.UpdateServer(settings.Server with { KestrelPort = 6001 });

        InTheFile().ShouldBe(["settings", "gallery", "logs"]);
    }

    [Fact]
    public void A_null_in_the_list_is_kept_and_nothing_is_said_of_it()
    {
        var settings = OpenHiding("""[null, "logs"]""");

        settings.Server.HiddenMenuItems.ShouldBe([null!, "logs"]);
        settings.LoadMessages.ShouldBeEmpty();

        settings.UpdateServer(settings.Server with { KestrelPort = 6001 });

        InTheFile().ShouldBe([null, "logs"]);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("\"logs\"")]
    [InlineData("5")]
    public void A_list_that_is_null_or_is_not_a_list_hides_nothing(string value)
    {
        var settings = OpenHiding(value);

        settings.Server.HiddenMenuItems.ShouldBeEmpty();
        settings.Server.KestrelPort.ShouldBe(6000);
        settings.LoadMessages.ShouldContain(message => message.Contains("hiddenMenuItems"));
    }

    [Fact]
    public void A_wrong_entry_is_dropped_alone()
    {
        var settings = OpenHiding("""[5, "logs"]""");

        settings.Server.HiddenMenuItems.ShouldBe(["logs"]);
        settings.Server.KestrelPort.ShouldBe(6000);
    }
}
