// Copyright(C) 2019-2026 Rob Morgan (robert.morgan.e@gmail.com). Licensed under the GNU GPL v3 or later.
using System.Net;
using System.Resources;
using System.Text.RegularExpressions;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Infrastructure.Settings;
using GS.Mounts.Localization;
using GS.Mounts.LocalServer.Web;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The phone alerts card on the settings page.</summary>
public sealed class PhonePageTests : IDisposable
{
    private readonly SessionHarness _h = new();
    private readonly DpapiSecretStore _secrets = new(null);

    public void Dispose() => _h.Dispose();

    private async Task<string> Page()
    {
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(
            port, new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock),
            server: new ServerSetup(_h.Settings, _h.Clock, port),
            phone: new PhoneSetup(_h.Settings, _secrets, [], _ => new PhoneStatus(null, "it said no")));
        using var client = new HttpClient { BaseAddress = host.Address };
        return WebUtility.HtmlDecode(await client.GetStringAsync("/settings"));
    }

    private static string Box(string page, string name) =>
        Regex.Matches(page, "<input [^>]*>").Select(m => m.Value).Single(i => i.Contains($"name=\"{name}\""));

    [Fact]
    public async Task The_page_has_the_phone_card()
    {
        var page = await Page();

        page.ShouldContain("data-card=\"phone\"");
        page.ShouldContain("it said no");
        page.IndexOf("data-card=\"phone\"", StringComparison.Ordinal)
            .ShouldBeGreaterThan(page.IndexOf("data-card=\"alerts\"", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_saved_secret_is_not_in_the_page()
    {
        const string secret = "tk_never_in_a_page";
        foreach (var name in new[]
                 {
                     SecretNames.NtfyToken, SecretNames.PushoverApp, SecretNames.PushoverUser, SecretNames.WebhookUrl,
                     SecretNames.WebhookSecret, SecretNames.Header("X-Key")
                 })
            _secrets.Set(name, secret);
        _h.Settings.UpdateServer(_h.Settings.Server with
        {
            PhoneAlerts = new PhoneAlertSettings { Webhook = new WebhookChannel { HeaderNames = ["X-Key"] } }
        });

        var page = await Page();

        page.ShouldNotContain(secret);
    }

    [Fact]
    public async Task A_warning_shows_only_while_limit_hit_is_off_on_some_channel()
    {
        (await Page()).ShouldNotContain("phone-limit-off");

        _h.Settings.UpdateServer(_h.Settings.Server with
        {
            PhoneAlerts = new PhoneAlertSettings
            {
                Ntfy = new NtfyChannel(true, Topic: "obs-topic-1234"),
                Groups = new Dictionary<AlertGroup, ChannelSet> { [AlertGroup.LimitHit] = ChannelSet.Pushover }
            }
        });

        (await Page()).ShouldContain("phone-limit-off");
    }

    [Fact]
    public async Task Limit_hit_is_ticked_and_can_be_unticked_like_the_rest()
    {
        var page = await Page();

        foreach (var channel in new[] { "Ntfy", "Pushover", "Webhook" })
        {
            var limit = Box(page, $"phone-LimitHit-{channel}");
            limit.ShouldContain("checked");
            limit.ShouldNotContain("disabled");
            var faults = Box(page, $"phone-Faults-{channel}");
            faults.ShouldContain("checked");
            faults.ShouldNotContain("disabled");
            Box(page, $"phone-ParkDone-{channel}").ShouldNotContain("checked");
        }
    }

    [Fact]
    public void Every_phone_string_is_in_all_five_languages()
    {
        var resources = new ResourceManager(typeof(Strings));
        var english = resources.GetResourceSet(System.Globalization.CultureInfo.InvariantCulture, true, false)!;
        var keys = english.Cast<System.Collections.DictionaryEntry>().Select(e => (string)e.Key)
            .Where(k => k.StartsWith("Phone", StringComparison.Ordinal)
                        || k.StartsWith("HintPhone", StringComparison.Ordinal))
            .ToList();
        keys.Count.ShouldBeGreaterThan(40);

        foreach (var language in new[] { "de-DE", "fr-FR", "it-IT", "zh-CN" })
        {
            var set = resources.GetResourceSet(new System.Globalization.CultureInfo(language), true, false)!;
            keys.Where(k => set.GetString(k) is not { Length: > 0 }).ShouldBeEmpty(language);
        }
    }
}
