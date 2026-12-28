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

/// <summary>The setting "Mark notices as Read" in the settings file (asked for by the owner, 2026-12-27).</summary>
public sealed class MarkReadOnCloseSettingTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "gsm-markread-" + Guid.NewGuid().ToString("N"));

    public MarkReadOnCloseSettingTests() => Directory.CreateDirectory(_folder);

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private string Saved => Path.Combine(_folder, "settings.json");

    private SettingsService Open(string content)
    {
        File.WriteAllText(Saved, content);
        return new SettingsService(_folder);
    }

    [Fact]
    public void A_file_from_before_the_setting_marks_read_on_closing()
    {
        var settings = Open("""{ "schemaVersion": 3, "server": { "kestrelPort": 6000 } }""");

        settings.Server.KestrelPort.ShouldBe(6000);
        settings.Server.MarkReadOnClose.ShouldBeTrue();
    }

    [Fact]
    public void The_choice_not_to_is_kept_in_the_file()
    {
        var settings = Open("""{ "schemaVersion": 3 }""");

        settings.UpdateServer(settings.Server with { MarkReadOnClose = false });

        JsonNode.Parse(File.ReadAllText(Saved))!["server"]!["markReadOnClose"]!.GetValue<bool>().ShouldBeFalse();
        new SettingsService(_folder).Server.MarkReadOnClose.ShouldBeFalse();
    }
}
