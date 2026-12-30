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
using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using ASCOM.DeviceInterface;
using GS.Mounts.Abstractions.Health;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Sites;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Domain;
using GS.Mounts.Infrastructure.Alerts;
using GS.Mounts.Infrastructure.Health;
using GS.Mounts.LocalServer.Com;
using GS.Mounts.LocalServer.Hosting;
using GS.Mounts.LocalServer.Sessions;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.Pages;
using GS.Mounts.WebUI.ViewModels;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>What the user is told of a site that an ASCOM client gave a mount: the notice on its page, and the alert.</summary>
public sealed class SitePushNoticeTests : IDisposable
{
    private const string PushName = "Site (12-29 16-42-05)";

    private readonly CultureInfo _culture = CultureInfo.CurrentCulture;
    private readonly CultureInfo _language = CultureInfo.CurrentUICulture;
    private readonly SessionHarness _h = new();
    private readonly ServerLifetime _lifetime;
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 29, 16, 42, 5, TimeSpan.Zero));
    private readonly Site _garden;
    private readonly Site _hill;
    private readonly SlotManager _slots;
    private readonly AlertService _alerts;
    private readonly AlertWatcher _watcher;
    private readonly ClosedNotices _closed = new();
    private readonly ServiceProvider _services;
    // Kept: a telescope that nothing holds any more is collected, and its client disconnects.
    private readonly List<ITelescopeV4> _telescopes = [];

    public SitePushNoticeTests()
    {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");
        _time.SetLocalTimeZone(TimeZoneInfo.Utc);
        _lifetime = new(_h.Clock, false, () => false, () => null, () => { });
        _garden = _h.Sites.Create(new SiteInput("Garden", 48, 11, 500));
        _hill = _h.Sites.Create(new SiteInput("Hill", 49.1, 11.2, 510));
        _h.Configure(1, s => s with { Site = SlotSite.LinkedTo(_garden.Id) });
        _alerts = new AlertService(_h.Monitor, _time);
        _slots = new SlotManager(_h.Services with { SiteTime = _time, Alerts = _alerts });
        _watcher = new AlertWatcher(_slots, _h.Settings, _h.Sites, _alerts);
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddLocalization();
        services.AddSingleton<IAlertService>(_alerts);
        services.AddSingleton(_closed);
        _services = services.BuildServiceProvider();
    }

    public void Dispose()
    {
        _services.Dispose();
        _watcher.Dispose();
        _slots.Dispose();
        _alerts.Dispose();
        _lifetime.Dispose();
        _h.Dispose();
        (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture) = (_culture, _language);
    }

    private IMountPanel Panel => new SlotDirectory(_slots, _h.Settings, sites: _h.Sites, monitor: _h.Monitor).Panel(1);

    private SitePushView Push => Panel.Read().SitePush.ShouldNotBeNull();

    private ITelescopeV4 Telescope()
    {
        ITelescopeV4 telescope = new Telescope1(
            new ComContext(_lifetime, _slots, _h.Monitor, _h.Settings, _h.Clock) { Sites = _h.Sites });
        telescope.Connected = true;
        _telescopes.Add(telescope);
        return telescope;
    }

    // The push is judged, and the watcher looks.
    private void Judge()
    {
        _time.Advance(TimeSpan.FromSeconds(5));
        _watcher.Look();
    }

    // Hill's own values.
    private void PushHill()
    {
        var telescope = Telescope();
        telescope.SiteLatitude = 49.1;
        telescope.SiteLongitude = 11.2;
        telescope.SiteElevation = 510;
    }

    private Alert? Alert(string key) => _alerts.All().FirstOrDefault(a => a.Key == key);

    private Alert Changed => Alert(AlertCatalog.SiteChanged(1)).ShouldNotBeNull();

    private Alert Matched => Alert(AlertCatalog.SiteMatched(1)).ShouldNotBeNull();

    // What the mount's health makes of its alerts: how it is coloured, and why.
    private HealthCheckResult Colour =>
        ((MountHealthService)_slots[1].Health).Evaluate().Checks.Single(c => c.Name == HealthCheckNames.Alerts);

    // As the button of a notice on the mount's page does.
    private void CloseNotice()
    {
        var said = Push.Message;
        _services.Closed("mount/1", said);
        _closed.Add("mount1.site", said);
    }

    private async Task<string> Draw(SitePushView push)
    {
        await using var renderer = new HtmlRenderer(_services, NullLoggerFactory.Instance);
        return WebUtility.HtmlDecode(await renderer.Dispatcher.InvokeAsync(async () =>
            (await renderer.RenderComponentAsync<SitePushNotice>(ParameterView.FromDictionary(
                new Dictionary<string, object?> { ["Slot"] = 1, ["Push"] = push }))).ToHtmlString()));
    }

    private static string[] Lines(string notice) =>
        [.. Regex.Matches(notice, "<p>(.*?)</p>", RegexOptions.Singleline).Select(m => m.Groups[1].Value.Trim())];

    private static SitePushView View(
        string? linkedTo = null, SiteWarnings? warnings = null, string? goBackTo = "Garden",
        SiteGoBackBar bar = SiteGoBackBar.None) =>
        new("ASCOM client 3", PushName, linkedTo, warnings ?? SiteWarnings.None, goBackTo, bar, "The alert");

    // The notice's own button to close it is left out.
    private static string? Button(string notice)
    {
        var button = Regex.Match(notice, "<button(?![^>]*notice-close)[^>]*>[^<]*</button>");
        return button.Success ? button.Value : null;
    }

    // ---- The notice on the page ------------------------------------------------------------------------

    [Fact]
    public async Task The_notice_names_the_client_the_new_name_and_the_setting() =>
        Lines(await Draw(View())).ShouldBe(
        [
            $"Site changed by ASCOM client 3; now {PushName}",
            "To stop programs from changing the site, untick “Let applications change the site” in this mount's Setup."
        ]);

    [Fact]
    public async Task Each_warning_that_holds_has_a_line_of_its_own()
    {
        var lines = Lines(await Draw(View(warnings: new SiteWarnings(890, true, -11.5))));

        lines.Length.ShouldBe(5);
        lines[1].ShouldContain("890 km");
        lines[2].ShouldContain("both 0");
        lines[3].ShouldContain("-11.5");
    }

    // On the page as its own fields write one, so that it can be typed as it is read; the alert is in English.
    [Fact]
    public async Task Only_the_page_writes_the_longitude_meant_in_its_own_culture()
    {
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
        _time.SetLocalTimeZone(TimeZoneInfo.CreateCustomTimeZone("East", TimeSpan.FromHours(6), "East", "East"));
        Telescope().SiteLongitude = -90.5;
        Judge();

        (await Draw(Push)).ShouldContain("mean 90,5?");
        Push.Message.ShouldContain("mean 90.5?");
    }

    [Fact]
    public async Task A_match_names_the_saved_site() =>
        Lines(await Draw(View(linkedTo: "Hill")))[0]
            .ShouldBe("Site changed by ASCOM client 3; it matches the saved site Hill, which the mount now uses");

    [Fact]
    public async Task The_button_is_there_and_on()
    {
        var button = Button(await Draw(View())).ShouldNotBeNull();

        button.ShouldContain("title=\"Use the saved site Garden again\"");
        button.ShouldNotContain("disabled");
    }

    [Theory]
    [InlineData(SiteGoBackBar.Slewing, "Not while the mount is slewing")]
    [InlineData(SiteGoBackBar.Parked, "Not while the mount is parked: unpark it first")]
    [InlineData(SiteGoBackBar.DriftAlignment, "Not while a drift alignment is running")]
    public async Task The_button_is_off_and_says_why(SiteGoBackBar bar, string why)
    {
        var button = Button(await Draw(View(bar: bar))).ShouldNotBeNull();

        button.ShouldContain($"title=\"{why}\"");
        button.ShouldContain("disabled");
    }

    [Fact]
    public async Task There_is_no_button_without_a_saved_site()
    {
        var notice = await Draw(View(goBackTo: null));

        Lines(notice).Length.ShouldBe(2);
        Button(notice).ShouldBeNull();
    }

    // ---- The alert -------------------------------------------------------------------------------------

    [Fact]
    public void A_push_raises_a_warning_that_the_notice_is_about()
    {
        Telescope().SiteLatitude = 40;
        _watcher.Look();

        (Changed.Severity, Changed.Unread, Changed.Message).ShouldBe((AlertSeverity.Warning, true, Push.Message));
        Changed.Message.ShouldContain(PushName);

        Judge();

        Changed.Message.ShouldContain("890 km");
        Changed.Message.ShouldBe(Push.Message);
    }

    [Fact]
    public async Task A_notice_closed_early_comes_back_with_the_warning()
    {
        Telescope().SiteLatitude = 40;
        _watcher.Look();
        var first = Push.Message;
        CloseNotice();
        Changed.Unread.ShouldBeFalse();
        (await Draw(Push)).ShouldNotContain("Site changed by");

        Judge();

        // A page drawn here is taken down as soon as it is drawn, and that forgets what was closed on it.
        _closed.Add("mount1.site", first);
        (await Draw(Push)).ShouldContain("890 km");
        Changed.Unread.ShouldBeTrue();
        Changed.Message.ShouldContain("890 km");
    }

    [Fact]
    public async Task Judging_that_finds_nothing_raises_nothing_new()
    {
        Telescope().SiteLatitude = 48.1;
        _watcher.Look();
        CloseNotice();

        Judge();

        _slots[1].SitePushes.Standing.ShouldNotBeNull().Judged.ShouldBeTrue();
        var alert = _alerts.All().Where(a => a.Key == AlertCatalog.SiteChanged(1)).ShouldHaveSingleItem();
        (alert.Count, alert.Unread, alert.Resolved).ShouldBe((1, false, false));
        (await Draw(Push)).ShouldNotContain("Site changed by");
    }

    [Fact]
    public void A_match_ends_the_warning_and_raises_an_info()
    {
        PushHill();
        _watcher.Look();
        Changed.Resolved.ShouldBeFalse();

        Judge();

        Changed.Resolved.ShouldBeTrue();
        (Matched.Severity, Matched.Resolved, Matched.Message).ShouldBe((AlertSeverity.Info, false, Push.Message));
        Matched.Message.ShouldContain("Hill");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Going_back_or_choosing_a_site_on_a_page_ends_the_alert(bool goBack)
    {
        // The Info first, and then the Warning of another push.
        PushHill();
        Judge();
        Matched.Resolved.ShouldBeFalse();
        End();
        Matched.Resolved.ShouldBeTrue();

        Telescope().SiteLatitude = 40;
        Judge();
        Changed.Resolved.ShouldBeFalse();
        End();
        Changed.Resolved.ShouldBeTrue();

        void End()
        {
            if (goBack) Panel.GoBackToSavedSite();
            else _h.Settings.UpdateSlot(1, s => s with { Site = SlotSite.LinkedTo(_garden.Id) });
            _watcher.Look();
        }
    }

    // Unread all the while: nothing but its end takes the colour away.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_site_change_colours_the_mount_only_while_it_stands(bool goBack)
    {
        PushHill();
        _watcher.Look();
        (Colour.Status, Colour.Explanation).ShouldBe((HealthStatus.Warning, Push.Message));

        if (goBack)
        {
            Panel.GoBackToSavedSite();
            _watcher.Look();
        }
        else
        {
            // It matches Hill.
            Judge();
        }

        (Changed.Resolved, Changed.Unread).ShouldBe((true, true));
        Colour.Status.ShouldBe(HealthStatus.Ok);

        // Another is news again.
        Telescope().SiteLatitude = 40;
        _watcher.Look();
        Colour.Status.ShouldBe(HealthStatus.Warning);
    }
}
