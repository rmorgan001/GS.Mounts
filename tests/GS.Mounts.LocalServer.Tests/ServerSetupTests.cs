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
using System.Net.Sockets;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The server settings page (spec section 13.1).</summary>
public sealed class ServerSetupTests : IDisposable
{
    private readonly SessionHarness _h = new();

    public void Dispose() => _h.Dispose();

    private ServerSetup Setup => new(_h.Settings, _h.Clock, listeningPort: 5050);

    [Fact]
    public void Shows_what_is_saved()
    {
        _h.Settings.UpdateServer(_h.Settings.Server with { Language = "fr-FR", KestrelPort = 6000 });

        var view = new ServerSettingsViewModel(Setup);

        view.Language.ShouldBe("fr-FR");
        view.Port.ShouldBe("6000");
        view.Languages.ShouldBe(["en-US", "de-DE", "fr-FR", "it-IT", "zh-CN"]);
    }

    [Fact]
    public void Saves_the_choices_and_keeps_what_the_page_does_not_edit()
    {
        _h.Settings.UpdateServer(_h.Settings.Server with
        {
            AccessCodeHash = "hash", Logging = new() { LogMonitor = true }
        });
        var view = new ServerSettingsViewModel(Setup) { Language = "de-DE" };

        view.Save().ShouldBeTrue(view.ErrorMessage);

        var saved = _h.Settings.Server;
        saved.Language.ShouldBe("de-DE");
        saved.AccessCodeHash.ShouldBe("hash");
        saved.Logging.LogMonitor.ShouldBeTrue();
    }

    // ---- Network access and its PIN ---------------------------------------------------------------------

    private const string Lan = "192.168.1.20";

    // The computer's network address is the test's own, so that no test depends on the network it is run on.
    private ServerSetup SetupWithPin(AccessPin pin, bool network = false, int? httpsPort = null, bool authority = false,
        GS.Mounts.Abstractions.Settings.ISecretStore? secrets = null, string? lan = Lan) =>
        new(_h.Settings, _h.Clock, listeningPort: 5050, pin: pin, network: network, httpsPort: httpsPort,
            authority: authority, secrets: secrets, lanAddress: () => lan);

    private static AccessPin NewPin() => new(new GS.Mounts.Infrastructure.Settings.DpapiSecretStore(null), TimeProvider.System);

    [Fact]
    public void Network_access_is_refused_until_a_PIN_is_set()
    {
        var view = new ServerSettingsViewModel(SetupWithPin(NewPin())) { LanEnabled = true };

        view.Save().ShouldBeFalse();

        view.ErrorMessage.ShouldNotBeNull().ShouldContain("PIN");
        _h.Settings.Server.LanEnabled.ShouldBeFalse();
    }

    [Fact]
    public void A_PIN_typed_with_network_access_is_set_and_saved_with_the_switch()
    {
        var pin = NewPin();
        var view = new ServerSettingsViewModel(SetupWithPin(pin)) { LanEnabled = true, NewPin = "042" };

        view.Save().ShouldBeTrue(view.ErrorMessage);

        pin.IsSet.ShouldBeTrue();
        pin.Enter("10.0.0.2", "042").ShouldBe(PinResult.Ok);
        _h.Settings.Server.LanEnabled.ShouldBeTrue();
        _h.Settings.Server.AccessCodeHash.ShouldNotBeNullOrEmpty();
        _h.Settings.Server.AccessCodeHash.ShouldNotContain("042");
        view.NewPin.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("12")]
    [InlineData("1234")]
    [InlineData("abc")]
    public void A_PIN_that_is_not_three_digits_is_refused_and_nothing_is_saved(string typed)
    {
        var pin = NewPin();
        var view = new ServerSettingsViewModel(SetupWithPin(pin)) { LanEnabled = true, NewPin = typed };

        view.Save().ShouldBeFalse();

        pin.IsSet.ShouldBeFalse();
        _h.Settings.Server.LanEnabled.ShouldBeFalse();
    }

    [Fact]
    public void A_saved_PIN_is_kept_when_the_page_is_saved_with_none_typed()
    {
        var pin = NewPin();
        new ServerSettingsViewModel(SetupWithPin(pin)) { LanEnabled = true, NewPin = "042" }.Save().ShouldBeTrue();
        var again = new ServerSettingsViewModel(SetupWithPin(pin));

        again.PinSet.ShouldBeTrue();
        again.LanEnabled.ShouldBeTrue();
        again.Save().ShouldBeTrue(again.ErrorMessage);

        pin.Enter("10.0.0.2", "042").ShouldBe(PinResult.Ok);
    }

