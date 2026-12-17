// Copyright(C) 2019-2026 Rob Morgan (robert.morgan.e@gmail.com). Licensed under the GNU GPL v3 or later.
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Infrastructure.Settings;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The phone alerts as a person sets them up.</summary>
public sealed class PhoneSetupTests : IDisposable
{
    private readonly SessionHarness _h = new();
    private readonly DpapiSecretStore _secrets = new(null);
    private readonly FakeSender _ntfy = new(ChannelSet.Ntfy);
    private readonly FakeSender _pushover = new(ChannelSet.Pushover);
    private readonly FakeSender _webhook = new(ChannelSet.Webhook);

    public void Dispose() => _h.Dispose();

    private PhoneSetup Setup() => new(
        _h.Settings, _secrets, [_ntfy, _pushover, _webhook], _ => new PhoneStatus(null, null));

    private PhoneAlertsViewModel View() => new(Setup());

    [Fact]
    public void A_channel_on_without_its_secret_is_refused_and_named()
    {
        var view = View();
        (view.On, view.PushoverOn) = (true, true);
        view.PushoverApp = "app";

        view.Save().ShouldBeFalse();

        view.ErrorMessage!.ShouldContain("user key");
        _h.Settings.Server.PhoneAlerts.Pushover.On.ShouldBeFalse();
        _secrets.Names.ShouldBeEmpty("nothing is kept of a refused save");
        view.PushoverOn = false;
        view.WebhookOn = true;
        view.Save().ShouldBeFalse();
        view.ErrorMessage!.ShouldContain("webhook address");
        view.WebhookUrl = "http://example.com/hook";
        view.Save().ShouldBeFalse();
        view.ErrorMessage!.ShouldContain("https");
    }

    [Fact]
    public void Ntfy_on_without_a_topic_is_refused()
    {
        var view = View();
        (view.On, view.NtfyOn) = (true, true);

        view.Save().ShouldBeFalse();

        view.ErrorMessage!.ShouldContain("topic");
    }

    [Fact]
    public async Task Test_says_why_when_the_save_is_refused()
    {
        var view = View();
        view.PushoverOn = true;

        await view.TestAsync(ChannelSet.Ntfy);

        view.TestProblem!.ShouldContain("Pushover");
        _ntfy.Sent.ShouldBeEmpty();
    }

    [Fact]
    public void An_untyped_secret_is_kept()
    {
        _secrets.Set(SecretNames.WebhookUrl, "https://example.com/hook");
        var view = View();
        view.IsSet(SecretNames.WebhookUrl).ShouldBeTrue();
        view.WebhookOn = true;
        view.Cooldown = "20";

        view.Save().ShouldBeTrue(view.ErrorMessage);

        _secrets.Get(SecretNames.WebhookUrl).ShouldBe("https://example.com/hook");
        _h.Settings.Server.PhoneAlerts.CooldownMinutes.ShouldBe(20);
    }

    [Fact]
    public void A_typed_secret_is_cleared_from_the_view_after_saving()
    {
        var view = View();
        view.NtfyToken = " tk_1 ";
        view.WebhookSecret = "s";

        view.Save().ShouldBeTrue(view.ErrorMessage);

        (view.NtfyToken, view.WebhookSecret).ShouldBe(("", ""));
        _secrets.Get(SecretNames.NtfyToken).ShouldBe("tk_1");
        view.IsSet(SecretNames.NtfyToken).ShouldBeTrue();
        view.Remove(SecretNames.NtfyToken);
        view.IsSet(SecretNames.NtfyToken).ShouldBeFalse();
        view.Save().ShouldBeTrue();
        _secrets.Get(SecretNames.NtfyToken).ShouldBeNull();
    }

    [Fact]
    public void Headers_keep_their_values_and_lose_them_with_their_names()
    {
        var view = View();
        view.AddHeader();
        (view.Headers[0].Name, view.Headers[0].Value) = ("X-Api-Key", "k1");
        view.Save().ShouldBeTrue(view.ErrorMessage);
        _secrets.Get(SecretNames.Header("X-Api-Key")).ShouldBe("k1");
        view.Headers.ShouldHaveSingleItem().Value.ShouldBe("");

        view.Save().ShouldBeTrue();
        _secrets.Get(SecretNames.Header("X-Api-Key")).ShouldBe("k1");
        view.RemoveHeader(view.Headers[0]);
        view.Save().ShouldBeTrue();

        _secrets.Names.ShouldBeEmpty();
        _h.Settings.Server.PhoneAlerts.Webhook.HeaderNames.ShouldBeEmpty();
    }

