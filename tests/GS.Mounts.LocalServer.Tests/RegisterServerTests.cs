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
using System.ComponentModel;
using System.Diagnostics;
using System.Net;
using GS.Mounts.LocalServer.Com;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The settings page can run the program's /register. Nothing here starts a process.</summary>
public sealed class RegisterServerTests : IDisposable
{
    private sealed class Profile : IAscomProfile
    {
        public void Register(string progId, string description) { }
        public void Unregister(string progId) { }
        public string? Description(string progId) => null;
    }

    private readonly SessionHarness _h = new();
    private readonly List<ProcessStartInfo> _started = [];
    private Func<int> _outcome = () => 0;

    public void Dispose() => _h.Dispose();

    private ServerSetup Setup => new(_h.Settings, _h.Clock, 5050, new Profile(),
        new RegistrationCheck(@"C:\Here\server.exe", new Profile(), () => []), () => false, start =>
        {
            _started.Add(start);
            return _outcome();
        });

    [Fact]
    public void It_runs_this_program_with_register_asking_for_administrator_rights()
    {
        var view = new ServerSettingsViewModel(Setup);

        view.RegisterServer().ShouldBeTrue(view.ErrorMessage);

        var start = _started.ShouldHaveSingleItem();
        start.FileName.ShouldBe(Environment.ProcessPath);
        start.ArgumentList.Concat(start.Arguments.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .ShouldBe(["/register"]);
        start.Verb.ShouldBe("runas");
        start.UseShellExecute.ShouldBeTrue();
        // What is shown afterwards is what is there now.
        view.Registration.ShouldNotBeNull();
    }

    [Fact]
    public void Declining_Windows_s_question_is_said_plainly()
    {
        _outcome = () => throw new Win32Exception(1223);
        var view = new ServerSettingsViewModel(Setup);

        view.RegisterServer().ShouldBeFalse();

        view.ErrorMessage.ShouldNotBeNull().ShouldContain("was not approved");
    }

    [Fact]
    public void A_registration_that_fails_is_reported()
    {
        _outcome = () => 1;
        var view = new ServerSettingsViewModel(Setup);

        view.RegisterServer().ShouldBeFalse();

        view.ErrorMessage.ShouldNotBeNull().ShouldContain("exit code 1");
    }

    [Fact]
    public void The_page_knows_which_program_would_be_registered() =>
        new ServerSettingsViewModel(Setup).ServerProgram.ShouldBe(Environment.ProcessPath);

    [Fact]
    public async Task The_settings_page_offers_it_and_starts_nothing_by_itself()
    {
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(
            port, new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock), server: Setup);
        using var client = new HttpClient { BaseAddress = host.Address };

        var page = WebUtility.HtmlDecode(await client.GetStringAsync("/settings"));

        page.ShouldContain(">Register</button>");
        _started.ShouldBeEmpty();
    }
}