    [Fact]
    public void The_address_for_a_phone_is_given_only_while_the_network_is_served()
    {
        new ServerSettingsViewModel(SetupWithPin(NewPin(), network: false)).PhoneAddress.ShouldBeNull();

        new ServerSettingsViewModel(SetupWithPin(NewPin(), network: true)).PhoneAddress
            .ShouldBe($"http://{Lan}:5050/hc");
        // A computer with no network address has none to give.
        new ServerSettingsViewModel(SetupWithPin(NewPin(), network: true, lan: null)).PhoneAddress.ShouldBeNull();
    }

    [Fact]
    public void A_restart_is_needed_when_the_saved_switch_is_not_the_one_in_use()
    {
        var pin = NewPin();
        new ServerSettingsViewModel(SetupWithPin(pin)) { LanEnabled = true, NewPin = "042" }.Save().ShouldBeTrue();

        new ServerSettingsViewModel(SetupWithPin(pin, network: false)).NetworkRestartNeeded.ShouldBeTrue();
        new ServerSettingsViewModel(SetupWithPin(pin, network: true)).NetworkRestartNeeded.ShouldBeFalse();
    }

    // ---- The secure pages --------------------------------------------------------------------------------

    [Fact]
    public void The_secure_address_and_the_certificate_to_trust_are_given_only_while_the_network_and_the_secure_pages_are_served()
    {
        var off = new ServerSettingsViewModel(SetupWithPin(NewPin(), network: false, httpsPort: 5443, authority: true));
        off.SecureAddress.ShouldBeNull();
        off.AuthorityAddress.ShouldBeNull();
        var plain = new ServerSettingsViewModel(SetupWithPin(NewPin(), network: true));
        plain.SecureAddress.ShouldBeNull();
        plain.AuthorityAddress.ShouldBeNull();

        var on = new ServerSettingsViewModel(SetupWithPin(NewPin(), network: true, httpsPort: 5443, authority: true));

        on.SecureAddress.ShouldBe($"https://{Lan}:5443/hc");
        on.AuthorityAddress.ShouldBe($"http://{Lan}:5050/ca.crt");
        // A computer with no network address has none to give.
        var none = new ServerSettingsViewModel(
            SetupWithPin(NewPin(), network: true, httpsPort: 5443, authority: true, lan: null));
        none.SecureAddress.ShouldBeNull();
        none.AuthorityAddress.ShouldBeNull();
    }

    [Fact]
    public void A_certificate_of_the_users_own_has_no_authority_to_trust()
    {
        var view = new ServerSettingsViewModel(SetupWithPin(NewPin(), network: true, httpsPort: 5443, authority: false));

        view.AuthorityAddress.ShouldBeNull();
    }

    [Fact]
    public void The_secure_port_and_the_certificate_file_are_saved_and_the_password_is_kept_with_the_secrets()
    {
        var secrets = new GS.Mounts.Infrastructure.Settings.DpapiSecretStore(null);
        var view = new ServerSettingsViewModel(SetupWithPin(NewPin(), secrets: secrets))
        {
            HttpsPort = "6443", CertificateFile = @"C:\certs\own.pfx", NewCertificatePassword = "s3cret"
        };

        view.Save().ShouldBeTrue(view.ErrorMessage);

        _h.Settings.Server.HttpsPort.ShouldBe(6443);
        _h.Settings.Server.CertificateFile.ShouldBe(@"C:\certs\own.pfx");
        secrets.Get(GS.Mounts.Abstractions.Settings.SecretNames.CertificatePassword).ShouldBe("s3cret");
        System.Text.Json.JsonSerializer.Serialize(_h.Settings.Server).ShouldNotContain("s3cret");
        // What was typed is not left in the page.
        view.NewCertificatePassword.ShouldBe("");
        view.CertificatePasswordSet.ShouldBeTrue();
    }

    [Theory]
    [InlineData("0")]
    [InlineData("70000")]
    [InlineData("five")]
    [InlineData("5050")]
    public void A_secure_port_that_is_not_a_port_or_is_the_web_port_is_refused(string port)
    {
        var view = new ServerSettingsViewModel(SetupWithPin(NewPin())) { HttpsPort = port };

        view.Save().ShouldBeFalse();

        view.ErrorMessage.ShouldNotBeNull();
        _h.Settings.Server.HttpsPort.ShouldBe(5443);
    }

    [Fact]
    public void A_blank_certificate_file_means_none_and_a_blank_password_keeps_the_one_there_is()
    {
        var secrets = new GS.Mounts.Infrastructure.Settings.DpapiSecretStore(null);
        secrets.Set(GS.Mounts.Abstractions.Settings.SecretNames.CertificatePassword, "kept");
        _h.Settings.UpdateServer(_h.Settings.Server with { CertificateFile = "x.pfx" });
        var view = new ServerSettingsViewModel(SetupWithPin(NewPin(), secrets: secrets)) { CertificateFile = "  " };

        view.Save().ShouldBeTrue(view.ErrorMessage);

        _h.Settings.Server.CertificateFile.ShouldBeNull();
        secrets.Get(GS.Mounts.Abstractions.Settings.SecretNames.CertificatePassword).ShouldBe("kept");
    }

