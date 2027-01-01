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
using System.Reflection;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Gym;
using GS.Mounts.Infrastructure.Logging;
using GS.Mounts.LocalServer.Sessions;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>What a setting changed during a run of Gym does to it.</summary>
public sealed class GymSettingKindsTests
{
    private static readonly SlotSettings Slot = new() { Slot = 1, DriverId = "Simulator" };
    private static readonly ObservingSite Site = new(51.5, -0.1, 30);

    private static IReadOnlyList<(string Name, GymSettingKind Kind)> Changed(Func<SlotSettings, SlotSettings> change) =>
        GymSettingKinds.Changed(GymSettingKinds.Print(Slot, Site), GymSettingKinds.Print(change(Slot), Site));

    [Theory]
    [InlineData("SomethingNew")]
    [InlineData("SomethingNew.Inside")]
    [InlineData("Gym.SomethingNew")]
    [InlineData("VoiceOfSomethingNew")] // begins as a listed one does
    public void A_setting_nobody_listed_counts_as_safety(string name) =>
        GymSettingKinds.Of(name).ShouldBe(GymSettingKind.Safety);

    public static TheoryData<string, GymSettingKind, Func<SlotSettings, SlotSettings>> Kinds => new()
    {
        { "Limits", GymSettingKind.Safety, s => s with { Limits = new LimitSettings(20) } },
        { "LimitActions.On", GymSettingKind.Safety, s => s with { LimitActions = new() { On = false } } },
        { "AxisTravel", GymSettingKind.Safety, s => s with { AxisTravel = new(100, -80, 80) } },
        { "HomePosition", GymSettingKind.Safety, s => s with { HomePosition = new(90, 80) } },
        { "Park.Positions", GymSettingKind.Safety, s => s with { Park = new() { Positions = [new("A", new(1, 2))] } } },
        { "Can", GymSettingKind.Safety, s => s with { Can = s.Can with { CanPark = false } } },
        { "DriverSettings", GymSettingKind.Safety, s => s with { DriverSettings = new() { ["mode"] = "altAz" } } },
        { "Gym.Range", GymSettingKind.Safety, s => s with { Gym = new() { Range = new GymRange(31, 30, 30, 30) } } },
        { "GuideRates", GymSettingKind.Results, s => s with { GuideRates = new(0.002, 0.002) } },
        { "RaTrackingOffset", GymSettingKind.Results, s => s with { RaTrackingOffset = 5 } },
        { "MoveRates", GymSettingKind.Results, s => s with { MoveRates = [1, 2] } },
        { "ShowPecTab", GymSettingKind.Results, s => s with { ShowPecTab = true } },
        { "DisplayName", GymSettingKind.Neither, s => s with { DisplayName = "Shed" } },
        { "VoiceVolume", GymSettingKind.Neither, s => s with { VoiceVolume = 10 } },
        { "ShowChartsTab", GymSettingKind.Neither, s => s with { ShowChartsTab = false } },
        { "Gym.RestSeconds", GymSettingKind.Neither, s => s with { Gym = new() { RestSeconds = 20 } } }
    };

    [Theory, MemberData(nameof(Kinds))]
    public void Each_setting_is_of_the_kind_the_design_gives_it(
        string name, GymSettingKind kind, Func<SlotSettings, SlotSettings> change)
    {
        var changed = Changed(change);

        changed.ShouldNotBeEmpty();
        changed.ShouldAllBe(c => c.Name.StartsWith(name, StringComparison.Ordinal) && c.Kind == kind);
    }

    [Fact]
    public void Nothing_changed_is_nothing() => Changed(s => s with { }).ShouldBeEmpty();

    // The card says what changed, so each value of a group set for the first time is named.
    [Fact]
    public void A_group_set_for_the_first_time_names_what_is_in_it() =>
        Changed(s => s with { GuideRates = new(0.002, 0.003) }).Select(c => c.Name).ShouldBe(
            ["GuideRates", "GuideRates.RightAscensionDegreesPerSecond", "GuideRates.DeclinationDegreesPerSecond"],
            ignoreOrder: true);

    [Fact]
    public void A_saved_site_that_is_edited_counts_as_a_change()
    {
        var before = GymSettingKinds.Print(Slot, Site);

        GymSettingKinds.Changed(before, GymSettingKinds.Print(Slot, Site with { LatitudeDegrees = 51.6 }))
            .ShouldBe([(GymSettingKinds.SiteInUse, GymSettingKind.Safety)]);
        GymSettingKinds.Changed(before, GymSettingKinds.Print(Slot, null))
            .ShouldBe([(GymSettingKinds.SiteInUse, GymSettingKind.Safety)]);
    }

    [Fact]
    public void Another_language_is_not_a_change()
    {
        var slot = Slot with { HomePosition = new(90.5, 80.25) };
        var culture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("en-US");
            var before = GymSettingKinds.Print(slot, Site);
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");

            GymSettingKinds.Changed(before, GymSettingKinds.Print(slot, Site)).ShouldBeEmpty();
            CultureInfo.CurrentCulture.Name.ShouldBe("de-DE");
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
    }

    // A setting renamed would otherwise stop runs, and nobody would know why.
    [Fact]
    public void Every_name_listed_is_a_setting_and_of_one_kind_only()
    {
        var names = typeof(SlotSettings).GetProperties().Select(p => p.Name)
            .Concat(typeof(GymSettings).GetProperties().Select(p => "Gym." + p.Name)).ToHashSet();

        GymSettingKinds.Results.Concat(GymSettingKinds.Neither).ShouldBeSubsetOf(names);
        GymSettingKinds.Results.ShouldNotContain(name => GymSettingKinds.Neither.Contains(name));
    }

    // The log leaves out what looks like a secret, and a change of that would go unseen.
    [Fact]
    public void No_setting_of_a_mount_is_one_the_lines_leave_out()
    {
        var seen = new HashSet<Type>();
        var hidden = new List<string>();
        Look(typeof(SlotSettings));
        hidden.ShouldBeEmpty();
        seen.Count.ShouldBeGreaterThan(10);

        void Look(Type type)
        {
            if (type.Namespace?.StartsWith("GS.Mounts", StringComparison.Ordinal) != true || type.IsEnum
                || !seen.Add(type)) return;
            foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (SettingsLines.IsSecret(property.Name)) hidden.Add($"{type.Name}.{property.Name}");
                Look(Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType);
            }
        }
    }
}
