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
using GS.Mounts.LocalServer.Hosting;
using GS.Mounts.LocalServer.Web;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>What a developer's choice of data is, and the tray's way back from it (spec section 14.1.5).</summary>
public sealed class TraySupportTests : IDisposable
{
    private readonly string _base = Path.Combine(Path.GetTempPath(), "gsm-tray-" + Guid.NewGuid().ToString("N"));
    private readonly SessionHarness _h = new();
    private readonly ServerLifetime _lifetime;
    private readonly List<string> _asked = [];
    private readonly string _normal;
    private bool _answer;

    public TraySupportTests()
    {
        _normal = Path.Combine(_base, "normal");
        _lifetime = new ServerLifetime(_h.Clock, false, () => false, () => null, () => { });
    }

    public void Dispose()
    {
        _lifetime.Dispose();
        _h.Dispose();
        if (Directory.Exists(_base)) Directory.Delete(_base, recursive: true);
    }

    private SupportChoices Choices => new(_normal);

    private string OverrideFile => Path.Combine(_normal, "datadir.override");

    private string Support(string name = "theirs", bool withSettings = true)
    {
        var folder = Directory.CreateDirectory(Path.Combine(_base, name)).FullName;
        if (withSettings) File.WriteAllText(Path.Combine(folder, "settings.json"), "{ \"schemaVersion\": 2 }");
        return folder;
    }

    private TrayMenu Menu(bool overridden = false) => new(
        _h.Slots, _lifetime,
        question =>
        {
            _asked.Add(question);
            return _answer;
        },
        _ => { }, null, developer: new DeveloperMenu(Choices, overridden));

    private DataLocation NextStart() =>
        DataLocation.Resolve(CommandLine.Parse([]), _normal, Path.Combine(_base, "logs"));

    [Fact]
    public void Developer_options_are_off_until_chosen_and_kept_outside_the_settings()
    {
        Choices.ShowDeveloperOptions.ShouldBeFalse();

        Choices.ShowDeveloperOptions = true;

        Choices.ShowDeveloperOptions.ShouldBeTrue();
        File.ReadAllText(Path.Combine(_normal, "support.json")).ShouldContain("showDeveloperOptions");
        File.Exists(Path.Combine(_normal, "settings.json")).ShouldBeFalse();
    }

    [Fact]
    public void A_damaged_support_file_leaves_the_options_off()
    {
        Directory.CreateDirectory(_normal);
        File.WriteAllText(Path.Combine(_normal, "support.json"), "damaged");

        (Choices.ShowDeveloperOptions, Choices.Recent.Count).ShouldBe((false, 0));
    }

    [Fact]
    public void The_last_five_folders_are_kept_newest_first_and_none_twice()
    {
        var folders = Enumerable.Range(1, 6).Select(i => Support($"copy {i}")).ToArray();

        foreach (var folder in folders) Choices.Use(folder);
        Choices.Use(folders[3].ToUpperInvariant());

        Choices.Recent.Count.ShouldBe(5);
        Choices.Recent[0].ShouldBe(folders[3], StringCompareShould.IgnoreCase);
        Choices.Recent.Skip(1).ShouldBe([folders[5], folders[4], folders[2], folders[1]]);
    }

    [Fact]
    public void Simulate_all_is_the_second_line_and_goes_with_or_without_a_folder()
    {
        Choices.SetSimulateAll(true);
        File.ReadAllLines(OverrideFile).ShouldBe(["", "simulate-all"]);
        NextStart().ShouldBe(new DataLocation(_normal, Path.Combine(_base, "logs"), null, null, true));

        var folder = Support();
        Choices.Use(folder);
        File.ReadAllLines(OverrideFile).ShouldBe([folder, "simulate-all"]);
        Choices.SetSimulateAll(false);
        File.ReadAllLines(OverrideFile).ShouldBe([folder]);
    }

    [Fact]
    public void Turning_simulation_off_with_no_folder_removes_the_file()
    {
        Choices.SetSimulateAll(true);

        Choices.SetSimulateAll(false);

        File.Exists(OverrideFile).ShouldBeFalse();
        NextStart().Error.ShouldBeNull();
    }

