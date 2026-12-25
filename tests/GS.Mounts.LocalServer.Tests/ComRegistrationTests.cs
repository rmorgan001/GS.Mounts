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
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.LocalServer.Com;
using Microsoft.Win32;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The registry keys of spec section 11.3, written under a key made for the test.</summary>
public sealed class ComRegistrationTests : IDisposable
{
    private sealed class RecordingProfile : IAscomProfile
    {
        public string? Description(string progId) => Registered.GetValueOrDefault(progId);

        public Dictionary<string, string> Registered { get; } = [];

        public void Register(string progId, string description) => Registered[progId] = description;

        public void Unregister(string progId) => Registered.Remove(progId);
    }

    private const string Exe = @"C:\Program Files\Some Where\GS.Mounts.LocalServer.exe";
    private readonly string _path = @"Software\GreenSwampMountsTest\" + Guid.NewGuid().ToString("N");
    private readonly RegistryKey _root;

    public ComRegistrationTests() => _root = Registry.CurrentUser.CreateSubKey(_path);

    public void Dispose()
    {
        _root.Dispose();
        // Its own key only: the one above is shared with any other run of these tests on this computer at the same
        // time, whose keys went with it, and is removed once nothing is left in it.
        Registry.CurrentUser.DeleteSubKeyTree(_path, throwOnMissingSubKey: false);
        try
        {
            Registry.CurrentUser.DeleteSubKey(@"Software\GreenSwampMountsTest", throwOnMissingSubKey: false);
        }
        catch (Exception e) when (e is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            // Another run's keys are in it, or it went as it was looked at.
        }
    }

    private object? Value(string key, string? name = null)
    {
        using var sub = _root.OpenSubKey(key);
        sub.ShouldNotBeNull(key);
        return sub.GetValue(name);
    }

    [Fact]
    public void Six_telescopes_are_served_under_their_own_new_identifiers()
    {
        var telescopes = ComClasses.All.Where(c => c.IsTelescope).ToArray();

        telescopes.Select(c => c.ProgId)
            .ShouldBe(Enumerable.Range(1, 6).Select(n => $"ASCOM.GS.Mount{n}.Telescope"));
        telescopes.Select(c => c.Slot).ShouldBe([1, 2, 3, 4, 5, 6]);
        var ids = telescopes.Select(c => c.Type.GUID).Append(Guid.Parse(ComIds.AppId)).ToArray();
        ids.Distinct().Count().ShouldBe(ids.Length);
        // The spike's, which must not be reused.
        ids.ShouldNotContain(Guid.Parse("F99AAC67-5548-4885-934D-9FC0537CC291"));
    }

    [Fact]
    public void The_application_runs_as_the_interactive_user()
    {
        ComRegistration.Write(_root, Exe, machineWide: true);

        var app = $@"APPID\{ComIds.AppId}";
        Value(app, "AppID").ShouldBe(ComIds.AppId);
        Value(app, "AuthenticationLevel").ShouldBe(1);
        Value(app, "RunAs").ShouldBe("Interactive User");
        Value(@"APPID\GS.Mounts.LocalServer.exe", "AppID").ShouldBe(ComIds.AppId);
    }

    // RunAs is honoured only for the whole machine.
    [Fact]
    public void A_per_user_registration_leaves_out_RunAs()
    {
        ComRegistration.Write(_root, Exe, machineWide: false);

        Value($@"APPID\{ComIds.AppId}", "RunAs").ShouldBeNull();
    }

