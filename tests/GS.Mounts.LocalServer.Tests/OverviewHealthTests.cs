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
    }

    private readonly SessionHarness _h = new();

    public void Dispose() => _h.Dispose();

    private static SlotOverview Row(
        int slot, OverallHealth overall, string reason, int open = 0, double? achieved = null, double? target = null,
        HealthStatus poll = HealthStatus.Unknown, string? driver = "Simulator", int clients = 0) =>
        new(slot, driver is null ? "" : "EQ6-R", driver, driver is null ? null : "COM5",
            LinkState.Connected, clients + 1, 12.5, "an old fault", ControlMode.Shared,
            new MountHealth(slot, overall, reason, [], DateTime.UtcNow), open, achieved, target, poll, clients);

    private static readonly SlotOverview[] All =
    [
        Row(1, OverallHealth.Green, "OK \u00b7 3 clients", achieved: 50.4, target: 50, poll: HealthStatus.Ok, clients: 3),
        Row(2, OverallHealth.Amber, "Amber: poll rate 62% of target", open: 2, achieved: 81, target: 50,
            poll: HealthStatus.Warning),
        Row(3, OverallHealth.Red, "Red: serial fault, reconnecting", achieved: 120, target: 50,
            poll: HealthStatus.Error),
        Row(4, OverallHealth.Grey, "Not connected"),
        Row(5, OverallHealth.Grey, "Not configured", driver: null)
    ];

    private async Task<string> Page()
    {
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(
            port, new Rows(new SlotDirectory(_h.Slots, _h.Settings), All), _h.Monitor, new CircuitTracker(_h.Clock));
        using var client = new HttpClient { BaseAddress = host.Address };
        var page = WebUtility.HtmlDecode(await client.GetStringAsync("/"));
        return Regex.Match(page, "<table class=\"overview\".*?</table>", RegexOptions.Singleline).Value;
    }

    private static string Text(string html) =>
        Regex.Replace(Regex.Replace(html, "<!--.*?-->|<[^>]+>", " ", RegexOptions.Singleline), @"\s+", " ").Trim();

    private static string[] RowsOf(string table) =>
        [.. Regex.Matches(table, "<tr[ >].*?</tr>", RegexOptions.Singleline).Select(m => m.Value).Skip(1)];

    [Fact]
    public async Task It_has_the_five_columns_in_order()
    {
        var table = await Page();

        Regex.Matches(table, "<th[^>]*>(.*?)</th>", RegexOptions.Singleline).Select(m => Text(m.Groups[1].Value))
            .ShouldBe(["Health", "Mount", "Mount \u00b7 driver \u00b7 port", "Clients", "Poll (actual / target)"]);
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
        Text(rows[0]).ShouldContain("ASCOM.GS.Mounts.Telescope1");
        Text(rows[0]).ShouldContain("EQ6-R \u00b7 Simulator \u00b7 COM5");
        Text(rows[0]).ShouldContain(" 3 ");
        Text(rows[4]).ShouldContain("\u2014");
    }
}
