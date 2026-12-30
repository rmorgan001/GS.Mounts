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
using System.Net;
using System.Text.RegularExpressions;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.LocalServer.Hosting;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>
/// The Developer card of Server Settings (spec section 14.1.5): the developer's tick, the test notices, running on a
/// folder of support data and simulating every mount. A choice of data is for the next start: nothing restarts.
/// </summary>
public sealed class DeveloperCardTests : IDisposable
{
    private readonly string _base = Path.Combine(Path.GetTempPath(), "gsm-dev-" + Guid.NewGuid().ToString("N"));
    private readonly string _here = "gsm-dev-here-" + Guid.NewGuid().ToString("N");
    private readonly SessionHarness _h = new();
    private readonly string _normal;
    private readonly List<string> _failed = [];

    public DeveloperCardTests() => _normal = Path.Combine(_base, "normal");

    public void Dispose()
    {
        _h.Dispose();
        if (Directory.Exists(_base)) Directory.Delete(_base, recursive: true);
        if (Directory.Exists(_here)) Directory.Delete(_here, recursive: true);
    }

    private SupportChoices Choices => new(_normal);

    private string OverrideFile => Path.Combine(_normal, "datadir.override");

    private SupportTools Tools(string? inUse = null, bool simulating = false) =>
        new(null, "", inUse, simulating, _ => { }, Choices);

    private string Support(string name = "theirs", bool withSettings = true)
    {
        var folder = Directory.CreateDirectory(Path.Combine(_base, name)).FullName;
        if (withSettings) File.WriteAllText(Path.Combine(folder, "settings.json"), "{ \"schemaVersion\": 2 }");
        return folder;
    }

    /// <summary>
    /// A folder of support data under the folder the tests run from, by its name alone. The temporary folder will
    /// not do: it may be on another drive, and no relative path leads from one drive to another.
    /// </summary>
    private string SupportNamedFromHere()
    {
        Directory.CreateDirectory(_here);
        File.WriteAllText(Path.Combine(_here, "settings.json"), "{ \"schemaVersion\": 2 }");
        return _here;
    }

    private DataLocation NextStart() =>
        DataLocation.Resolve(CommandLine.Parse([]), _normal, Path.Combine(_base, "logs"));

    private DeveloperViewModel View(ISupport support) => new(support, key => key, _failed.Add);

    // ---- What the card does -----------------------------------------------------------------------------

    [Fact]
    public void A_folder_chosen_is_used_from_the_next_start_and_waits_for_a_restart()
    {
        var folder = Support();
        var tools = Tools();
        var view = View(tools);
        view.Folder = folder;

        view.Use(view.Folder);

        _failed.ShouldBeEmpty();
        view.Folder.ShouldBe("");
        File.ReadAllLines(OverrideFile).ShouldBe([folder]);
        (tools.NextSupportFolder, tools.RestartNeeded).ShouldBe((folder, true));
        tools.RecentSupportFolders.ShouldBe([folder]);
        NextStart().SupportPath.ShouldBe(folder);
    }

    [Fact]
    public void A_path_copied_from_Explorer_with_its_quotes_is_taken()
    {
        var folder = Support("their data");
        var tools = Tools();

        View(tools).Use($"  \"{folder}\" ");

        _failed.ShouldBeEmpty();
        tools.NextSupportFolder.ShouldBe(folder);
    }

    [Theory]
    [InlineData("none", "DeveloperNoSettings")]
    [InlineData("own", "DeveloperOwnFolder")]
    [InlineData("relative", "DeveloperNoSettings")]
    [InlineData("empty", "DeveloperNoSettings")]
    public void A_folder_that_cannot_be_used_is_refused_in_words_and_changes_nothing(string which, string words)
    {
        Directory.CreateDirectory(_normal);
        File.WriteAllText(Path.Combine(_normal, "settings.json"), "{}");
        var typed = which switch
        {
            "none" => Support(withSettings: false),
            "own" => _normal,
            // A folder that is there, named from wherever the server happens to stand.
            "relative" => SupportNamedFromHere(),
            _ => ""
        };
        if (which == "relative")
        {
            Path.IsPathFullyQualified(typed).ShouldBeFalse();
            File.Exists(Path.Combine(typed, "settings.json")).ShouldBeTrue();
        }
        var tools = Tools();
        var view = View(tools);
        view.Folder = typed;

        view.Use(view.Folder);

        _failed.ShouldBe([words]);
        view.Folder.ShouldBe(typed);
        File.Exists(OverrideFile).ShouldBeFalse();
        (tools.RestartNeeded, tools.RecentSupportFolders.Count).ShouldBe((false, 0));
    }