    [Fact]
    public void Each_class_points_at_the_program()
    {
        ComRegistration.Write(_root, Exe, machineWide: true);

        foreach (var served in ComClasses.All)
        {
            var id = served.Type.GUID.ToString("B").ToUpperInvariant();
            var key = $@"CLSID\{id}";
            Value(key).ShouldBe(served.ProgId);
            Value(key, "AppId").ShouldBe(ComIds.AppId);
            Value($@"{key}\ProgId").ShouldBe(served.ProgId);
            Value($@"{key}\LocalServer32").ShouldBe($"\"{Exe}\"");
            _root.OpenSubKey($@"{key}\Programmable").ShouldNotBeNull();
            (_root.OpenSubKey($@"{key}\Implemented Categories\{{5F2A3C41-7FBC-41A3-A04C-31CA94D06407}}") is not null)
                .ShouldBe(served.IsTelescope);
            Value($@"{served.ProgId}\CLSID").ShouldBe(id);
        }
    }

    // Builds before 2026-12-01 named them ASCOM.GS.Mounts.TelescopeN, which ConformU refuses.
    private static readonly string[] Earlier = [.. Enumerable.Range(1, 6).Select(n => $"ASCOM.GS.Mounts.Telescope{n}")];
    private static readonly string[] EarlierApi = [.. Enumerable.Range(1, 6).Select(n => $"GS.Mounts.MountApi{n}")];

    [Fact]
    public void The_ProgId_ends_in_what_it_is_with_the_number_before_it()
    {
        ComClasses.All.Where(c => c.IsTelescope).ShouldAllBe(c => c.ProgId == $"ASCOM.GS.Mount{c.Slot}.Telescope");
        ComClasses.All.Where(c => !c.IsTelescope).ShouldAllBe(c => c.ProgId == $"GS.Mount{c.Slot}.MountApi");
    }

    [Fact]
    public void Writing_removes_the_names_an_earlier_build_registered()
    {
        foreach (var name in Earlier.Concat(EarlierApi)) _root.CreateSubKey($@"{name}\CLSID").Dispose();

        ComRegistration.Write(_root, Exe, machineWide: false);

        _root.GetSubKeyNames().ShouldNotContain(name => Earlier.Contains(name) || EarlierApi.Contains(name));
        Value(@"ASCOM.GS.Mount1.Telescope\CLSID").ShouldNotBeNull();
    }

    [Fact]
    public void Removal_takes_the_earlier_names_too()
    {
        ComRegistration.Write(_root, Exe, machineWide: true);
        _root.CreateSubKey($@"{Earlier[0]}\CLSID").Dispose();
        _root.CreateSubKey($@"{EarlierApi[0]}\CLSID").Dispose();

        ComRegistration.Remove(_root);

        _root.GetSubKeyNames().ShouldBe(["APPID", "CLSID"], ignoreOrder: true);
    }

    [Fact]
    public void The_chooser_loses_the_earlier_names_when_the_new_ones_are_added()
    {
        var profile = new RecordingProfile();
        foreach (var name in Earlier) profile.Registered[name] = "GS Mount";

        ComRegistration.RegisterProfiles(profile);

        profile.Registered.Keys.ShouldNotContain(name => Earlier.Contains(name));
        profile.Registered.Count.ShouldBe(6);
    }

    [Fact]
    public void Removal_leaves_nothing()
    {
        ComRegistration.Write(_root, Exe, machineWide: true);

        ComRegistration.Remove(_root);

        _root.GetSubKeyNames().ShouldBe(["APPID", "CLSID"], ignoreOrder: true);
        foreach (var name in _root.GetSubKeyNames())
        {
            using var sub = _root.OpenSubKey(name)!;
            sub.SubKeyCount.ShouldBe(0);
        }
    }

    // The name is the slot's number and nothing else, so that it never changes under an application that knows it.
    [Fact]
    public void The_chooser_names_all_six_slots_by_number()
    {
        var profile = new RecordingProfile();
        ComRegistration.RegisterProfiles(profile);

        profile.Registered.OrderBy(p => p.Key).Select(p => (p.Key, p.Value)).ShouldBe(
            Enumerable.Range(1, 6).Select(n => ($"ASCOM.GS.Mount{n}.Telescope", $"GS Mount {n}")));

        ComRegistration.UnregisterProfiles(profile);
        profile.Registered.ShouldBeEmpty();
    }
}
