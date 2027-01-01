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
using System.Text.Json;
using ASCOM;
using ASCOM.DeviceInterface;
using GS.Mounts.Api.Contracts;
using GS.Mounts.LocalServer.Com;
using GS.Mounts.LocalServer.Hosting;
using Shouldly;
using AscomNotConnected = ASCOM.NotConnectedException;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The five <c>gs.*</c> actions of the performance spec.</summary>
public sealed class PerformanceActionTests : IDisposable
{
    private readonly SessionHarness _h = new();
    private readonly ServerLifetime _lifetime;
    private readonly ComContext _context;

    public PerformanceActionTests()
    {
        _lifetime = new ServerLifetime(_h.Clock, false, () => false, () => null, () => { });
        _context = new ComContext(_lifetime, _h.Slots, _h.Monitor, _h.Settings, _h.Clock);
    }

    public void Dispose()
    {
        _lifetime.Dispose();
        _h.Dispose();
    }

    private ITelescopeV4 Connected()
    {
        var telescope = new Telescope1(_context);
        telescope.Connected = true;
        return telescope;
    }

    // Health is found once a second, and may have been found last while the mount was still connecting: that has one check
    // to show, and stands until the next.
    private static JsonElement HealthOnceConnected(ITelescopeV4 telescope)
    {
        JsonElement checks = default;
        SessionHarness.Until(() => (checks = Json(telescope.Action("gs.health", ""))).GetArrayLength() > 5,
            "every check of a connected mount");
        return checks;
    }

    private static JsonElement Json(string text) => JsonDocument.Parse(text).RootElement;

    [Fact]
    public void Any_other_name_is_not_implemented_and_a_disconnected_slot_is_not_connected()
    {
        var telescope = new Telescope1(_context);
        Should.Throw<AscomNotConnected>(() => telescope.Action("gs.health", ""));
        Should.Throw<ActionNotImplementedException>(() => telescope.Action("gs.nothing", ""));
        Should.Throw<ActionNotImplementedException>(() => Connected().Action("Anything", ""));
    }

    [Fact]
    public void Names_are_not_case_sensitive_and_parameters_are_ignored()
    {
        var telescope = Connected();

        Json(telescope.Action("GS.Health", "ignored")).ValueKind.ShouldBe(JsonValueKind.Array);
        Json(telescope.Action("Gs.Process", "x")).ValueKind.ShouldBe(JsonValueKind.Object);
    }

    [Fact]
    public void Link_statistics_have_both_lanes_and_agree_with_the_mount_api()
    {
        var telescope = Connected();
        var api = new MountApi1(_context);
        api.Connect();
        telescope.SiderealTime.ShouldBeGreaterThan(-1);

        var action = Json(telescope.Action("gs.linkstatistics", ""));
        var direct = api.GetLinkStatistics();

        foreach (var (lane, expected) in new[] { ("express", direct.Express), ("normal", direct.Normal) })
        {
            var found = action.GetProperty(lane);
            found.GetProperty("timeouts").GetInt32().ShouldBe(expected.Timeouts);
            found.GetProperty("resyncs").GetInt32().ShouldBe(expected.Resyncs);
            found.GetProperty("retries").GetInt32().ShouldBe(expected.Retries);
            found.GetProperty("lateReplies").GetInt32().ShouldBe(expected.LateReplies);
            foreach (var name in new[]
                {
                    "averageQueueWaitMs", "maximumQueueWaitMs", "averageRoundTripMs", "percentile95RoundTripMs",
                    "maximumRoundTripMs"
                })
                found.GetProperty(name).ValueKind.ShouldBe(JsonValueKind.Number);
        }
        action.TryGetProperty("pollTargetMs", out _).ShouldBeTrue();
        action.TryGetProperty("pollAchievedMs", out _).ShouldBeTrue();
    }