    [Fact]
    public void The_secure_pages_are_on_to_start_with_and_can_be_turned_off()
    {
        var view = new ServerSettingsViewModel(SetupWithPin(NewPin()));
        view.HttpsEnabled.ShouldBeTrue();
        _h.Settings.Server.HttpsEnabled.ShouldBeTrue();

        view.HttpsEnabled = false;
        view.Save().ShouldBeTrue(view.ErrorMessage);

        _h.Settings.Server.HttpsEnabled.ShouldBeFalse();
        new ServerSettingsViewModel(SetupWithPin(NewPin())).HttpsEnabled.ShouldBeFalse();
    }

    // ---- The monitor, in a dialog on the logs page -----------------------------------------------------

    [Fact]
    public void The_monitor_s_dialog_shows_what_is_saved()
    {
        _h.Settings.UpdateServer(_h.Settings.Server with
        {
            Logging = new() { Types = [MonitorType.Data], StartMonitor = true, LogSession = false }
        });

        var view = new MonitorSettingsViewModel(Setup);

        view.Has(MonitorType.Data).ShouldBeTrue();
        view.Has(MonitorType.Error).ShouldBeFalse();
        view.StartMonitor.ShouldBeTrue();
        view.LogSession.ShouldBeFalse();
    }

    [Fact]
    public void The_monitor_s_dialog_saves_its_own_choices_and_nothing_else()
    {
        var view = new MonitorSettingsViewModel(Setup) { LogMonitor = true };
        view.Set(MonitorDevice.Ui, true);
        view.Set(MonitorDevice.Server, false);
        view.Set(MonitorCategory.Alignment, true);
        view.Set(MonitorType.Debug, true);
        // Saved elsewhere while the dialog was open.
        _h.Settings.UpdateServer(_h.Settings.Server with { Language = "it-IT" });

        view.Save().ShouldBeTrue(view.ErrorMessage);

        var saved = _h.Settings.Server;
        saved.Language.ShouldBe("it-IT");
        saved.Logging.LogMonitor.ShouldBeTrue();
        saved.Logging.Devices.ShouldBe([MonitorDevice.Telescope, MonitorDevice.Ui], ignoreOrder: true);
        saved.Logging.Categories.ShouldContain(MonitorCategory.Alignment);
        saved.Logging.Types.ShouldContain(MonitorType.Debug);
    }

    [Fact]
    public void Cancelling_the_dialog_puts_its_boxes_back()
    {
        var view = new MonitorSettingsViewModel(Setup);
        var logged = view.LogMonitor;
        view.LogMonitor = !logged;
        view.Set(MonitorType.Debug, true);

        view.Load();

        view.LogMonitor.ShouldBe(logged);
        view.Has(MonitorType.Debug).ShouldBeFalse();
    }

    // The live monitor has its own box on the page, which takes effect at once and changes nothing else.
    [Fact]
    public void The_live_monitor_is_switched_on_and_off_from_the_page_without_touching_the_rest()
    {
        var view = new MonitorSettingsViewModel(Setup);
        var before = _h.Settings.Server.Logging;

        view.SetRunning(true);

        view.Running.ShouldBeTrue();
        var now = _h.Settings.Server.Logging;
        (now.StartMonitor, now.LogMonitor, now.LogSession).ShouldBe((true, before.LogMonitor, before.LogSession));
        now.Devices.ShouldBe(before.Devices);
        now.Categories.ShouldBe(before.Categories);
        now.Types.ShouldBe(before.Types);

        view.SetRunning(false);

        view.Running.ShouldBeFalse();
        _h.Settings.Server.Logging.StartMonitor.ShouldBeFalse();

        view.SetLiveToFile(true);

        view.LiveToFileOn.ShouldBeTrue();
        (_h.Settings.Server.Logging.LiveToFile, _h.Settings.Server.Logging.StartMonitor).ShouldBe((true, false));
    }

