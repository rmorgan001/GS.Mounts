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
using System.Diagnostics;
using System.Net;
using System.Text.RegularExpressions;
using GS.Mounts.Abstractions;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.LocalServer.Com;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.ViewModels;
using Microsoft.Win32;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>One Register button, which does only what the check finds is needed.</summary>
public sealed class RegisterNeededTests : IDisposable
{
    private sealed class Profile : IAscomProfile
    {
        public Dictionary<string, string> Registered { get; } = [];
        public void Register(string progId, string description) => Registered[progId] = description;
        public void Unregister(string progId) => Registered.Remove(progId);
        public string? Description(string progId) => Registered.GetValueOrDefault(progId);
    }

    private static readonly string Exe = Environment.ProcessPath!;
    private readonly string _path = @"Software\GreenSwampMountsNeed\" + Guid.NewGuid().ToString("N");
    private readonly RegistryKey _root;
    private readonly Profile _profile = new();
    private readonly SessionHarness _h = new();
    private readonly List<ProcessStartInfo> _started = [];
    private bool _machineWide = true;

    public RegisterNeededTests()
    {
        _root = Registry.CurrentUser.CreateSubKey(_path);
        ComRegistration.Write(_root, Exe, machineWide: true);
        ComRegistration.RegisterProfiles(_profile);
    }

    public void Dispose()
    {
        _root.Dispose();
        // This test's own key only: another run of the tests on this computer may be using the one beside it, and
        // taking the whole parent away left that run writing to a key marked for deletion.
        Registry.CurrentUser.DeleteSubKeyTree(_path, throwOnMissingSubKey: false);
        try
        {
            // So that no empty parent is left behind; it stays while anything is under it.
            Registry.CurrentUser.DeleteSubKey(@"Software\GreenSwampMountsNeed", throwOnMissingSubKey: false);
        }
        catch (Exception e) when (e is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            // Someone else's key is under it.
        }
        _h.Dispose();
    }

    private ServerSetup Setup => new(_h.Settings, _h.Clock, 5050, _profile,
        new RegistrationCheck(Exe, _profile, () => [new ClassesView("64-bit", _root)], _ => _machineWide, false),
        () => false,
        start =>
        {
            // As /register would leave things.
            _started.Add(start);
            _machineWide = true;
            ComRegistration.Write(_root, Exe, machineWide: true);
            ComRegistration.RegisterProfiles(_profile);
            return 0;
        });

    private ServerSettingsViewModel View() => new(Setup);

    [Fact]
    public void Nothing_is_chosen_when_all_agrees()
    {
        var view = View();

        view.OpenRegistration().ShouldBeTrue(view.ErrorMessage);

        view.RegisterOpen.ShouldBeTrue();
        (view.Recommended, view.Chosen).ShouldBe((RegistrationNeed.Nothing, RegistrationNeed.Nothing));
        view.Register();
        _started.ShouldBeEmpty();
        // Still open: nothing was chosen to do.
        view.RegisterOpen.ShouldBeTrue();
    }

    [Theory]
    [InlineData("old name", RegistrationNeed.Names)]
    [InlineData("missing", RegistrationNeed.Names)]
    [InlineData("never registered", RegistrationNeed.Server)]
    [InlineData("another folder", RegistrationNeed.Server)]
    [InlineData("shared entry", RegistrationNeed.Server)]
    [InlineData("this user only", RegistrationNeed.Server)]
    public void What_is_needed_is_suggested_and_chosen_to_start_with(string how, RegistrationNeed needed)
    {
        switch (how)
        {
            case "old name": _profile.Registered[SlotLabel.ProgId(2)] = "GS Mounts 2"; break;
            case "missing": _profile.Registered.Clear(); break;
            case "never registered":
                ComRegistration.Remove(_root);
                _profile.Registered.Clear();
                break;
            case "another folder": ComRegistration.Write(_root, @"C:\Old\server.exe", machineWide: true); break;
            case "shared entry": _root.DeleteSubKeyTree($@"APPID\{ComIds.AppId}"); break;
            default: _machineWide = false; break;
        }
        var view = View();

        view.OpenRegistration();

        (view.Recommended, view.Chosen).ShouldBe((needed, needed));
        _started.ShouldBeEmpty();
        view.Register().ShouldBeTrue(view.ErrorMessage);
        view.RegisterOpen.ShouldBeFalse();
        _started.Count.ShouldBe(needed == RegistrationNeed.Server ? 1 : 0);
        view.Registration.ShouldNotBeNull().InSync.ShouldBeTrue();
        // What was done is not shown unasked.
        view.ReportShown.ShouldBeFalse();
    }

    [Theory]
    [InlineData(RegistrationNeed.Names)]
    [InlineData(RegistrationNeed.Server)]
    public void The_person_may_choose_otherwise(RegistrationNeed chosen)
    {
        var view = View(); // all agrees
        view.OpenRegistration();

        view.Chosen = chosen;
        view.Register().ShouldBeTrue(view.ErrorMessage);

        _started.Count.ShouldBe(chosen == RegistrationNeed.Server ? 1 : 0);
    }

    [Fact]
    public void Cancelling_does_nothing()
    {
        _profile.Registered.Clear();
        var view = View();
        view.OpenRegistration();

        view.CancelRegistration();
        view.Register(); // a late click on a dialog already closed

        view.RegisterOpen.ShouldBeFalse();
        _profile.Registered.ShouldBeEmpty();
        _started.ShouldBeEmpty();
    }

    // ---- The check's dialog ----------------------------------------------------------------------------

    [Fact]
    public void Checking_opens_a_report_which_closes()
    {
        var view = View();
        view.ReportShown.ShouldBeFalse();

        view.ShowRegistration().ShouldBeTrue(view.ErrorMessage);
        view.ReportShown.ShouldBeTrue();

        view.CloseRegistration();
        view.ReportShown.ShouldBeFalse();
    }

    [Fact]
    public void The_report_holds_what_ASCOM_and_Windows_have_recorded()
    {
        _profile.Registered[SlotLabel.ProgId(2)] = "GS Mounts 2";
        ComRegistration.Write(_root, @"C:\Old\server.exe", machineWide: true);
        var view = View();

        view.ShowRegistration();

        var entry = view.Registration!.Entries.Single(e => e.ProgId == SlotLabel.ProgId(2));
        entry.ChooserName.ShouldBe("GS Mounts 2");
        var record = entry.Windows.ShouldHaveSingleItem();
        record.View.ShouldBe("64-bit");
        record.ClassId.ShouldBe(entry.ClassId);
        record.ClassName.ShouldBe(entry.ProgId);
        record.Program.ShouldBe(@"C:\Old\server.exe");
        record.AppId.ShouldBe(ComIds.AppId);
        record.AscomTelescope.ShouldBe(true);
        var api = view.Registration.Entries.First(e => e.ProgId.EndsWith(".MountApi"));
        api.ChooserName.ShouldBeNull();
        api.Windows.Single().AscomTelescope.ShouldBeNull();
    }

    [Fact]
    public async Task The_page_has_one_Register_button_and_no_dialog_until_asked()
    {
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(
            port, new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock), server: Setup);
        using var client = new HttpClient { BaseAddress = host.Address };

        var page = WebUtility.HtmlDecode(await client.GetStringAsync("/settings"));

        page.ShouldContain(">Register</button>");
        page.ShouldContain(">Check registration</button>");
        // One button registers everything.
        Regex.Count(page, "<button[^>]*>\\s*Register[^<]*</button>").ShouldBe(1);
        page.ShouldNotContain("registration-dialog");
        _started.ShouldBeEmpty();
    }
}