    [Fact]
    public void The_limit_hit_warning_is_for_channels_that_are_on_only()
    {
        var view = View();
        view.Set(AlertGroup.LimitHit, ChannelSet.Ntfy, false);
        view.LimitHitSilenced.ShouldBeFalse("ntfy is off: nothing is silenced");

        view.NtfyOn = true;
        view.LimitHitSilenced.ShouldBeTrue();

        view.Set(AlertGroup.LimitHit, ChannelSet.Ntfy, true);
        view.LimitHitSilenced.ShouldBeFalse();
    }

    [Fact]
    public void Groups_are_ticked_per_channel_limit_hit_too()
    {
        var view = View();
        view.Has(AlertGroup.LimitHit, ChannelSet.Ntfy).ShouldBeTrue();
        view.LimitHitSilenced.ShouldBeFalse();
        view.Set(AlertGroup.LimitHit, ChannelSet.Ntfy, false);
        view.Set(AlertGroup.Faults, ChannelSet.Ntfy, false);
        view.Set(AlertGroup.ParkDone, ChannelSet.Webhook, true);
        view.Save().ShouldBeTrue(view.ErrorMessage);

        var saved = _h.Settings.Server.PhoneAlerts.Groups;
        view.Has(AlertGroup.LimitHit, ChannelSet.Ntfy).ShouldBeFalse();
        saved[AlertGroup.LimitHit].ShouldBe(ChannelSet.Pushover | ChannelSet.Webhook);
        saved[AlertGroup.Faults].ShouldBe(ChannelSet.Pushover | ChannelSet.Webhook);
        saved[AlertGroup.ParkDone].ShouldBe(ChannelSet.Webhook);
    }

    [Fact]
    public async Task Test_sends_at_once_and_says_what_went_wrong()
    {
        var view = View();
        view.NtfyTopic = "obs";

        await view.TestAsync(ChannelSet.Ntfy);

        _ntfy.Sent.ShouldHaveSingleItem().Event.ShouldBe(PhoneEvent.Test);
        view.TestSent.ShouldBe(ChannelSet.Ntfy);
        view.TestProblem.ShouldBeNull();
        _h.Settings.Server.PhoneAlerts.Ntfy.Topic.ShouldBe("obs", "what is tested is what is shown");
        _ntfy.Answer = _ => Task.FromResult(new SendResult(SendOutcome.Refused, "ntfy says: no"));

        await view.TestAsync(ChannelSet.Ntfy);

        view.TestSent.ShouldBeNull();
        view.TestProblem.ShouldBe("ntfy says: no");
    }

    [Fact]
    public void A_number_that_is_not_one_is_refused()
    {
        var view = View();
        view.Cooldown = "often";

        view.Save().ShouldBeFalse();

        view.ErrorMessage!.ShouldNotBeEmpty();
    }

    [Fact]
    public void A_topic_is_made_long_and_a_short_one_is_weak()
    {
        var view = View();
        view.NtfyTopic = "obs";
        view.TopicIsWeak.ShouldBeTrue();

        view.RandomTopic();

        view.NtfyTopic.ShouldStartWith("gsm-");
        view.NtfyTopic.Length.ShouldBe(24);
        view.TopicIsWeak.ShouldBeFalse();
    }

    [Fact]
    public void An_imported_file_with_a_channel_on_loads_without_secrets()
    {
        var other = _h.Settings.Server with
        {
            PhoneAlerts = new PhoneAlertSettings { On = true, Webhook = new WebhookChannel { On = true } }
        };
        _h.Settings.UpdateServer(other);
        var file = new SettingsFiles(_h.Settings, ["Simulator"], _ => false).ExportServer();
        _h.Settings.UpdateServer(other with { PhoneAlerts = new PhoneAlertSettings() });

        new SettingsFiles(_h.Settings, ["Simulator"], _ => false).ImportServer(file);

        _h.Settings.Server.PhoneAlerts.Webhook.On.ShouldBeTrue();
        View().IsSet(SecretNames.WebhookUrl).ShouldBeFalse();
    }
}
