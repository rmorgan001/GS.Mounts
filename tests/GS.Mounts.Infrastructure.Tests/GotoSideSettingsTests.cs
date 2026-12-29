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
using System.Text.Json.Nodes;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Pointing;
using GS.Mounts.Infrastructure.Settings;
using GS.Mounts.Infrastructure.Tests.Fakes;
using Shouldly;

namespace GS.Mounts.Infrastructure.Tests;

/// <summary>
/// The side of the pier a GoTo takes near the meridian, the move that keeps it and the margin before the tracking
/// limit, as settings (docs/specs/goto-side.md).
/// </summary>
public sealed class GotoSideSettingsTests : IDisposable
{
    private const string Move = "The move that keeps the side must be 0.5 to 15 degrees";
    private const string Margin = "The time to keep clear of the meridian limit must be 0 to 60 minutes";

    private readonly TempDirectory _folder = new();

    public void Dispose() => _folder.Dispose();

    private SettingsService Open() => new(_folder.Path);
    private string FilePath => _folder.File("settings.json");
    private JsonNode Saved => JsonNode.Parse(File.ReadAllText(FilePath))!;

    [Fact]
    public void A_file_from_before_reads_as_keep_current_five_degrees_and_ten_minutes()
    {
        File.WriteAllText(FilePath, """
            { "schemaVersion": 3, "slots": [ { "slot": 1, "driverId": "SkyWatcher", "displayName": "Shed",
              "limits": { "minimumAltitudeDegrees": 12, "hourAngleLimitEastDegrees": 7,
                "hourAngleLimitWestDegrees": 8 },
              "limitActions": { "on": true, "trackingLimitDegrees": 6, "meridian": "nothing" } },
              { "slot": 2, "driverId": "SkyWatcher" } ] }
            """);

        var settings = Open();

        var slot = settings.GetSlot(1);
        slot.Limits.ShouldNotBeNull().GotoSideNearMeridian.ShouldBe(GotoSide.KeepCurrent);
        slot.Limits.KeepSideMaxMoveDegrees.ShouldBe(5);
        slot.LimitActions.TrackingLimitMarginMinutes.ShouldBe(10);
        // The rest is as the file has it, nothing is said, and a slot with no limits is not given any.
        slot.DisplayName.ShouldBe("Shed");
        slot.Limits.ShouldBe(new LimitSettings(12, 7, 8));
        slot.LimitActions.ShouldBe(
            new LimitActionSettings { TrackingLimitDegrees = 6, Meridian = LimitAction.Nothing });
        settings.GetSlot(2).Limits.ShouldBeNull();
        settings.GetSlot(2).LimitActions.TrackingLimitMarginMinutes.ShouldBe(10);
        settings.LoadMessages.ShouldBeEmpty();
        settings.Warning.ShouldBeNull();

        settings.UpdateSlot(1, s => s with { DisplayName = "Dome" });

        Saved["schemaVersion"]!.GetValue<int>().ShouldBe(3);
        Open().GetSlot(1).Limits.ShouldBe(new LimitSettings(12, 7, 8));
    }

    [Fact]
    public void The_three_are_saved_under_their_names_and_the_format_number_does_not_move()
    {
        var settings = Open();

        settings.UpdateSlot(1, s => s with
        {
            Limits = new LimitSettings(0, 15, 15)
            {
                GotoSideNearMeridian = GotoSide.NormalKeepSmall, KeepSideMaxMoveDegrees = 3
            },
            LimitActions = new LimitActionSettings { TrackingLimitMarginMinutes = 20 }
        });

        var slot = Saved["slots"]![0]!;
        slot["limits"]!["gotoSideNearMeridian"]!.GetValue<string>().ShouldBe("normalKeepSmall");
        slot["limits"]!["keepSideMaxMoveDegrees"]!.GetValue<double>().ShouldBe(3);
        slot["limitActions"]!["trackingLimitMarginMinutes"]!.GetValue<double>().ShouldBe(20);
        Saved["schemaVersion"]!.GetValue<int>().ShouldBe(SettingsService.CurrentVersion);
        SettingsService.CurrentVersion.ShouldBe(3);
        var read = Open().GetSlot(1);
        read.Limits.ShouldBe(settings.GetSlot(1).Limits);
        read.LimitActions.ShouldBe(settings.GetSlot(1).LimitActions);
    }

    [Theory]
    [InlineData(GotoSide.KeepCurrent, "keepCurrent")]
    [InlineData(GotoSide.Normal, "normal")]
    [InlineData(GotoSide.NormalKeepSmall, "normalKeepSmall")]
    [InlineData(GotoSide.Shortest, "shortest")]
    public void Each_option_is_saved_by_its_name_and_read_again(GotoSide option, string name)
    {
        Open().UpdateSlot(1, s => s with { Limits = new LimitSettings { GotoSideNearMeridian = option } });

        Saved["slots"]![0]!["limits"]!["gotoSideNearMeridian"]!.GetValue<string>().ShouldBe(name);
        Open().GetSlot(1).Limits!.GotoSideNearMeridian.ShouldBe(option);
    }

    [Theory]
    [InlineData(0.5)]
    [InlineData(5)]
    [InlineData(15)]
    public void A_keep_side_move_in_range_is_accepted(double degrees) =>
        SettingsValidator.Check(Moving(degrees)).ShouldBeEmpty();

    [Theory]
    [InlineData(0)]
    [InlineData(0.4)]
    [InlineData(15.1)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public void A_keep_side_move_out_of_range_is_refused(double degrees) =>
        SettingsValidator.Check(Moving(degrees)).ShouldBe([new SettingsProblem("limits.keepSideMaxMoveDegrees", Move)]);

    [Theory]
    [InlineData(0)]
    [InlineData(10)]
    [InlineData(60)]
    public void A_margin_in_range_is_accepted(double minutes) =>
        SettingsValidator.Check(Within(minutes)).ShouldBeEmpty();

    [Theory]
    [InlineData(-1)]
    [InlineData(60.5)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public void A_margin_out_of_range_is_refused(double minutes) =>
        SettingsValidator.Check(Within(minutes))
            .ShouldBe([new SettingsProblem("limitActions.trackingLimitMarginMinutes", Margin)]);

    [Fact]
    public void An_option_there_is_not_is_refused() =>
        SettingsValidator.Check(new SlotSettings
        {
            Slot = 1, Limits = new LimitSettings { GotoSideNearMeridian = (GotoSide)4 }
        }).ShouldHaveSingleItem().Path.ShouldBe("limits.gotoSideNearMeridian");

    private static SlotSettings Moving(double degrees) =>
        new() { Slot = 1, Limits = new LimitSettings { KeepSideMaxMoveDegrees = degrees } };

    private static SlotSettings Within(double minutes) =>
        new() { Slot = 1, LimitActions = new LimitActionSettings { TrackingLimitMarginMinutes = minutes } };
}
