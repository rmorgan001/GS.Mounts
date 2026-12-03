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
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Infrastructure.Alerts;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.Pages;
using GS.Mounts.WebUI.ViewModels;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The health dialog and a mount's own notices (docs/specs/mount-health.md).</summary>
public sealed class MountHealthViewModelTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 11, 30, 22, 0, 0, DateTimeKind.Utc);

    private sealed class Directory : ISlotDirectory
    {
        public MountHealthDetail Detail { get; set; } = null!;
        public int Reads { get; private set; }
        public IReadOnlyList<SlotOverview> Overview() => [];
        public string? Warning => null;
        public IMountPanel Panel(int slot) => throw new NotSupportedException();
        public void StopAll() { }

        public MountHealthDetail Health(int slot)
        {
            Reads++;
            return Detail;
        }
    }

    private readonly Directory _directory = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(Now, TimeSpan.Zero));
    private readonly SessionHarness _h = new();

    public MountHealthViewModelTests() => _directory.Detail = Amber();

    public void Dispose() => _h.Dispose();

    private static MountHealthDetail Amber() => new(
        new MountHealth(2, OverallHealth.Amber, "Amber: poll rate 62% of target",
        [
            new("pollRate", HealthStatus.Warning, 62, "%", 80, 50, "poll rate 62% of target", Now.AddSeconds(-90)),
            new("link", HealthStatus.Ok, null, "", null, null, "connected", Now.AddHours(-1))
        ], Now),
        [(Now.AddHours(-2), OverallHealth.Green), (Now.AddMinutes(-15), OverallHealth.Amber)]);

    private MountHealthViewModel View() => new(_directory, 2, _time);

    [Fact]
    public void It_names_the_check_that_causes_the_colour()
    {
        var view = View();

        view.Current.Overall.ShouldBe(OverallHealth.Amber);
        view.Cause!.Name.ShouldBe("pollRate");
        view.Checks.Select(c => c.Name).ShouldBe(["pollRate", "link"]);
    }

    [Fact]
    public void A_colour_held_while_recovering_has_no_cause_among_the_checks()
    {
        var detail = Amber();
        _directory.Detail = detail with { Current = detail.Current with { Overall = OverallHealth.Red } };

        View().Cause.ShouldBeNull();
    }

    [Fact]
    public void The_timeline_covers_the_last_hour()
    {
        var timeline = View().Timeline;

        timeline.Select(s => s.Overall).ShouldBe([OverallHealth.Green, OverallHealth.Amber]);
        (timeline[0].Start, timeline[0].Width).ShouldBe((0, 0.75));
        (timeline[1].Start, timeline[1].Width).ShouldBe((0.75, 0.25));
    }

    [Fact]
    public void It_reads_at_most_once_a_second()
    {
        var view = View();
        view.Refresh();
        view.Refresh();
        _directory.Reads.ShouldBe(1);

        _time.Advance(TimeSpan.FromSeconds(1));
        view.Refresh();

        _directory.Reads.ShouldBe(2);
    }

    [Fact]
    public async Task A_status_held_for_more_than_a_day_shows_all_its_hours()
    {
        var detail = Amber();
        _directory.Detail = detail with
        {
            Current = detail.Current with
            {
                Checks = [new("link", HealthStatus.Ok, null, "", null, null, "connected", Now.AddHours(-25.5))]
            }
        };
        var services = new ServiceCollection().AddLogging().AddLocalization()
            .AddSingleton<ISlotDirectory>(_directory).BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());

        var html = await renderer.Dispatcher.InvokeAsync(async () =>
            (await renderer.RenderComponentAsync<HealthDialog>(ParameterView.FromDictionary(
                new Dictionary<string, object?> { ["Slot"] = 2, ["Time"] = _time }))).ToHtmlString());

        html.ShouldContain("25:30:00");
    }

    [Fact]
    public async Task The_dialog_shows_the_checks_the_timeline_the_links_and_how_it_is_worked_out()
    {
        var services = new ServiceCollection().AddLogging().AddLocalization()
            .AddSingleton<ISlotDirectory>(_directory).BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());

        var html = WebUtility.HtmlDecode(await renderer.Dispatcher.InvokeAsync(async () =>
            (await renderer.RenderComponentAsync<HealthDialog>(ParameterView.FromDictionary(
                new Dictionary<string, object?> { ["Slot"] = 2, ["Time"] = _time }))).ToHtmlString()));
        var text = Regex.Replace(Regex.Replace(html, "<[^>]+>", " "), @"\s+", " ");

        text.ShouldContain("Amber because poll rate 62% of target");
        text.ShouldContain("Poll rate");
        text.ShouldContain("Link state");
        text.ShouldContain("connected");
        text.ShouldContain("62 %");
        text.ShouldContain("80 %");
        text.ShouldContain("1:30");
        text.ShouldContain("How health is calculated");
        text.IndexOf("Poll rate", StringComparison.Ordinal)
            .ShouldBeLessThan(text.IndexOf("Link state", StringComparison.Ordinal));
        foreach (var link in new[] { "notices?slot=2", "logs", "mount/2/charts", "mount/2/setup#health" })
            html.ShouldContain($"href=\"{link}\"");
        html.ShouldContain("health-segment health-Green");
    }

    [Fact]
    public async Task The_notices_page_opens_on_one_mounts_notices()
    {
        using var alerts = new AlertService(_h.Monitor);
        alerts.Raise(AlertCatalog.Phd(1), AlertSeverity.Warning, 1, "PHD2", "first mount's trouble");
        alerts.Raise(AlertCatalog.Phd(2), AlertSeverity.Warning, 2, "PHD2", "second mount's trouble");
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(
            port, new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock), alerts: alerts);
        using var client = new HttpClient { BaseAddress = host.Address };

        var page = WebUtility.HtmlDecode(await client.GetStringAsync("/notices?slot=2"));
        var list = Regex.Match(page, "<div class=\"alerts-page\".*", RegexOptions.Singleline).Value;

        list.ShouldContain("second mount's trouble");
        list.ShouldNotContain("first mount's trouble");
    }
}
