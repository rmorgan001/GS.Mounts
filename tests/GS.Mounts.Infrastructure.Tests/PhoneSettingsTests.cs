// Copyright(C) 2019-2026 Rob Morgan (robert.morgan.e@gmail.com). Licensed under the GNU GPL v3 or later.
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Infrastructure.Settings;
using GS.Mounts.Infrastructure.Tests.Fakes;
using Shouldly;

namespace GS.Mounts.Infrastructure.Tests;

/// <summary>Phone alerts' settings and groups (docs/specs/phone-alerts.md).</summary>
public sealed class PhoneSettingsTests : IDisposable
{
    private readonly TempDirectory _folder = new();

    public void Dispose() => _folder.Dispose();

    [Theory]
    [InlineData("slot1.fault.Limit", AlertGroup.LimitHit)]
    [InlineData("slot6.fault.Park", AlertGroup.LimitHit)]
    [InlineData("slot2.stop.unconfirmed", AlertGroup.LimitHit)]
    [InlineData("slot2.fault.TimedOut", AlertGroup.Faults)]
    [InlineData("slot2.fault.Pulse", AlertGroup.Faults)]
    [InlineData("slot2.fault.Other", AlertGroup.Faults)]
    [InlineData("slot2.motion", AlertGroup.Faults)]
    [InlineData("slot2.slew", AlertGroup.Faults)]
    [InlineData("slot2.watchdog.moveaxis", AlertGroup.Faults)]
    [InlineData("slot2.watchdog.warn", AlertGroup.Faults)]
    [InlineData("slot2.watchdog.gone", AlertGroup.Faults)]
    [InlineData("slot2.watchdog.failed", AlertGroup.Faults)]
    [InlineData("slot2.watchdog.exited", null)]
    [InlineData("slot2.watchdog.exitedtracking", AlertGroup.Faults)]
    [InlineData("slot2.link", AlertGroup.LinkLost)]
    [InlineData("slot2.fault.Link", AlertGroup.LinkLost)]
    [InlineData("slot2.connect", AlertGroup.LinkLost)]
    [InlineData("slot2.park.done", AlertGroup.ParkDone)]
    [InlineData("slot2.voltage", AlertGroup.LowVoltage)]
    [InlineData("server.emergencyStop", AlertGroup.Server)]
    [InlineData("server.sleep", AlertGroup.Server)]
    [InlineData("server.clock", AlertGroup.Server)]
    [InlineData("slot2.link.degraded", null)]
    [InlineData("server.phone.ntfy", null)]
    [InlineData("slot1.phd", null)]
    [InlineData("slot1.pointingmodel.files", null)]
    [InlineData("slot1.pointingmodel.lost", null)]
    [InlineData("slot1.pec.files", null)]
    [InlineData("log.1.slot1.fault.Limit", null)]
    public void Each_catalog_key_of_the_spec_falls_in_its_group(string key, AlertGroup? group) =>
        AlertGroups.Of(key).ShouldBe(group);

    [Fact]
    public void The_new_alerts_are_in_the_catalog()
    {
        var done = AlertCatalog.Find(AlertCatalog.ParkDone(3)).ShouldNotBeNull();
        (done.Severity, done.Kind, done.Impact).ShouldBe((AlertSeverity.Info, AlertKind.Event, HealthImpact.None));
        var failed = AlertCatalog.Find(AlertCatalog.Phone("ntfy")).ShouldNotBeNull();
        (failed.Severity, failed.Kind, failed.Impact)
            .ShouldBe((AlertSeverity.Warning, AlertKind.Condition, HealthImpact.None));
    }

    [Fact]
    public void Limit_hit_follows_its_group_like_any_other_and_is_on_every_channel_until_changed()
    {
        var settings = new PhoneAlertSettings
        {
            Groups = new Dictionary<AlertGroup, ChannelSet>
            {
                [AlertGroup.LimitHit] = ChannelSet.None, [AlertGroup.Faults] = ChannelSet.None
            }
        };

        AlertGroups.Channels(settings, AlertGroup.LimitHit).ShouldBe(ChannelSet.None);
        AlertGroups.Channels(new PhoneAlertSettings(), AlertGroup.LimitHit).ShouldBe(AlertGroups.Every);
        AlertGroups.Channels(settings, AlertGroup.Faults).ShouldBe(ChannelSet.None);
        AlertGroups.Channels(settings, AlertGroup.LinkLost).ShouldBe(AlertGroups.Every, "not listed: the default");
        AlertGroups.Channels(settings, AlertGroup.ParkDone).ShouldBe(ChannelSet.None);
    }