    // The session log is written whatever is ticked under devices, categories and types, so Reset ticks what it holds.
    [Fact]
    public void Resetting_the_monitor_s_dialog_ticks_what_the_session_log_holds_and_leaves_the_live_monitor_alone()
    {
        var view = new MonitorSettingsViewModel(Setup) { StartMonitor = true, LogMonitor = true, LogSession = false };
        view.Set(MonitorType.Data, true);

        view.Reset();

        (view.LogSession, view.StartMonitor, view.LogMonitor).ShouldBe((true, true, false));
        // Not Focuser nor Notes: nothing writes to them, so the dialog does not offer them.
        Enum.GetValues<MonitorDevice>().Where(view.Has)
            .ShouldBe([MonitorDevice.Server, MonitorDevice.Telescope, MonitorDevice.Ui]);
        Enum.GetValues<MonitorCategory>().Where(view.Has).ShouldBe(
        [
            MonitorCategory.Other, MonitorCategory.Driver, MonitorCategory.Interface, MonitorCategory.Server,
            MonitorCategory.Mount, MonitorCategory.Alignment
        ]);
        MonitorSettingsViewModel.Devices.ShouldNotContain(MonitorDevice.Focuser);
        MonitorSettingsViewModel.Categories.ShouldNotContain(MonitorCategory.Notes);
        Enum.GetValues<MonitorType>().Where(view.Has)
            .ShouldBe([MonitorType.Information, MonitorType.Warning, MonitorType.Error]);
        // The boxes only, until they are saved: what is saved is still the usual choice, which has no Ui.
        _h.Settings.Server.Logging.Devices.ShouldBe([MonitorDevice.Server, MonitorDevice.Telescope]);
        view.Save().ShouldBeTrue(view.ErrorMessage);
        var saved = _h.Settings.Server.Logging;
        (saved.LogSession, saved.StartMonitor, saved.LogMonitor).ShouldBe((true, true, false));
        (saved.Devices.Count, saved.Categories.Count, saved.Types.Count).ShouldBe((3, 6, 3));
        saved.Types.ShouldNotContain(MonitorType.Data);
    }

    [Fact]
    public async Task The_logs_page_holds_the_monitor_s_dialog_closed()
    {
        var port = TestPort.Next();
        var folder = Directory.CreateTempSubdirectory("gsm-mon-").FullName;
        try
        {
            using var monitor = new Infrastructure.Logging.MountMonitor(folder, _h.Clock, new MonitorSettings());
            await using var host = await WebUiHost.StartAsync(
                port, new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock),
                server: Setup, logs: new LogSource(monitor, folder));
            using var client = new HttpClient { BaseAddress = host.Address };

            var page = WebUtility.HtmlDecode(await client.GetStringAsync("/logs"));

            page.ShouldContain("class=\"confirm-backdrop setup-dialog closed\"");
            foreach (var words in new[] { "Monitor</button>", "Devices", "Categories", "Types", "Alignment", "Reset</button>" })
                page.ShouldContain(words);
            page.ShouldNotContain("href=\"settings\">Settings</a></div>");
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Theory]
    [InlineData("0")]
    [InlineData("70000")]
    [InlineData("web")]
    public void A_port_that_cannot_be_used_is_reported_and_nothing_saved(string port)
    {
        var view = new ServerSettingsViewModel(Setup) { Port = port, Language = "de-DE" };

        view.Save().ShouldBeFalse();

        view.ErrorMessage.ShouldNotBeNullOrWhiteSpace();
        _h.Settings.Server.Language.ShouldBe("en-US");
    }

    [Fact]
    public void A_new_port_waits_for_a_restart()
    {
        var view = new ServerSettingsViewModel(Setup);
        view.RestartNeeded.ShouldBeFalse();

        view.Port = "6001";
        view.Save().ShouldBeTrue();

        view.RestartNeeded.ShouldBeTrue();
        new ServerSettingsViewModel(Setup).RestartNeeded.ShouldBeTrue();
    }

    [Fact]
    public void The_clock_is_shown_with_its_difference_from_Windows()
    {
        // The two clocks are read one after the other, and on a busy computer this thread can be set aside between the
        // reads: it is read again then, since a clock that really differed would differ every time.
        var status = Setup.Clock();
        for (var go = 1; go < 20 && status.Offset.Duration() >= TimeSpan.FromMilliseconds(100); go++)
            status = Setup.Clock();

        status.Offset.Duration().ShouldBeLessThan(TimeSpan.FromMilliseconds(100));
        (status.Utc - DateTime.UtcNow).Duration().ShouldBeLessThan(TimeSpan.FromSeconds(30));
    }

    [Fact]
    public async Task The_page_is_served_and_says_what_needs_a_restart()
    {
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(
            port, new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock), server: Setup);
        using var client = new HttpClient { BaseAddress = host.Address };

        var page = await client.GetStringAsync("/settings");

        page.ShouldContain("Web port");
        // Each of the two settings that waits for a restart says so beside it.
        page.ShouldContain("A new port is used after a restart.");
        page.ShouldContain("It needs a PIN, and a restart to take effect.");
        page.ShouldNotContain("Categories");
        page.ShouldNotContain("<h3>Monitor</h3>");
        page.ShouldContain("href=\"settings\"");
    }
}
