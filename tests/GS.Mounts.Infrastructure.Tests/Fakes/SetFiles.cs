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
using GS.Mounts.Infrastructure.Support;
using Shouldly;

namespace GS.Mounts.Infrastructure.Tests.Fakes;

/// <summary>The live files and the sets of the tests of what is kept for each version.</summary>
public static class SetFiles
{
    public static BuildVersion V(string text)
    {
        BuildVersion.TryParse(text, out var version).ShouldBeTrue();
        return version;
    }

    public static JsonNode Json(string folder, string name) =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(folder, name)))!;

    public static string Port(int port) =>
        $$"""{ "schemaVersion": 3, "server": { "kestrelPort": {{port}} }, "slots": [] }""";

    public static int PortOf(string folder) =>
        Json(folder, "settings.json")["server"]!["kestrelPort"]!.GetValue<int>();

    public static int NumberOf(string folder) => Json(folder, "manifest.json")["sequence"]!.GetValue<int>();

    public static readonly DateTime Night = new(2026, 11, 27, 22, 0, 0, DateTimeKind.Utc);

    public const string Curve = @"Pec\Mount1Logs\a.json";

    // A live file, or one of a set, with the time of writing given and not left to the clock.
    public static void Put(string folder, string name, string text, int minute = 0)
    {
        var path = Path.Combine(folder, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        File.SetLastWriteTimeUtc(path, Night.AddMinutes(minute));
    }

    public static string Text(string folder, string name) => File.ReadAllText(Path.Combine(folder, name));

    public static string[] AllFiles(string folder) => Directory.Exists(folder)
        ? [.. Directory.GetFiles(folder, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(folder, f)).Order(StringComparer.Ordinal)]
        : [];

    // All that a folder holds, with the text of each file; not what is in BackupSettings.
    public static string[] AllText(string folder) =>
        [.. AllFiles(folder).Where(f => !f.StartsWith("BackupSettings", StringComparison.Ordinal))
            .Select(f => $"{f} = {Text(folder, f)}")];

    // As a put leaves it that was stopped with the curves in place and nothing else.
    public static void StopAPutPartWay(string data)
    {
        var work = Path.Combine(data, ".gsmounts-put-0123");
        Put(work, @"new\settings.json", "{}");
        Directory.CreateDirectory(Path.Combine(work, "was"));
        Directory.CreateDirectory(Path.Combine(work, "old"));
        Directory.Move(Path.Combine(data, "Pec"), Path.Combine(work, "old", "Pec"));
        Put(data, Curve, "of the set");
        File.WriteAllLines(Path.Combine(work, "copied.txt"),
        [
            "settings.json|2|" + Night.Ticks.ToString("D"), "Pec|folder", @"Pec\Mount1Logs|folder",
            $"{Curve}|10|{Night.Ticks:D}"
        ]);
    }
}
