// Copyright(C) 2019-2026 Rob Morgan (robert.morgan.e@gmail.com). Licensed under the GNU GPL v3 or later.
using System.Text.RegularExpressions;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>Every button of the pages says what it does when pointed at, in every language.</summary>
public sealed class ButtonTipTests
{
    private static string Source(string folder)
    {
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "GS.Mounts.sln"))) root = Path.GetDirectoryName(root)!;
        return Path.Combine(root, "src", folder);
    }

    private static IEnumerable<(string Name, string Text)> Pages() =>
        Directory.EnumerateFiles(Source("GS.Mounts.WebUI"), "*.razor", SearchOption.AllDirectories)
            .Where(f => !f.Split(Path.DirectorySeparatorChar).Any(part => part is "bin" or "obj" or "Help"))
            .Select(f => (Path.GetFileName(f), File.ReadAllText(f)));

    [Fact]
    public void Every_button_has_a_tooltip()
    {
        var without = new List<string>();
        var seen = 0;
        foreach (var (name, text) in Pages())
        {
            // A button of the Actions card takes the tooltip of its place, which also tells what is under way.
            var covered = Regex.Replace(text, "<ActionState\\b.*?</ActionState>",
                m => m.Value.Contains("Hint=") || m.Value.Contains("Title=") ? "" : m.Value, RegexOptions.Singleline);
            // A button inside a help wrapper has its explanation behind the "?" beside it.
            covered = Regex.Replace(covered, "<FieldHelp\\b.*?</FieldHelp>", "", RegexOptions.Singleline);
            foreach (Match button in Regex.Matches(covered, "<(button|ConfirmButton)\\b(?:\"[^\"]*\"|'[^']*'|[^\"'>])*>"))
            {
                seen++;
                if (!Regex.IsMatch(button.Value, "\\s(title|Title|Hint)=")) without.Add($"{name}: {button.Value}");
            }
        }

        seen.ShouldBeGreaterThan(100);
        without.ShouldBeEmpty(string.Join(Environment.NewLine, without));
    }

    [Theory]
    [InlineData("Strings.resx")]
    [InlineData("Strings.de-DE.resx")]
    [InlineData("Strings.fr-FR.resx")]
    [InlineData("Strings.it-IT.resx")]
    [InlineData("Strings.zh-CN.resx")]
    public void Every_tooltip_has_its_words(string file)
    {
        var words = File.ReadAllText(Path.Combine(Source("GS.Mounts.Localization"), file));

        var wanted = Pages().SelectMany(p => Regex.Matches(p.Text, "\"(Hint[A-Z]\\w*)\"").Select(m => m.Groups[1].Value))
            .Distinct().ToList();

        wanted.Count.ShouldBeGreaterThan(50);
        wanted.Where(key => !words.Contains($"name=\"{key}\"")).ShouldBeEmpty();
    }
}