    [Theory]
    [InlineData("folder")]
    [InlineData("simulate")]
    public void The_way_back_is_offered_while_support_data_or_simulation_is_chosen(string chosen)
    {
        var menu = Menu();
        menu.OverrideActive.ShouldBeFalse();

        if (chosen == "folder") Choices.Use(Support());
        else Choices.SetSimulateAll(true);

        menu.OverrideActive.ShouldBeTrue();
    }

    [Fact]
    public void The_way_back_removes_the_choice_and_asks_to_restart()
    {
        Choices.Use(Support());
        Choices.SetSimulateAll(true);
        var menu = Menu();

        menu.UseOwnData().ShouldBeNull();

        File.Exists(OverrideFile).ShouldBeFalse();
        menu.OverrideActive.ShouldBeFalse();
        _asked.ShouldHaveSingleItem().ShouldStartWith("Restart now?");
        // Later: nothing ends, and the next start takes it up.
        _lifetime.ShutdownRequested.IsSet.ShouldBeFalse();
    }

    [Fact]
    public void A_run_overridden_from_the_command_line_offers_the_way_back() =>
        Menu(overridden: true).OverrideActive.ShouldBeTrue();

    [Fact]
    public void Restarting_now_stops_the_mounts_and_asks_for_a_new_start()
    {
        _h.Slots[1].Connect(1);
        _h.Slots[1].Connect(2);
        _h.Slots[1].Connect(MountPanel.Client);
        var stops = _h.Slots[1].Stops;
        _answer = true;

        Menu().UseOwnData();

        // The pages' own connection is not a COM client.
        var question = _asked.ShouldHaveSingleItem();
        question.ShouldContain("will be disconnected");
        question.ShouldContain("2");
        (_lifetime.RestartRequested, _lifetime.ShutdownRequested.IsSet, _lifetime.ConfirmShutdown())
            .ShouldBe((true, true, true));
        _h.Slots[1].ComClientCount.ShouldBe(2);
    }

    [Fact]
    public void With_only_the_pages_connected_there_is_no_warning()
    {
        _h.Slots[1].Connect(MountPanel.Client);

        Menu().UseOwnData();

        _asked.ShouldHaveSingleItem().ShouldNotContain("disconnected");
    }

    [Fact]
    public void An_exit_is_not_a_restart()
    {
        _lifetime.RequestShutdown();

        _lifetime.RestartRequested.ShouldBeFalse();
    }

    [Theory]
    [InlineData(new[] { "-Embedding", "/datadir", "C:\\x", "/simulate-all" }, new[] { "/noopen" })]
    [InlineData(new[] { "-Embedding", "/de" }, new[] { "/de", "/noopen" })]
    public void A_restart_is_by_hand_and_leaves_the_data_choice_to_the_file(string[] started, string[] again) =>
        CommandLine.Parse(started).ForRestart().ShouldBe(again);

    [Fact]
    public async Task The_settings_page_says_what_the_network_needs_and_offers_the_package_at_its_foot()
    {
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(
            port, new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock),
            server: new ServerSetup(_h.Settings, _h.Clock, port, slots: _h.Slots),
            support: new SupportTools(null, "", null, false, _ => { }, Choices));
        using var client = new HttpClient { BaseAddress = host.Address };

        var page = WebUtility.HtmlDecode(await client.GetStringAsync("/settings"));

        page.ShouldNotContain("support-card");
        page.ShouldNotContain(">Support</h3>");
        var server = System.Text.RegularExpressions.Regex.Match(page, "<section[^>]*>\\s*<h3>Server</h3>.*?</section>",
            System.Text.RegularExpressions.RegexOptions.Singleline).Value;
        // So is the note about the network.
        server.ShouldContain("<p>Lets a phone or tablet on your network use the hand control page at /hc. It needs a PIN, and a restart to take effect.</p>");
        server.ShouldNotContain("<small>Lets a phone");
        // The package is made from the row at the foot of the page.
        var foot = System.Text.RegularExpressions.Regex.Match(page, "<div class=\"row actions sticky\">(.*?)</div>",
            System.Text.RegularExpressions.RegexOptions.Singleline).Groups[1].Value;
        var button = System.Text.RegularExpressions.Regex.Match(foot, "<button[^>]*class=\"support-package\"[^>]*>(.*?)</button>",
            System.Text.RegularExpressions.RegexOptions.Singleline);
        button.Groups[1].Value.Trim().ShouldBe("Create support package");
        button.Value.ShouldContain("never the access code");
    }
}
