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

using System.IO.Compression;
using System.Net;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using GS.Mounts.WebUI.Help;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The support skill for Claude, shipped with the program (skills/gs-mounts-support).</summary>
public sealed class SupportSkillTests
{
    private static string Read(params string[] path)
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "GS.Mounts.sln")))
            folder = folder.Parent;
        return File.ReadAllText(Path.Combine([folder.ShouldNotBeNull().FullName, .. path])).ReplaceLineEndings("\n");
    }

    // A release sets the version, so it cannot be made without the reference being looked at again.
    [Fact]
    public void The_reference_is_for_the_version_being_built()
    {
        var version = Regex.Match(Read("Directory.Build.props"), "<Version>([^<]*)</Version>").Groups[1].Value;

        Read("skills", "gs-mounts-support", "reference.md")
            .ShouldContain($"**Applies to:** GreenSwamp Mounts {version}\n");
    }

    // What it puts in bold is what the program shows, so that a name changed or taken away is noticed.
    [Fact]
    public void The_names_in_the_reference_are_names_the_program_shows()
    {
        var texts = XDocument.Parse(Read("src", "GS.Mounts.Localization", "Strings.resx")).Root!.Elements("data")
            .Select(data => data.Element("value")?.Value ?? "");
        var help = Regex.Replace(Read("src", "GS.Mounts.WebUI", "Help", "HelpEn.razor"), "<[^>]+>", "");
        var shown = Regex.Replace(string.Join('\n', texts.Append(WebUtility.HtmlDecode(help))), @"\s+", " ");

        // Bold that ends in a colon heads a paragraph of the reference's own.
        var names = Regex.Matches(Read("skills", "gs-mounts-support", "reference.md"), @"\*\*([^*]+)\*\*")
            .Select(m => Regex.Replace(m.Groups[1].Value, @"\s+", " "))
            .Where(name => !name.EndsWith(':'));

        names.Distinct().Where(name => !shown.Contains(name, StringComparison.Ordinal)).ShouldBeEmpty();
    }

    // It comes with the program, where the help says it is.
    [Fact]
    public void The_skill_comes_with_the_program()
    {
        using var zip = ZipFile.OpenRead(SupportSkill.Zip);

        foreach (var file in new[] { "SKILL.md", "reference.md" })
        {
            using var inside = new StreamReader(zip.GetEntry($"gs-mounts-support/{file}").ShouldNotBeNull().Open());
            inside.ReadToEnd().ReplaceLineEndings("\n").ShouldBe(Read("skills", "gs-mounts-support", file));
        }
    }

    // What Claude asks of a skill that is uploaded to it.
    [Fact]
    public void The_skill_can_be_uploaded()
    {
        var head = Regex.Match(Read("skills", "gs-mounts-support", "SKILL.md"), "^---\n(.*?)\n---\n",
            RegexOptions.Singleline).Groups[1].Value;

        Regex.Match(head, "^name: (.*)$", RegexOptions.Multiline).Groups[1].Value.ShouldBe("gs-mounts-support");
        var description = Regex.Match(head, "^description: (.*)$", RegexOptions.Multiline).Groups[1].Value;
        description.Length.ShouldBeInRange(1, 1024);
        description.ShouldNotContain("<");
        description.ShouldNotContain(": ");
    }
}
