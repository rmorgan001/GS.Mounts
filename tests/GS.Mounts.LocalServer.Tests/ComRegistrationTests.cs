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
        public Dictionary<string, string> Registered { get; } = [];

        public bool IsRegistered(string progId) => Registered.ContainsKey(progId);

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
        Registry.CurrentUser.DeleteSubKeyTree(@"Software\GreenSwampMountsTest", throwOnMissingSubKey: false);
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
            .ShouldBe(Enumerable.Range(1, 6).Select(n => $"ASCOM.GS.Mounts.Telescope{n}"));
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

    [Fact]
    public void The_chooser_describes_each_slot()
    {
        var profile = new RecordingProfile();
        SlotSettings Slot(int number) => number switch
        {
            1 => new SlotSettings { Slot = 1, DriverId = "Simulator" },
            2 => new SlotSettings
            {
                Slot = 2, DriverId = "SkyWatcher", DisplayName = "EQ6-R",
                Transport = new TransportSettings { Kind = TransportKind.Serial, FallbackPort = "COM5" }
            },
            _ => new SlotSettings { Slot = number }
        };

        ComRegistration.RegisterProfiles(profile, Slot);

        profile.Registered.Count.ShouldBe(6);
        profile.Registered.Keys.ShouldAllBe(id => id.StartsWith("ASCOM."));
        profile.Registered["ASCOM.GS.Mounts.Telescope1"].ShouldBe("GreenSwamp Mounts 1 \u2013 Simulator");
        profile.Registered["ASCOM.GS.Mounts.Telescope2"].ShouldBe("GreenSwamp Mounts 2 \u2013 EQ6-R (COM5)");
        profile.Registered["ASCOM.GS.Mounts.Telescope3"].ShouldBe("GreenSwamp Mounts 3 \u2013 (not configured)");

        ComRegistration.UnregisterProfiles(profile);
        profile.Registered.ShouldBeEmpty();
    }
}
