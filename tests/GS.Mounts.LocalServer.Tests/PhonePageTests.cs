// Copyright(C) 2019-2026 Rob Morgan (robert.morgan.e@gmail.com). Licensed under the GNU GPL v3 or later.
using System.Net;
using System.Text.RegularExpressions;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Infrastructure.Settings;
using GS.Mounts.LocalServer.Web;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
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

    private sealed class At : NavigationManager
    {
        public At() => Initialize("http://localhost:5050/", "http://localhost:5050/settings");
        protected override void NavigateToCore(string uri, NavigationOptions options) { }
    }

    private sealed class NoScript : IJSRuntime
    {
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) => default;

        public ValueTask<TValue> InvokeAsync<TValue>(
            string identifier, CancellationToken cancellationToken, object?[]? args) => default;
    }

    // Reported by the owner on 0.1.20: the page's Save refused the value, and the card did not say so.
    [Fact]
    public async Task A_value_refused_by_the_pages_Save_is_told_in_the_card_until_it_is_put_right()
    {
        const string refusal = "Seconds and minutes are whole numbers";
        await using var services = new ServiceCollection().AddLogging().AddLocalization()
            .AddSingleton<ISlotDirectory>(new SlotDirectory(_h.Slots, _h.Settings))
            .AddSingleton<IServerSetup>(new ServerSetup(_h.Settings, _h.Clock, listeningPort: 5050))
            .AddSingleton<IPhoneSetup>(new PhoneSetup(_h.Settings, _secrets, [], _ => new PhoneStatus(null, null)))
            .AddSingleton<NavigationManager>(new At()).AddSingleton<IJSRuntime>(new NoScript())
            .BuildServiceProvider();
        using var page = new TestRenderer(services);
        await page.Show(builder =>
        {
            builder.OpenComponent<WebUI.Pages.ServerSettings>(0);
            builder.CloseComponent();
        });
        async Task<string> SaveWith(string minutes)
        {
            await page.Fire((await page.Read()).Elements.Single(element => element["name"] == "PhoneCooldown"),
                "onchange", new ChangeEventArgs { Value = minutes });
            await page.Fire((await page.Read()).Elements.Single(
                element => element.Name == "button" && element.Inner == "Save settings"));
            return (await page.Read()).Html;
        }

        (await SaveWith("x")).ShouldContain(refusal);
        (await SaveWith("11")).ShouldNotContain(refusal);

        page.Failures.ShouldBeEmpty();
        _h.Settings.Server.PhoneAlerts.CooldownMinutes.ShouldBe(11);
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
}
