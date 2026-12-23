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
using GS.Mounts.Abstractions.Health;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Domain;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.Tours;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The Overview with health in it (docs/specs/mount-health.md).</summary>
public sealed class OverviewHealthTests : IDisposable
{
    // The real directory, but with rows of the test's choosing.
    private sealed class Rows(ISlotDirectory inner, IReadOnlyList<SlotOverview> rows) : ISlotDirectory
    {
        public IReadOnlyList<SlotOverview> Overview() => rows;
        public string? Warning => null;
        public IMountPanel Panel(int slot) => inner.Panel(slot);
        public void StopAll() => inner.StopAll();
        public List<int> Cleared { get; } = [];
        public void ClearEpisodes(int slot) => Cleared.Add(slot);
    }

    private readonly SessionHarness _h = new();

    public void Dispose() => _h.Dispose();

    private static SlotOverview Row(
        int slot, OverallHealth overall, string reason, int open = 0, double? achieved = null, double? target = null,
        HealthStatus poll = HealthStatus.Unknown, string? driver = "Simulator", int clients = 0,
        HealthEpisodes? episodes = null) =>
        new(slot, driver is null ? "" : "EQ6-R", driver, driver is null ? null : "COM5",
            LinkState.Connected, clients + 1, 12.5, "an old fault", ControlMode.Shared,
            new MountHealth(slot, overall, reason, [], DateTime.UtcNow), open, achieved, target, poll, clients, episodes);

    private static readonly DateTime Began = DateTime.UtcNow;

    private static readonly SlotOverview[] All =
    [
        Row(1, OverallHealth.Green, "OK \u00b7 3 clients", achieved: 50.4, target: 50, poll: HealthStatus.Ok, clients: 3),
        Row(2, OverallHealth.Amber, "Amber: poll rate 62% of target", open: 2, achieved: 81, target: 50,
            poll: HealthStatus.Warning,
            episodes: new HealthEpisodes(1, OverallHealth.Amber, Began, TimeSpan.FromSeconds(45), TimeSpan.Zero)),
        Row(3, OverallHealth.Red, "Red: serial fault, reconnecting", achieved: 120, target: 50,
            poll: HealthStatus.Error,
            episodes: new HealthEpisodes(2, OverallHealth.Red, Began, TimeSpan.FromMinutes(4), TimeSpan.FromMinutes(7))),
        Row(4, OverallHealth.Grey, "Not connected",
            episodes: new HealthEpisodes(3, OverallHealth.Amber, Began.AddDays(-2), TimeSpan.FromMinutes(65), TimeSpan.Zero)),
        Row(5, OverallHealth.Grey, "Not configured", driver: null)
    ];

    private async Task<string> Page(IReadOnlyList<SlotOverview>? rows = null)
    {
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(
            port, new Rows(new SlotDirectory(_h.Slots, _h.Settings), rows ?? All), _h.Monitor, new CircuitTracker(_h.Clock));
        using var client = new HttpClient { BaseAddress = host.Address };
        var page = WebUtility.HtmlDecode(await client.GetStringAsync("/"));
        return Regex.Match(page, "<table class=\"overview\".*?</table>", RegexOptions.Singleline).Value;
    }

    private static string Text(string html) =>
        Regex.Replace(Regex.Replace(html, "<!--.*?-->|<[^>]+>", " ", RegexOptions.Singleline), @"\s+", " ").Trim();

    private static string[] RowsOf(string table) =>
        [.. Regex.Matches(table, "<tr[ >].*?</tr>", RegexOptions.Singleline).Select(m => m.Value).Skip(1)];

    [Fact]
    public async Task With_no_pointing_model_running_the_table_has_no_pointing_column()
    {
        var table = await Page();

        table.ShouldNotContain("overview-pointing");
    }

    [Fact]
    public async Task A_mount_with_a_pointing_model_shows_its_status_badge_with_the_reason_to_hand_and_the_others_show_nothing()
    {
        var rows = new[]
        {
            All[0] with { Pointing = new PointingModelState { Enabled = true, Included = 2 } },
            All[1] with { Pointing = new PointingModelState { Enabled = true, Fitted = true, PolarTrusted = true, MeasurementTrusted = true } },
            All[2] with { Pointing = new PointingModelState { Enabled = true, Fitted = true, Suspect = true, SuspectReason = "Moved" } },
            All[3]
        };

        var table = await Page(rows);

        var cells = Regex.Matches(table, "<td class=\"overview-pointing\"[^>]*>.*?</td>", RegexOptions.Singleline).Select(m => m.Value).ToList();
        cells.Count.ShouldBe(4);
        Text(cells[0]).ShouldBe("Collecting syncs");
        cells[0].ShouldContain("pm-status collecting");
        cells[0].ShouldContain("title=\"Take 3 more syncs");
        Text(cells[1]).ShouldBe("Measurement Trusted");
        cells[1].ShouldContain("title=\"Suitable as a measurement");
        Text(cells[2]).ShouldBe("Suspect");
        cells[2].ShouldContain("pm-status suspect");
        Text(cells[3]).ShouldBe("");
    }

    [Fact]
    public async Task The_Overview_tour_explains_the_health_and_Last_Captured_cells_and_both_are_on_the_page()
    {
        var table = await Page();

        var keys = TourSteps.Overview.Select(x => x.Key).ToArray();
        keys.Take(3).ShouldBe(["OverviewTable", "OverviewHealth", "OverviewEpisodes"]);
        // Each cell the tour points at is in the table.
        table.ShouldContain("<td class=\"health\"");
        table.ShouldContain("<td class=\"episodes\"");
        TourSteps.Overview.Single(x => x.Key == "OverviewHealth").Selector.ShouldBe("table.overview td.health");
        TourSteps.Overview.Single(x => x.Key == "OverviewEpisodes").Selector.ShouldBe("table.overview td.episodes");
    }

