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
using System.Text.RegularExpressions;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Infrastructure.Alerts;
using GS.Mounts.LocalServer.Hosting;
using GS.Mounts.Localization;
using GS.Mounts.WebUI.Layout;
using GS.Mounts.WebUI.ViewModels;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>
/// The colours of the levels of notice, asked for by the owner on 2026-12-28: critical red, errors orange, warnings
/// yellow, information blue and anything else green, in the Day and Dark themes; Dusk, Night and Custom keep theirs.
/// </summary>
public sealed class NoticeColourTests : IDisposable
{
    private readonly SessionHarness _h = new();
    private readonly AlertService _alerts;

    public NoticeColourTests() => _alerts = new AlertService(_h.Monitor, TimeProvider.System);

    public void Dispose() => _h.Dispose();

    private static string Root()
    {
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "GS.Mounts.sln"))) root = Path.GetDirectoryName(root)!;
        return root;
    }

    private static string Css() =>
        File.ReadAllText(Path.Combine(Root(), "src", "GS.Mounts.WebUI", "wwwroot", "app.css")).Replace("\r\n", "\n");

    // ---- The themes ----------------------------------------------------------------------------------------------

    // The variables a theme's block sets, over those of the block every theme starts from.
    private static Dictionary<string, string> Theme(string? theme)
    {
        var css = Css();
        var set = new Dictionary<string, string>();
        foreach (Match block in Regex.Matches(css, @"^(:root[^{\n]*)\{\n(.*?)^\}", RegexOptions.Multiline
                                                                              | RegexOptions.Singleline))
        {
            var selectors = block.Groups[1].Value.Split(',').Select(s => s.Trim()).ToList();
            if (!selectors.Contains(":root")
                && (theme is null || !selectors.Contains($":root[data-theme=\"{theme}\"]"))) continue;
            foreach (Match v in Regex.Matches(block.Groups[2].Value, @"(--[\w-]+):\s*([^;]+);"))
                set[v.Groups[1].Value] = v.Groups[2].Value.Trim();
        }
        return set;
    }

    private static string Colour(Dictionary<string, string> theme, string name)
    {
        var value = theme[name];
        return value.StartsWith("var(", StringComparison.Ordinal) ? Colour(theme, value[4..^1]) : value;
    }

    private static readonly string[] Levels =
        ["--level-critical", "--level-error", "--level-warning", "--level-info", "--level-other"];

    [Theory]
    [InlineData("dark", "#ef6461", "#f5852a", "#f5d33f", "#55a8ee", "#52b788")]
    [InlineData("day", "#b3261e", "#e8710a", "#e0b400", "#1565c0", "#1f7a52")]
    public void Day_and_Dark_give_each_level_its_own_colour(
        string theme, string critical, string error, string warning, string info, string other)
    {
        var colours = Theme(theme);

        Levels.Select(l => Colour(colours, l)).ShouldBe([critical, error, warning, info, other]);
    }

    // As they were before: the two red levels and the other messages in the theme's red, information in its grey.
    [Theory]
    [InlineData("dusk")]
    [InlineData("night")]
    [InlineData("custom")]
    public void Dusk_Night_and_Custom_keep_their_own_colours(string theme)
    {
        var colours = Theme(theme);

        Levels.Select(l => Colour(colours, l)).ShouldBe(
        [
            Colour(colours, "--red"), Colour(colours, "--red"), Colour(colours, "--yellow"),
            Colour(colours, "--mare"), Colour(colours, "--red")
        ]);
    }

    // Every marker of a level, in every place one is drawn.
    [Theory]
    [InlineData(".badge.{0}", "background")]
    [InlineData(".notice-count.{0}", "background")]
    [InlineData(".notice-slot-tab .tab-count.{0}", "background")]
    [InlineData(".alert-dot.{0}", "background")]
    [InlineData(".message.{0}", "border-left-color")]
    public void Each_marker_of_a_level_is_in_that_level_s_colour(string selector, string property)
    {
        var css = Css();
        // The dot beside a mount is for what needs attention, which information never does.
        string[] levels = selector.StartsWith(".alert-dot", StringComparison.Ordinal)
            ? ["critical", "error", "warning"]
            : ["critical", "error", "warning", "info"];

        foreach (var level in levels)
        {
            var rule = Regex.Match(css, $@"^{Regex.Escape(string.Format(selector, level))} \{{([^}}]*)\}}",
                RegexOptions.Multiline);
            rule.Success.ShouldBeTrue($"{selector} {level}");
            rule.Groups[1].Value.ShouldContain($"{property}: var(--level-{level})");
        }
    }

    [Fact]
    public void A_notice_s_row_and_pop_up_are_edged_in_its_level_s_colour()
    {
        var css = Css();
        // A warning is what the rows and the pop-up messages are edged in unless a rule says otherwise.
        foreach (var name in new[] { "alert-row", "toast" })
            Regex.IsMatch(css, $@"^\.{name} \{{[^}}]*border-left: 4px solid var\(--level-warning\)",
                RegexOptions.Multiline).ShouldBeTrue(name);
        foreach (var rule in new[]
                 {
                     ".alert-row.critical { border-left-color: var(--level-critical); }",
                     ".alert-row.error { border-left-color: var(--level-error); }",
                     ".alert-row.info { border-left-color: var(--level-info); }",
                     ".toast.error { border-left-color: var(--level-error); }",
                     ".toast.critical { border-color: var(--level-critical); "
                     + "border-left-color: var(--level-critical); }"
                 })
            css.ShouldContain(rule);
        // A message of no level is in the colour of anything else.
        Regex.IsMatch(css, @"^\.message \{[^}]*border-left: 4px solid var\(--level-other\)", RegexOptions.Multiline)
            .ShouldBeTrue();
    }

    // The hand control's window is 240 pixels wide: four counts would cover the mount's name.
    [Fact]
    public void A_narrow_window_counts_only_errors_and_critical_notices_where_it_has_any() =>
        Css().ShouldContain(
            "@media (max-width: 360px) {\n"
            + "    .alert-centre.floating .alert-badge:has(.badge.critical, .badge.error) .badge.warning,\n"
            + "    .alert-centre.floating .alert-badge:has(.badge.critical, .badge.error) .badge.info "
            + "{ display: none; }\n}");

    // ---- A message at the foot of a page -------------------------------------------------------------------------

    private ServiceProvider Services() => new ServiceCollection()
        .AddLogging(b => b.ClearProviders())
        .AddLocalization()
        .AddSingleton<IAlertService>(_alerts)
        .AddSingleton(new ClosedNotices())
        .AddSingleton(new AlertPreferences(() => true))
        .AddSingleton<NavigationManager>(new FixedPage("mount/1/pec"))
        .BuildServiceProvider();

    private sealed class FixedPage : NavigationManager
    {
        public FixedPage(string path) => Initialize("http://localhost/", "http://localhost/" + path);
    }

    // The level classes of the box of these words, as drawn; then, with close, its X pressed.
    private async Task<string> Box(
        string words, AlertSeverity? level = null, string? role = null, string kind = "message", bool close = false)
    {
        await using var services = Services();
        using var pages = new TestRenderer(services);
        await pages.Show(builder =>
        {
            builder.OpenComponent<Notice>(0);
            builder.AddComponentParameter(1, nameof(Notice.About), words);
            builder.AddComponentParameter(
                2, nameof(Notice.ChildContent), (RenderFragment)(content => content.AddContent(0, words)));
            builder.AddComponentParameter(3, nameof(Notice.Level), level);
            builder.AddComponentParameter(4, nameof(Notice.Role), role);
            builder.AddComponentParameter(5, nameof(Notice.Class), kind);
            builder.CloseComponent();
        });
        var page = (await pages.Read()).Elements;
        var box = page.Single(e => e.Is("notice"));
        var found = string.Join(' ', new[] { "critical", "error", "warning", "info" }.Where(box.Is));
        if (close) await pages.Fire(page.Single(e => e.Is("notice-close")));
        pages.Failures.ShouldBeEmpty();
        return found;
    }

    [Theory]
    [InlineData(null, null, "message", "")] // a hint: anything else, green
    [InlineData(null, "status", "message", "")]
    [InlineData(null, "alert", "message", "warning")] // a refusal or a failure
    [InlineData(AlertSeverity.Error, null, "message", "error")]
    [InlineData(AlertSeverity.Critical, "alert", "message", "critical")]
    [InlineData(null, "alert", "message ok", "")] // a success stays green
    public async Task A_box_that_no_notice_tells_of_takes_the_level_it_is_given(
        AlertSeverity? level, string? role, string kind, string expected) =>
        (await Box("Words no notice says.", level, role, kind)).ShouldBe(expected);

    // A mount's fault is shown in the words of its alert: the box takes its colour, a serial fault being an error and
    // any other fault critical, and closing it reads the notice.
    [Theory]
    [InlineData(AlertSeverity.Critical, "critical")]
    [InlineData(AlertSeverity.Error, "error")]
    public async Task A_message_in_the_words_of_an_alert_has_its_colour_and_closing_it_reads_the_notice(
        AlertSeverity severity, string expected)
    {
        _alerts.Raise(AlertCatalog.Fault(1, "Limit"), severity, 1, "Mount", "The mount stopped at a limit");

        (await Box("The mount stopped at a limit", AlertSeverity.Critical, close: true)).ShouldBe(expected);

        _alerts.All().ShouldHaveSingleItem().Acknowledged.ShouldBeTrue();
    }

    [Fact]
    public async Task Words_of_another_mount_s_alert_are_left_alone()
    {
        _alerts.Raise(AlertCatalog.Fault(2, "Limit"), AlertSeverity.Critical, 2, "Mount", "Stopped at a limit");

        (await Box("Stopped at a limit", close: true)).ShouldBe("");

        _alerts.All().ShouldHaveSingleItem().Unread.ShouldBeTrue();
    }

    // A fault, a failed connection and a stale position are said by the mount's state, not by a page's refusal, so
    // each box of them says its own level. Read from the pages as written.
    [Fact]
    public void Every_box_of_a_mount_s_fault_failure_or_stale_position_says_its_level()
    {
        var pages = Directory.GetFiles(Path.Combine(Root(), "src", "GS.Mounts.WebUI", "Pages"), "*.razor");
        var boxes = pages
            .SelectMany(p => Regex.Matches(File.ReadAllText(p), "<Notice[^\n]*\\.(failure|fault|stale)\"\\)\"[^\n]*"))
            .ToList();

        boxes.Count.ShouldBe(13);
        foreach (var box in boxes)
        {
            var level = box.Groups[1].Value switch { "failure" => "Error", "fault" => "Critical", _ => "Warning" };
            box.Value.ShouldContain($"Level=\"AlertSeverity.{level}\"");
        }
    }

    // ---- The tray ------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(AlertSeverity.Warning, TrayLevel.Warning)]
    [InlineData(AlertSeverity.Error, TrayLevel.Error)]
    [InlineData(AlertSeverity.Critical, TrayLevel.Critical)]
    public void The_tray_goes_by_the_worst_thing_still_so(AlertSeverity worst, TrayLevel expected)
    {
        _alerts.Raise("a", AlertSeverity.Warning, 1, "Mount", "a");
        _alerts.Raise("b", worst, 2, "Mount", "b");

        TrayState.Of(_alerts.All()).Level.ShouldBe(expected);
    }
}