    [Fact]
    public void Pulse_timings_have_the_shape_of_the_spec_for_each_axis()
    {
        var telescope = Connected();
        telescope.Tracking = true;
        telescope.PulseGuide(GuideDirections.guideEast, 100);
        SessionHarness.Until(() => Json(telescope.Action("gs.pulsetimings", "")).GetProperty("ra").GetProperty("count").GetInt32() == 1,
            "the pulse to be timed", 30);

        var timings = Json(telescope.Action("gs.pulsetimings", ""));

        var ra = timings.GetProperty("ra");
        ra.GetProperty("refused").GetInt32().ShouldBe(0);
        foreach (var span in new[] { "lockWait", "wake", "dispatch" })
            foreach (var figure in new[] { "p50", "p95", "p99", "max" })
                ra.GetProperty(span).GetProperty(figure).ValueKind.ShouldBe(JsonValueKind.Number);
        ra.GetProperty("accuracy").GetProperty("p95").ValueKind.ShouldBe(JsonValueKind.Number);
        ra.GetProperty("accuracy").GetProperty("max").ValueKind.ShouldBe(JsonValueKind.Number);
        var dec = timings.GetProperty("dec");
        dec.GetProperty("count").GetInt32().ShouldBe(0);
        dec.GetProperty("lockWait").ValueKind.ShouldBe(JsonValueKind.Null);
    }

    [Fact]
    public void Health_lists_every_check_with_its_seconds_amber_and_red()
    {
        var telescope = Connected();

        var checks = HealthOnceConnected(telescope);

        foreach (var check in checks.EnumerateArray())
        {
            check.GetProperty("name").GetString().ShouldNotBeNullOrEmpty();
            check.GetProperty("status").GetString().ShouldBeOneOf("ok", "warning", "error", "unknown");
            foreach (var name in new[] { "value", "unit", "amber", "red", "sinceUtc", "amberSeconds", "redSeconds" })
                check.TryGetProperty(name, out _).ShouldBeTrue(name);
            check.GetProperty("sinceUtc").GetString().ShouldEndWith("Z");
        }
    }

    [Fact]
    public void Process_has_the_figures_of_the_spec()
    {
        var telescope = Connected();
        _h.Process.Sample();

        var figures = Json(telescope.Action("gs.process", ""));

        foreach (var name in new[]
            {
                "cpuPercent", "workingSetMb", "privateMb", "gcPauseMsMax", "gcPauseMsTotal", "gen2Collections",
                "threadPoolQueueLength", "threads", "handles", "uptimeSeconds"
            })
            figures.GetProperty(name).ValueKind.ShouldBe(JsonValueKind.Number, name);
        figures.GetProperty("workingSetMb").GetDouble().ShouldBeGreaterThan(0);
    }

    [Fact]
    public void Reset_says_ok_and_clears_only_its_own_slot()
    {
        _h.Configure(2);
        var first = Connected();
        var second = new Telescope2(_context);
        second.Connected = true;
        first.Tracking = second.Tracking = true;
        first.PulseGuide(GuideDirections.guideEast, 100);
        second.PulseGuide(GuideDirections.guideEast, 100);
        int Count(ITelescopeV4 t) => Json(t.Action("gs.pulsetimings", "")).GetProperty("ra").GetProperty("count").GetInt32();
        SessionHarness.Until(() => Count(first) == 1 && Count(second) == 1, "both pulses to be timed", 30);

        first.Action("gs.metrics.reset", "").ShouldBe("ok");

        Count(first).ShouldBe(0);
        Count(second).ShouldBe(1);
    }

    [Fact]
    public void Calling_every_action_many_times_is_safe()
    {
        var telescope = Connected();
        telescope.Tracking = true;
        telescope.PulseGuide(GuideDirections.guideEast, 100);
        int Timed() => Json(telescope.Action("gs.pulsetimings", "")).GetProperty("ra").GetProperty("count").GetInt32();
        SessionHarness.Until(() => Timed() == 1, "the pulse to be timed", 30);
        _h.Process.Sample();
        var checks = HealthOnceConnected(telescope).GetArrayLength();
        checks.ShouldBeGreaterThan(5);

        // Reading takes nothing away: the fiftieth time each still tells what it told the first.
        for (var i = 0; i < 50; i++)
        {
            Json(telescope.Action("gs.linkstatistics", "")).GetProperty("normal").GetProperty("timeouts").ValueKind
                .ShouldBe(JsonValueKind.Number);
            Timed().ShouldBe(1);
            Json(telescope.Action("gs.health", "")).GetArrayLength().ShouldBe(checks);
            Json(telescope.Action("gs.process", "")).GetProperty("workingSetMb").GetDouble().ShouldBeGreaterThan(0);
        }
    }
}