    [Fact]
    public void An_old_settings_file_loads_with_phone_alerts_off()
    {
        File.WriteAllText(_folder.File("settings.json"), """{ "schemaVersion": 3, "server": {}, "slots": [] }""");

        var service = new SettingsService(_folder.File(""));

        service.Warning.ShouldBeNull();
        service.Server.PhoneAlerts.On.ShouldBeFalse();
        service.Server.PhoneAlerts.CooldownMinutes.ShouldBe(10);
    }

    [Fact]
    public void Settings_survive_saving_and_loading()
    {
        var service = new SettingsService(_folder.File(""));
        service.UpdateServer(service.Server with
        {
            PhoneAlerts = new PhoneAlertSettings
            {
                On = true, Ntfy = new NtfyChannel(true, "https://ntfy.sh", "my-topic"),
                Groups = new Dictionary<AlertGroup, ChannelSet> { [AlertGroup.ParkDone] = ChannelSet.Pushover },
                Webhook = new WebhookChannel { Format = WebhookFormat.Discord, HeaderNames = ["X-Key"] }
            }
        });

        var read = new SettingsService(_folder.File("")).Server.PhoneAlerts;

        read.On.ShouldBeTrue();
        read.Ntfy.Topic.ShouldBe("my-topic");
        read.Groups[AlertGroup.ParkDone].ShouldBe(ChannelSet.Pushover);
        read.Webhook.Format.ShouldBe(WebhookFormat.Discord);
        read.Webhook.HeaderNames.ShouldBe(["X-Key"]);
    }

    [Theory]
    [InlineData("https://ntfy.sh", true)]
    [InlineData("http://192.168.1.5:8080", true)]
    [InlineData("http://10.0.0.2", true)]
    [InlineData("http://172.20.0.9", true)]
    [InlineData("http://localhost", true)]
    [InlineData("http://nas.local", true)]
    [InlineData("http://homeassistant:8123/api/webhook/x", true)]
    [InlineData("http://ntfy.sh", false)]
    [InlineData("http://172.32.0.9", false)]
    [InlineData("ftp://nas.local", false)]
    [InlineData("ntfy.sh", false)]
    [InlineData("", false)]
    public void Plain_http_is_refused_away_from_the_local_network(string url, bool usable) =>
        (PhoneUrl.Problem(url) is null).ShouldBe(usable);

    [Fact]
    public void Bad_values_are_refused()
    {
        static IEnumerable<string> Paths(PhoneAlertSettings phone) =>
            SettingsValidator.Check(new ServerSettings { PhoneAlerts = phone }).Select(p => p.Path);

        Paths(new()).ShouldBeEmpty();
        Paths(new() { Ntfy = new(Topic: "a b") }).ShouldContain("phoneAlerts.ntfy.topic");
        Paths(new() { Ntfy = new(Topic: new string('a', 65)) }).ShouldContain("phoneAlerts.ntfy.topic");
        Paths(new() { Ntfy = new(Server: "http://ntfy.sh") }).ShouldContain("phoneAlerts.ntfy.server");
        Paths(new() { Pushover = new(RetrySeconds: 29) }).ShouldContain("phoneAlerts.pushover.retry");
        Paths(new() { Pushover = new(ExpireSeconds: 10801) }).ShouldContain("phoneAlerts.pushover.expire");
        Paths(new() { CooldownMinutes = 0 }).ShouldContain("phoneAlerts.cooldown");
        Paths(new() { CooldownMinutes = 121 }).ShouldContain("phoneAlerts.cooldown");
        Paths(new() { Ntfy = null! }).ShouldContain("phoneAlerts");
    }
}