    [Fact]
    public async Task It_has_the_six_columns_in_order()
    {
        var table = await Page();

        Regex.Matches(table, "<th[^>]*>(.*?)</th>", RegexOptions.Singleline).Select(m => Text(m.Groups[1].Value))
            .ShouldBe(["Health", "Last Captured", "Mount", "Mount \u00b7 driver \u00b7 port", "Clients",
                "Poll (actual / target)"]);
        table.ShouldNotContain("an old fault");
        table.ShouldNotContain("12.5");
        table.ShouldNotContain("Shared");
    }

    [Fact]
    public async Task Every_state_is_said_in_words()
    {
        var rows = RowsOf(await Page());

        rows.Length.ShouldBe(5);
        foreach (var (row, said) in rows.Zip(All))
        {
            Text(row).ShouldContain(said.Health!.Reason);
            row.ShouldContain($"health-{said.Health.Overall}");
        }
    }

    [Fact]
    public async Task Open_alerts_are_counted_and_lead_to_that_mounts_notices()
    {
        var rows = RowsOf(await Page());

        Text(rows[1]).ShouldContain("\u26a0 2");
        rows[1].ShouldContain("href=\"notices?slot=2\"");
        rows[0].ShouldNotContain("\u26a0");
    }

    [Fact]
    public async Task The_poll_cell_takes_its_colour_from_the_check()
    {
        var rows = RowsOf(await Page());

        string Poll(int row) => Regex.Match(rows[row], "<td class=\"poll[^\"]*\"[^>]*>.*?</td>", RegexOptions.Singleline).Value;
        Poll(0).ShouldContain("poll-Ok");
        Text(Poll(0)).ShouldBe("50 / 50 ms");
        Poll(1).ShouldContain("poll-Warning");
        Text(Poll(1)).ShouldBe("81 / 50 ms");
        Poll(2).ShouldContain("poll-Error");
        Text(Poll(3)).ShouldBe("\u2014");
    }

    [Fact]
    public async Task The_mount_is_named_linked_and_described()
    {
        var rows = RowsOf(await Page());

        rows[0].ShouldContain("href=\"mount/1\"");
        Text(rows[0]).ShouldContain("GS Mount 1");
        Text(rows[0]).ShouldContain("ASCOM.GS.Mount1.Telescope");
        Text(rows[0]).ShouldContain("EQ6-R \u00b7 Simulator \u00b7 COM5");
        Text(rows[0]).ShouldContain(" 3 ");
        Text(rows[4]).ShouldContain("\u2014");
    }

    private static string Episodes(string row) =>
        Regex.Match(row, "<td class=\"episodes\"[^>]*>.*?</td>", RegexOptions.Singleline).Value;

    [Fact]
    public async Task A_mount_with_nothing_to_report_has_an_empty_cell_and_no_button()
    {
        var rows = RowsOf(await Page());

        Text(Episodes(rows[0])).ShouldBeEmpty();
        Episodes(rows[0]).ShouldNotContain("<button");
        Text(Episodes(rows[4])).ShouldBeEmpty();
    }

    [Fact]
    public async Task The_cell_is_only_the_worst_colour_and_how_many_times()
    {
        var rows = RowsOf(await Page());

        Text(Episodes(rows[1])).ShouldBe("Amber \u00d71");
        Text(Episodes(rows[2])).ShouldBe("Red \u00d72");
        Text(Episodes(rows[3])).ShouldBe("Amber \u00d73");
    }

    [Fact]
    public async Task The_colour_is_a_word_as_well_as_a_dot()
    {
        var rows = RowsOf(await Page());

        Episodes(rows[2]).ShouldContain("episodes-open health-Red");
        Episodes(rows[2]).ShouldContain("health-dot");
        Episodes(rows[1]).ShouldContain("episodes-open health-Amber");
    }

    [Fact]
    public async Task The_cell_is_a_button_that_opens_the_details_and_has_no_clear_button_of_its_own()
    {
        var rows = RowsOf(await Page());

        var button = Regex.Match(Episodes(rows[2]), "<button[^>]*>.*?</button>", RegexOptions.Singleline).Value;
        button.ShouldContain("episodes-open");
        button.ShouldContain("title=\"");
        Text(Episodes(rows[2])).ShouldNotContain("Clear");
    }

    [Fact]
    public void Opening_the_details_remembers_the_slot_and_closing_forgets_it()
    {
        var view = new GS.Mounts.WebUI.ViewModels.OverviewViewModel(new Rows(new SlotDirectory(_h.Slots, _h.Settings), All));

        view.ShowEpisodes(3);
        view.EpisodesSlot.ShouldBe(3);
        view.CloseEpisodes();

        view.EpisodesSlot.ShouldBeNull();
    }

    [Fact]
    public void Clearing_goes_to_the_directory_reads_again_and_closes_the_details()
    {
        var directory = new Rows(new SlotDirectory(_h.Slots, _h.Settings), All);
        var view = new GS.Mounts.WebUI.ViewModels.OverviewViewModel(directory);
        view.ShowEpisodes(3);

        view.ClearEpisodes(3);

        directory.Cleared.ShouldBe([3]);
        view.Slots.Count.ShouldBe(5);
        view.EpisodesSlot.ShouldBeNull();
    }
}
