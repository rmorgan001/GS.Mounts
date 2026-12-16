/* Copyright(C) 2019-2026 Rob Morgan (robert.morgan.e@gmail.com). Licensed under the GNU GPL v3 or later. */
using System.Net;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.LocalServer.Hosting;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The displays of what a connected mount is really doing.</summary>
public sealed class MountHealthCardTests : IDisposable
{
    private readonly SessionHarness _h = new();

    public void Dispose() => _h.Dispose();

    private async Task<string> Page(string path)
    {
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(
            port, new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock));
        using var client = new HttpClient { BaseAddress = host.Address };
        return WebUtility.HtmlDecode(await client.GetStringAsync(path));
    }

    [Fact]
    public async Task The_stats_tab_shows_link_health_below_the_statistics()
    {
        _h.Configure(1);
        _h.Settings.UpdateSlot(1, s => s with { ShowStatsTab = true });
        _h.Slots[1].Connect(1);

        var page = await Page("/mount/1?tab=stats");

        var statistics = page.IndexOf("<h3>Communications Statistics</h3>", StringComparison.Ordinal);
        var health = page.IndexOf("Link health", StringComparison.Ordinal);
        statistics.ShouldBeGreaterThan(0);
        health.ShouldBeGreaterThan(statistics);
    }

    [Fact]
    public async Task The_mount_page_shows_the_speed_and_flip_angle_dials_and_the_pulse_lights()
    {
        _h.Configure(1);
        _h.Slots[1].Connect(1);

        var page = await Page("/mount/1");

        foreach (var dial in new[] { "RaSpeed", "DecSpeed", "HourAngle" })
            page.ShouldContain($"data-gauge=\"{dial}\"");
        page.ShouldContain("Flip angles");
        foreach (var light in new[] { "North", "South", "East", "West" })
            page.ShouldContain($"data-light=\"{light}\"");
        // And the nearest limit is one of the gauges.
        page.ShouldContain("data-gauge=\"Headroom\"");
    }
}
