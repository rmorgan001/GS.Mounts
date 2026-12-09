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
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.LocalServer.Com;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>Nothing is registered while a mount is connected.</summary>
public sealed class RegisterWhileConnectedTests : IDisposable
{
    private sealed class Profile : IAscomProfile
    {
        public int Registrations;
        public void Register(string progId, string description) => Registrations++;
        public void Unregister(string progId) { }
        public string? Description(string progId) => null;
    }

    private readonly SessionHarness _h = new();
    private readonly Profile _profile = new();
    private int _runs;

    public void Dispose() => _h.Dispose();

    private ServerSetup Setup => new(_h.Settings, _h.Clock, 5050, _profile,
        new RegistrationCheck("server.exe", _profile, () => []), () => false, _ =>
        {
            _runs++;
            return 0;
        }, _h.Slots);

    private void Connect(params int[] slots)
    {
        foreach (var slot in slots)
        {
            _h.Configure(slot);
            _h.Slots[slot].Connect(1);
        }
    }

    [Theory]
    [InlineData(RegistrationNeed.Names)]
    [InlineData(RegistrationNeed.Server)]
    public void A_connected_mount_stops_the_server_registering(RegistrationNeed what)
    {
        Connect(1, 3);
        var setup = Setup;

        var refused = Should.Throw<InvalidOperationException>(() =>
        {
            if (what == RegistrationNeed.Names) setup.RegisterChooserNames();
            else setup.RegisterServer();
        });

        refused.Message.ShouldContain("GS Mount 1, GS Mount 3");
        _profile.Registrations.ShouldBe(0);
        _runs.ShouldBe(0);
    }

    [Fact]
    public void The_dialog_does_not_open_while_a_mount_is_connected()
    {
        Connect(2);
        var view = new ServerSettingsViewModel(Setup);

        view.OpenRegistration().ShouldBeFalse();

        view.RegisterOpen.ShouldBeFalse();
        view.ErrorMessage.ShouldNotBeNull().ShouldContain("GS Mount 2");
        view.ConnectedMounts.ShouldBe(["GS Mount 2"]);
    }

    [Fact]
    public void A_mount_connected_while_the_dialog_is_open_stops_it_too()
    {
        var view = new ServerSettingsViewModel(Setup);
        view.OpenRegistration().ShouldBeTrue(view.ErrorMessage);
        view.Chosen = RegistrationNeed.Names;
        Connect(1);

        view.Register().ShouldBeFalse();

        view.ErrorMessage.ShouldNotBeNull().ShouldContain("GS Mount 1");
        _profile.Registrations.ShouldBe(0);
    }

    [Fact]
    public void Checking_is_allowed_whatever_is_connected()
    {
        Connect(1);

        new ServerSettingsViewModel(Setup).ShowRegistration().ShouldBeTrue();
    }

    [Fact]
    public void Disconnecting_allows_it_again()
    {
        Connect(1);
        _h.Slots[1].Disconnect(1);
        SessionHarness.Until(() => !_h.Slots[1].IsRunning, "the mount to disconnect");
        var view = new ServerSettingsViewModel(Setup);

        view.ConnectedMounts.ShouldBeEmpty();
        view.OpenRegistration().ShouldBeTrue(view.ErrorMessage);
    }

    // The rest of the page is saved as before.
    [Fact]
    public void Other_settings_are_saved_with_a_mount_connected()
    {
        Connect(1);
        var view = new ServerSettingsViewModel(Setup) { Language = "de-DE" };

        view.Save().ShouldBeTrue(view.ErrorMessage);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_section_is_named_and_its_button_waits_for_the_mounts(bool connected)
    {
        if (connected) Connect(1);
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(
            port, new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock), server: Setup);
        using var client = new HttpClient { BaseAddress = host.Address };

        var page = WebUtility.HtmlDecode(await client.GetStringAsync("/settings"));

        page.ShouldContain("ASCOM and Windows registrations</h3>");
        page.ShouldContain("All mounts must be disconnected");
        var register = Regex.Match(page, "<button[^>]*class=\"register\"[^>]*>").Value;
        register.ShouldNotBeEmpty();
        page.ShouldContain("<p>Choose how to register the server</p>"); // behind its help button
        register.Contains("disabled").ShouldBe(connected);
        page.Contains("Disconnect GS Mount 1 to register").ShouldBe(connected);
        Regex.Match(page, "<button[^>]*class=\"check-registration\"[^>]*>").Value.ShouldNotContain("disabled");
    }
}
