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
using GS.Mounts.Abstractions;
using GS.Mounts.LocalServer.Com;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The settings page can give the ASCOM Chooser the six names again.</summary>
public sealed class ChooserNamesTests : IDisposable
{
    private sealed class Profile : IAscomProfile
    {
        public string? Description(string progId) => Registered.GetValueOrDefault(progId);

        public Dictionary<string, string> Registered { get; } = [];
        public List<string> Unregistered { get; } = [];
        public bool Broken { get; set; }

        public void Register(string progId, string description)
        {
            if (Broken) throw new InvalidOperationException("The ASCOM Platform is not installed");
            Registered[progId] = description;
        }

        public void Unregister(string progId) => Unregistered.Add(progId);
    }

    private readonly SessionHarness _h = new();
    private readonly Profile _profile = new();

    public void Dispose() => _h.Dispose();

    private bool _administrator = true;

    private ServerSetup Setup => new(_h.Settings, _h.Clock, 5050, _profile,
        new RegistrationCheck("server.exe", _profile, () => []), () => _administrator);

    [Fact]
    public void All_six_are_registered_under_their_names_and_only_the_earlier_names_removed()
    {
        // As an earlier build left one.
        _profile.Registered[SlotLabel.ProgId(1)] = "GS Mounts 1";
        var view = new ServerSettingsViewModel(Setup);

        view.RegisterChooserNames().ShouldBeTrue(view.ErrorMessage);

        _profile.Registered.OrderBy(p => p.Key).Select(p => (p.Key, p.Value)).ShouldBe(
            Enumerable.Range(1, 6).Select(n => (SlotLabel.ProgId(n), SlotLabel.ChooserName(n))));
        // The names of builds before 2026-12-01 go, so that no mount shows twice; nothing else does.
        _profile.Unregistered.ShouldBe(Enumerable.Range(1, 6).Select(SlotLabel.EarlierProgId), ignoreOrder: true);
    }

    // The page's unsaved boxes are not touched, and nothing is saved.
    [Fact]
    public void Registering_leaves_the_settings_alone()
    {
        var view = new ServerSettingsViewModel(Setup) { Language = "de-DE" };

        view.RegisterChooserNames();

        view.Language.ShouldBe("de-DE");
        _h.Settings.Server.Language.ShouldBe("en-US");
    }

    [Fact]
    public void A_registration_that_fails_says_why()
    {
        _profile.Broken = true;
        var view = new ServerSettingsViewModel(Setup);

        view.RegisterChooserNames().ShouldBeFalse();

        view.ErrorMessage.ShouldNotBeNull().ShouldContain("ASCOM Platform is not installed");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_server_without_administrator_rights_says_what_that_means(bool administrator)
    {
        _administrator = administrator;
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(
            port, new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock), server: Setup);
        using var client = new HttpClient { BaseAddress = host.Address };

        var page = WebUtility.HtmlDecode(await client.GetStringAsync("/settings"));

        page.Contains("does not have administrator rights").ShouldBe(!administrator);
        // The buttons are there either way: neither needs the rights to be tried.
        page.ShouldContain(">Register</button>");
        page.ShouldContain(">Check registration</button>");
    }

    [Fact]
    public void The_rights_are_read_from_Windows_if_not_given() =>
        new ServerSetup(_h.Settings, _h.Clock, 5050).HasAdministratorRights.ShouldBe(Environment.IsPrivilegedProcess);

    [Fact]
    public async Task The_settings_page_offers_it_and_registers_nothing_by_itself()
    {
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(
            port, new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock), server: Setup);
        using var client = new HttpClient { BaseAddress = host.Address };

        var page = WebUtility.HtmlDecode(await client.GetStringAsync("/settings"));

        page.ShouldContain("ASCOM and Windows registrations");
        page.ShouldContain(">Register</button>");
        _profile.Registered.ShouldBeEmpty();
    }
}
