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
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.LocalServer.Com;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.ViewModels;
using Microsoft.Win32;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>What Windows and ASCOM have recorded, compared with what this server serves.</summary>
public sealed class RegistrationCheckTests : IDisposable
{
    private sealed class Profile : IAscomProfile
    {
        public Dictionary<string, string> Registered { get; } = [];
        public bool Broken { get; set; }

        public void Register(string progId, string description) => Registered[progId] = description;
        public void Unregister(string progId) => Registered.Remove(progId);

        public string? Description(string progId) => Broken
            ? throw new InvalidOperationException("The ASCOM Profile cannot be read")
            : Registered.GetValueOrDefault(progId);
    }

    private const string Exe = @"C:\Program Files\Some Where\GS.Mounts.LocalServer.exe";
    private readonly string _path = @"Software\GreenSwampMountsCheck\" + Guid.NewGuid().ToString("N");
    private readonly RegistryKey _root;
    private readonly Profile _profile = new();
    private readonly SessionHarness _h = new();
    private bool _machineWide = true;

    public RegistrationCheckTests()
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
            Registry.CurrentUser.DeleteSubKey(@"Software\GreenSwampMountsCheck", throwOnMissingSubKey: false);
        }
        catch (Exception e) when (e is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            // Someone else's key is under it.
        }
        _h.Dispose();
    }

    private RegistrationCheck Check => new(
        Exe, _profile, () => [new ClassesView("64-bit", _root)], _ => _machineWide, disposeViews: false);

    private RegistrationEntry Entry(RegistrationReport report, string progId) =>
        report.Entries.Single(e => e.ProgId == progId);

    private static string Id(int slot) => ComClasses.All.Single(c => c.IsTelescope && c.Slot == slot).Type.GUID
        .ToString("B").ToUpperInvariant();

    [Fact]
    public void A_complete_registration_is_in_sync()
    {
        var report = Check.Run();

        report.Problems.ShouldBeEmpty();
        report.InSync.ShouldBeTrue();
        report.ServerPath.ShouldBe(Exe);
        report.Entries.Count.ShouldBe(12);
        var first = Entry(report, SlotLabel.ProgId(1));
        first.Name.ShouldBe("GS Mount 1");
        first.ClassId.ShouldBe(Id(1));
    }

    [Theory]
    [InlineData("an old name", "GS Mounts 2")]
    [InlineData("not listed", "not in the ASCOM Chooser")]
    public void A_Chooser_name_that_differs_is_reported(string how, string said)
    {
        if (how == "an old name") _profile.Registered[SlotLabel.ProgId(2)] = "GS Mounts 2";
        else _profile.Registered.Remove(SlotLabel.ProgId(2));

        var report = Check.Run();

        report.InSync.ShouldBeFalse();
        Entry(report, SlotLabel.ProgId(2)).Problems.ShouldHaveSingleItem().ShouldContain(said);
        report.Entries.Count(e => e.Problems.Count > 0).ShouldBe(1);
    }

    [Theory]
    [InlineData("ProgId")]
    [InlineData("LocalServer32")]
    [InlineData("class name")]
    [InlineData("AppId")]
    [InlineData("category")]
    [InlineData("class")]
    public void A_Windows_key_that_differs_is_reported_against_its_class(string what)
    {
        var id = Id(3);
        var progId = SlotLabel.ProgId(3);
        void Set(string key, string value, string? name = null)
        {
            using var sub = _root.CreateSubKey(key);
            sub.SetValue(name, value);
        }
        switch (what)
        {
            case "ProgId": Set($@"{progId}\CLSID", "{00000000-0000-0000-0000-000000000001}"); break;
            case "LocalServer32": Set($@"CLSID\{id}\LocalServer32", "\"C:\\Old\\GS.Mounts.LocalServer.exe\""); break;
            case "class name": Set($@"CLSID\{id}", "ASCOM.Something.Else"); break;
            case "AppId": Set($@"CLSID\{id}", "{00000000-0000-0000-0000-000000000002}", "AppId"); break;
            case "category": _root.DeleteSubKeyTree($@"CLSID\{id}\Implemented Categories"); break;
            default: _root.DeleteSubKeyTree($@"CLSID\{id}"); break;
        }

        var report = Check.Run();

        Entry(report, progId).Problems.ShouldNotBeEmpty();
        report.Entries.Count(e => e.Problems.Count > 0).ShouldBe(1);
        if (what == "LocalServer32") Entry(report, progId).Problems.Single().ShouldContain(@"C:\Old\");
    }

    [Fact]
    public void A_server_that_was_never_registered_says_so_for_every_class()
    {
        ComRegistration.Remove(_root);
        _profile.Registered.Clear();

        var report = Check.Run();

        report.InSync.ShouldBeFalse();
        report.Entries.ShouldAllBe(e => e.Problems.Contains("Not registered with Windows"));
    }

    [Fact]
    public void The_shared_application_entry_is_checked_too()
    {
        _root.DeleteSubKeyTree($@"APPID\{ComIds.AppId}");

        var report = Check.Run();

        report.InSync.ShouldBeFalse();
        report.Problems.ShouldHaveSingleItem().ShouldContain("application");
    }

    // Applications run as administrator do not see a registration made for one user.
    [Fact]
    public void A_registration_for_this_user_only_is_noted()
    {
        _machineWide = false;

        var report = Check.Run();

        report.InSync.ShouldBeTrue();
        report.Note.ShouldNotBeNull().ShouldContain("administrator");
    }

    [Fact]
    public void A_Profile_that_cannot_be_read_is_one_problem_not_a_failure()
    {
        _profile.Broken = true;

        var report = Check.Run();

        report.InSync.ShouldBeFalse();
        report.Problems.ShouldContain(p => p.Contains("cannot be read"));
    }

    // ---- The page --------------------------------------------------------------------------------------

    private ServerSetup Setup => new(_h.Settings, _h.Clock, 5050, _profile, Check);

    [Fact]
    public void Checking_shows_the_report_and_changes_nothing()
    {
        _profile.Registered[SlotLabel.ProgId(4)] = "Old";
        var view = new ServerSettingsViewModel(Setup);
        view.Registration.ShouldBeNull();

        view.CheckRegistration().ShouldBeTrue(view.ErrorMessage);

        view.Registration.ShouldNotBeNull().InSync.ShouldBeFalse();
        _profile.Registered[SlotLabel.ProgId(4)].ShouldBe("Old");
    }

    [Fact]
    public void Registering_the_names_checks_again()
    {
        _profile.Registered[SlotLabel.ProgId(4)] = "Old";
        var view = new ServerSettingsViewModel(Setup);

        view.RegisterChooserNames().ShouldBeTrue(view.ErrorMessage);

        view.Registration.ShouldNotBeNull().InSync.ShouldBeTrue();
    }

    [Fact]
    public async Task The_settings_page_offers_the_check()
    {
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(
            port, new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock), server: Setup);
        using var client = new HttpClient { BaseAddress = host.Address };

        var page = WebUtility.HtmlDecode(await client.GetStringAsync("/settings"));

        page.ShouldContain(">Check registration</button>");
    }
}
