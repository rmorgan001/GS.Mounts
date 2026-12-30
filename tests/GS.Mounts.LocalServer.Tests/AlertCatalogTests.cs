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
using System.Reflection;
using System.Text.RegularExpressions;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Infrastructure.Alerts;
using Microsoft.Extensions.Time.Testing;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>Every alert key is defined once, with how it colours health (docs/specs/mount-health.md).</summary>
public sealed class AlertCatalogTests : IDisposable
{
    private readonly SessionHarness _h = new();
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "gsm-catalog-" + Guid.NewGuid().ToString("N"));

    public AlertCatalogTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        _h.Dispose();
        Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public void Every_key_builder_has_a_definition()
    {
        var keys = new List<string>();
        foreach (var property in typeof(AlertCatalog).GetProperties(BindingFlags.Public | BindingFlags.Static))
            if (property.PropertyType == typeof(string))
                keys.Add((string)property.GetValue(null)!);
        foreach (var method in typeof(AlertCatalog).GetMethods(BindingFlags.Public | BindingFlags.Static))
            if (method.ReturnType == typeof(string) && !method.IsSpecialName && method.Name != nameof(AlertCatalog.FaultPrefix))
                keys.Add((string)method.Invoke(null,
                    [.. method.GetParameters().Select(p => p.ParameterType != typeof(string) ? (object)1 : p.Name == "file" ? "settings" : "Limit")])!);

        keys.Count.ShouldBeGreaterThan(30);
        keys.Where(k => AlertCatalog.Find(k) is null).ShouldBeEmpty();
    }

    [Fact]
    public void No_caller_writes_a_key_of_its_own()
    {
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "GS.Mounts.sln"))) root = Path.GetDirectoryName(root)!;
        // What begins server.phoneAlerts. is the place of a setting.
        var written = new Regex(
            """\.(Raise|Note)\(\s*\$?"|"(slot\{|(server|support)\.(?!json|phoneAlerts\.)|voice\.|"""
            + """(settings|sites)\.(file|load))""");

        var found = Directory.EnumerateFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                        && Path.GetFileName(f) is not ("AlertCatalog.cs" or "AlertGroups.cs"))
            .SelectMany(f => File.ReadLines(f).Where(l => written.IsMatch(l))
                .Select(l => $"{Path.GetFileName(f)}: {l.Trim()}"));

        found.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("slot1.fault.Limit", HealthImpact.Red, AlertKind.Condition)]
    [InlineData("slot1.fault.Park", HealthImpact.Red, AlertKind.Condition)]
    [InlineData("slot2.fault.TimedOut", HealthImpact.Red, AlertKind.Condition)]
    [InlineData("slot2.fault.Pulse", HealthImpact.Red, AlertKind.Condition)]
    [InlineData("slot2.fault.Other", HealthImpact.Red, AlertKind.Condition)]
    [InlineData("slot1.fault.Link", HealthImpact.Amber, AlertKind.Condition)]
    [InlineData("slot1.motion", HealthImpact.Amber, AlertKind.Condition)]
    [InlineData("slot1.voltage", HealthImpact.Amber, AlertKind.Condition)]
    [InlineData("slot1.slew", HealthImpact.Amber, AlertKind.Event)]
    [InlineData("slot1.pulse.rejected", HealthImpact.Amber, AlertKind.Event)]
    [InlineData("slot1.device.errors", HealthImpact.Amber, AlertKind.Event)]
    [InlineData("log.3.SendCommand.failed #", HealthImpact.Amber, AlertKind.Event)]
    [InlineData("slot1.site.changed", HealthImpact.Amber, AlertKind.Event)]
    [InlineData("slot2.site.matched", HealthImpact.None, AlertKind.Event)]
    [InlineData("log.1.ReopenFailed.The port is not there", HealthImpact.None, AlertKind.Event)]
    [InlineData("log.2.Log.Snap #: no answer", HealthImpact.None, AlertKind.Event)]
    [InlineData("log.2.Log.Error applying the settings: x", HealthImpact.Amber, AlertKind.Event)]
    [InlineData("slot1.phd", HealthImpact.Amber, AlertKind.Condition)]
    [InlineData("slot6.snap2", HealthImpact.Amber, AlertKind.Condition)]
    [InlineData("slot1.link", HealthImpact.None, AlertKind.Condition)]
    [InlineData("slot1.link.degraded", HealthImpact.None, AlertKind.Condition)]
    [InlineData("slot1.connect", HealthImpact.None, AlertKind.Condition)]
    [InlineData("slot1.stale", HealthImpact.None, AlertKind.Condition)]
    [InlineData("slot1.link.errors", HealthImpact.None, AlertKind.Event)]
    [InlineData("slot1.pollrate", HealthImpact.None, AlertKind.Condition)]
    [InlineData("slot1.adapter", HealthImpact.None, AlertKind.Condition)]
    [InlineData("slot1.site.missing", HealthImpact.None, AlertKind.Condition)]
    [InlineData("slot1.site.none", HealthImpact.None, AlertKind.Event)]
    [InlineData("slot1.pointingmodel.files", HealthImpact.None, AlertKind.Event)]
    [InlineData("slot1.pointingmodel.lost", HealthImpact.None, AlertKind.Event)]
    [InlineData("slot1.pec.files", HealthImpact.None, AlertKind.Event)]
    [InlineData("slot1.site.hemisphere", HealthImpact.None, AlertKind.Event)]
    [InlineData("slot1.autohome", HealthImpact.None, AlertKind.Event)]
    [InlineData("slot1.woke", HealthImpact.None, AlertKind.Event)]
    [InlineData("voice.2", HealthImpact.None, AlertKind.Event)]
    [InlineData("page.2.It was refused", HealthImpact.None, AlertKind.Event)]
    [InlineData("server.clock", HealthImpact.None, AlertKind.Condition)]
    [InlineData("server.emergencyStop", HealthImpact.None, AlertKind.Event)]
    [InlineData("settings.file", HealthImpact.None, AlertKind.Condition)]
    [InlineData("sites.load.3", HealthImpact.None, AlertKind.Event)]
    [InlineData("settings.version.changed", HealthImpact.None, AlertKind.Condition)]
    [InlineData("server.supportData", HealthImpact.None, AlertKind.Condition)]
    [InlineData("server.monitorLog", HealthImpact.None, AlertKind.Condition)]
    [InlineData("server.liveViewFile", HealthImpact.None, AlertKind.Condition)]
    [InlineData("slot1.watchdog.moveaxis", HealthImpact.Amber, AlertKind.Event)]
    [InlineData("slot1.watchdog.warn", HealthImpact.Amber, AlertKind.Condition)]
    [InlineData("slot1.watchdog.gone", HealthImpact.Amber, AlertKind.Event)]
    [InlineData("slot1.watchdog.failed", HealthImpact.Red, AlertKind.Event)]
    [InlineData("slot3.watchdog.exited", HealthImpact.None, AlertKind.Event)]
    [InlineData("slot3.watchdog.exitedtracking", HealthImpact.Amber, AlertKind.Event)]
    public void Impacts_follow_the_table(string key, HealthImpact impact, AlertKind kind)
    {
        var definition = AlertCatalog.Find(key).ShouldNotBeNull(key);

        (definition.Impact, definition.Kind).ShouldBe((impact, kind));
    }

    [Fact]
    public void Only_a_site_change_event_lasts_until_it_is_read() =>
        AlertCatalog.All.Where(d => d.UntilAcknowledged).Select(d => d.Pattern)
            .ShouldBe(["slot{n}.site.changed"]);

    [Fact]
    public void It_goes_to_the_phone_with_the_limit_notices()
    {
        var key = AlertCatalog.FlipOverdue(2);

        AlertGroups.Of(key).ShouldBe(AlertGroup.LimitHit);
        var definition = AlertCatalog.Find(key).ShouldNotBeNull();
        (definition.Severity, definition.Kind, definition.Impact)
            .ShouldBe((AlertSeverity.Warning, AlertKind.Condition, HealthImpact.None));
    }

    [Fact]
    public void A_raised_alert_takes_kind_and_impact_from_the_catalogue()
    {
        using var alerts = new AlertService(_h.Monitor);

        // Raised as a condition, which the catalogue says it is not.
        var slew = alerts.Raise(AlertCatalog.Slew(1), AlertSeverity.Error, 1, "Mount", "Missed");
        var own = alerts.Raise("not.catalogued", AlertSeverity.Error, 1, "Mount", "Unknown", lasting: true);

        (slew.Kind, slew.HealthImpact).ShouldBe((AlertKind.Event, HealthImpact.Amber));
        (own.Kind, own.HealthImpact).ShouldBe((AlertKind.Condition, HealthImpact.None));
    }

    [Fact]
    public void A_saved_list_without_impact_takes_it_from_the_catalogue()
    {
        var file = Path.Combine(_folder, "notices.json");
        File.WriteAllText(file, """
            {"version":1,"alerts":[{"id":4,"key":"slot1.fault.Limit","severity":"Critical","slot":1,
            "category":"Mount","message":"Limit","details":null,"firstUtc":"2026-11-29T01:00:00Z",
            "lastUtc":"2026-11-29T01:00:00Z","count":1,"acknowledged":false,"resolved":true,
            "resolvedUtc":"2026-11-29T01:05:00Z","lasting":true,"quiet":false}]}
            """);

        using var alerts = new AlertService(_h.Monitor, file: file);

        var saved = alerts.All().ShouldHaveSingleItem();
        (saved.Id, saved.HealthImpact, saved.AcknowledgedUtc).ShouldBe((4, HealthImpact.Red, null));
    }

    [Fact]
    public void Marking_read_records_when()
    {
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 11, 30, 21, 0, 0, TimeSpan.Zero));
        using var alerts = new AlertService(_h.Monitor, time);
        var raised = alerts.Raise(AlertCatalog.Slew(1), AlertSeverity.Error, 1, "Mount", "Missed");
        time.Advance(TimeSpan.FromMinutes(1));

        alerts.Acknowledge(raised.Id);

        alerts.All().Single().AcknowledgedUtc.ShouldBe(new DateTime(2026, 11, 30, 21, 1, 0, DateTimeKind.Utc));
    }
}