    [Fact]
    public void Simulating_all_is_for_the_next_start_and_taking_it_back_needs_no_restart()
    {
        var tools = Tools();
        var view = View(tools);

        view.SimulateAll(true);

        (tools.NextSimulatingAll, tools.RestartNeeded).ShouldBe((true, true));
        File.ReadAllLines(OverrideFile).ShouldBe(["", "simulate-all"]);

        view.SimulateAll(false);

        (tools.NextSimulatingAll, tools.RestartNeeded).ShouldBe((false, false));
        File.Exists(OverrideFile).ShouldBeFalse();
    }

    [Fact]
    public void Going_back_to_your_own_data_from_a_run_on_support_data_waits_for_a_restart()
    {
        var folder = Support();
        Choices.Use(folder);
        Choices.SetSimulateAll(true);
        // Started as the file asked.
        var tools = Tools(folder, simulating: true);
        tools.RestartNeeded.ShouldBeFalse();

        View(tools).OwnData();

        File.Exists(OverrideFile).ShouldBeFalse();
        (tools.NextSupportFolder, tools.NextSimulatingAll, tools.RestartNeeded).ShouldBe((null, false, true));
    }

    [Fact]
    public void A_choice_that_cannot_be_saved_is_told()
    {
        // A folder where the file belongs, which no file can be written over.
        Directory.CreateDirectory(OverrideFile);
        var view = View(Tools());

        view.SimulateAll(true);

        _failed.ShouldHaveSingleItem();
    }

    // ---- The page ---------------------------------------------------------------------------------------

    private async Task<string> Page(ISupport support)
    {
        var port = TestPort.Next();
        var alerts = new Infrastructure.Alerts.AlertService(_h.Monitor, _h.Clock, null);
        await using var host = await WebUiHost.StartAsync(
            port, new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock),
            server: new ServerSetup(_h.Settings, _h.Clock, port, slots: _h.Slots), support: support, alerts: alerts);
        using var client = new HttpClient { BaseAddress = host.Address };
        return WebUtility.HtmlDecode(await client.GetStringAsync("/settings"));
    }

    private static string Card(string page, string name) => Regex.Match(page,
        $"<section data-card=\"{name}\"[^>]*>.*?</section>", RegexOptions.Singleline).Value;

    // The controls a card holds, by name.
    private static string[] Named(string html) =>
        [.. Regex.Matches(html, "<(?:input|button)[^>]*\\bname=\"([^\"]+)\"").Select(m => m.Groups[1].Value).Distinct()];

    [Fact]
    public async Task The_card_comes_last_and_holds_only_the_tick_until_it_is_ticked()
    {
        var page = await Page(Tools());

        var card = Card(page, "developer");
        card.ShouldContain(">Developer</h3>");
        Named(card).ShouldBe(["ShowDeveloperOptions"]);
        card.ShouldNotContain("name=\"ShowDeveloperOptions\" checked");
        page.IndexOf("data-card=\"developer\"", StringComparison.Ordinal)
            .ShouldBeGreaterThan(page.IndexOf("data-card=\"ascom\"", StringComparison.Ordinal));
        Card(page, "alerts").ShouldNotContain("Developer");
        page.ShouldNotContain("<small>Shows the developer");
        Regex.Match(card, "<p>([^<]*)</p>").Groups[1].Value.ShouldStartWith("Shows the developer’s tools on this card");
    }

    [Fact]
    public async Task Ticked_the_card_holds_every_developer_tool()
    {
        var folder = Support("their data");
        Choices.ShowDeveloperOptions = true;
        Choices.Use(folder);

        var card = Card(await Page(Tools()), "developer");

        Named(card).ShouldBe([
            "ShowDeveloperOptions", "TestNotices", "SupportFolder", "UseSupportData", "RecentFolder", "SimulateAll",
            "UseOwnData"
        ]);
        card.ShouldContain($">{folder}</button>");
        card.ShouldContain($"After a restart: support data from {folder}");
        // The server was started with the choice already there, so nothing waits.
        card.ShouldNotContain("Restart the server to apply this");
    }

    [Fact]
    public async Task A_choice_made_since_the_start_says_to_restart_the_server()
    {
        Choices.ShowDeveloperOptions = true;
        var tools = Tools();
        tools.SetSimulateAll(true);

        var card = Card(await Page(tools), "developer");

        card.ShouldContain("Restart the server to apply this: exit it from its tray icon, then start it again.");
        card.ShouldContain("name=\"SimulateAll\" checked");
    }

    [Fact]
    public async Task Unticked_with_a_choice_waiting_the_way_back_still_shows()
    {
        var tools = Tools();
        tools.SetSimulateAll(true);

        var card = Card(await Page(tools), "developer");

        Named(card).ShouldBe(["ShowDeveloperOptions", "UseOwnData"]);
    }
}
