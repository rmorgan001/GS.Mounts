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
using GS.Mounts.Abstractions.Drivers;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Pointing;
using GS.Mounts.Infrastructure.Import;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>Two browser tabs on the same settings, and what a page says of a save.</summary>
public sealed class PageSaveTests : IDisposable
{
    private readonly SessionHarness _h = new();

    public void Dispose() => _h.Dispose();

    private SlotSetup Setup => new(_h.Slots, _h.Settings, _h.Services.Drivers);
    private ServerSetup Server => new(_h.Settings, _h.Clock, 5050);
    private SlotSettings Saved => _h.Settings.GetSlot(1);
    private ISettingsService Settings => _h.Settings;

    // A server whose settings cannot be written.
    private sealed class Unwritten(ISlotSetup inner) : ISlotSetup
    {
        public IReadOnlyList<DriverChoice> Drivers => inner.Drivers;
        public SlotSettings Get(int slot) => inner.Get(slot);
        public bool IsConnected(int slot) => inner.IsConnected(slot);
        public void Save(int slot, Func<SlotSettings, SlotSettings> change) => inner.Save(slot, change);
        public bool SavesAreKept => false;
    }

    [Fact]
    public void A_second_tab_does_not_put_back_what_the_first_changed()
    {
        _h.Configure(1);
        var stale = new SlotSetupViewModel(Setup, 1);
        var other = new SlotSetupViewModel(Setup, 1) { MinimumAltitude = "20", HourAngleEast = "5" };
        other.Save().ShouldBeTrue(other.ErrorMessage);

        stale.VoiceVolume = 40;
        stale.Save().ShouldBeTrue(stale.ErrorMessage);

        Saved.Limits!.MinimumAltitudeDegrees.ShouldBe(20);
        Saved.Limits.HourAngleLimitEastDegrees.ShouldBe(5);
        Saved.VoiceVolume.ShouldBe(40);
        stale.MinimumAltitude.ShouldBe("20");
    }

    [Fact]
    public void What_the_page_itself_changed_is_saved_over_what_is_there()
    {
        _h.Configure(1);
        var mine = new SlotSetupViewModel(Setup, 1);
        _h.Settings.UpdateSlot(1, s => s with { Limits = new LimitSettings(20, 20, 20), SyncLimitDegrees = 40 });

        mine.MinimumAltitude = "10";
        mine.SyncLimit = "";
        mine.Save().ShouldBeTrue(mine.ErrorMessage);

        Saved.Limits!.MinimumAltitudeDegrees.ShouldBe(10);
        Saved.SyncLimitDegrees.ShouldBeNull();
    }

    [Fact]
    public void A_save_of_the_Setup_page_writes_what_the_fields_of_the_three_hold()
    {
        _h.Configure(1, s => s with
        {
            Limits = s.Limits! with { GotoSideNearMeridian = GotoSide.NormalKeepSmall, KeepSideMaxMoveDegrees = 3 },
            LimitActions = s.LimitActions with { TrackingLimitMarginMinutes = 20 }
        });
        void Are(GotoSide side, double move, double margin) =>
            (Saved.Limits!.GotoSideNearMeridian, Saved.Limits.KeepSideMaxMoveDegrees,
                Saved.LimitActions.TrackingLimitMarginMinutes).ShouldBe((side, move, margin));

        // Left as they are shown while others change.
        var view = new SlotSetupViewModel(Setup, 1) { HourAngleEast = "5", TrackingLimit = "4" };
        view.Save().ShouldBeTrue(view.ErrorMessage);
        (Saved.Limits!.HourAngleLimitEastDegrees, Saved.LimitActions.TrackingLimitDegrees).ShouldBe((5, 4));
        Are(GotoSide.NormalKeepSmall, 3, 20);

        (view.KeepSideMove, view.TrackingMargin) = ("8", "0");
        view.Save().ShouldBeTrue(view.ErrorMessage);
        Are(GotoSide.NormalKeepSmall, 8, 0);

        // The boxes above them emptied, the rest of the limits go back to their defaults, and these do not.
        (view.MinimumAltitude, view.HourAngleEast, view.HourAngleWest) = ("", "", "");
        view.GotoSide = GotoSide.Shortest;
        view.Save().ShouldBeTrue(view.ErrorMessage);
        Saved.Limits!.HourAngleLimitEastDegrees.ShouldBe(15);
        Are(GotoSide.Shortest, 8, 0);
    }

    [Fact]
    public void Emptied_limits_do_not_take_away_a_GoTo_side_chosen_since_the_page_was_opened()
    {
        _h.Configure(1);
        var stale = new SlotSetupViewModel(Setup, 1)
        {
            MinimumAltitude = "", HourAngleEast = "", HourAngleWest = ""
        };
        _h.Settings.UpdateSlot(1, s => s with { Limits = s.Limits! with { GotoSideNearMeridian = GotoSide.Normal } });

        stale.Save().ShouldBeTrue(stale.ErrorMessage);

        Saved.Limits.ShouldBe(new LimitSettings { GotoSideNearMeridian = GotoSide.Normal });
    }

    // With no limits saved, the page shows the defaults: only what was changed on it is saved over another tab's.
    [Fact]
    public void First_limits_of_a_page_do_not_put_back_a_GoTo_side_chosen_since_it_was_opened()
    {
        _h.Configure(1, s => s with { Limits = null });
        var stale = new SlotSetupViewModel(Setup, 1);
        var other = new SlotSetupViewModel(Setup, 1)
        {
            GotoSide = GotoSide.NormalKeepSmall, KeepSideMove = "3", TrackingMargin = "20"
        };
        other.Save().ShouldBeTrue(other.ErrorMessage);

        stale.HourAngleEast = "5";
        stale.Save().ShouldBeTrue(stale.ErrorMessage);

        Saved.Limits.ShouldBe(new LimitSettings(-90, 5)
        {
            GotoSideNearMeridian = GotoSide.NormalKeepSmall, KeepSideMaxMoveDegrees = 3
        });
        Saved.LimitActions.TrackingLimitMarginMinutes.ShouldBe(20);
        (stale.GotoSide, stale.KeepSideMove, stale.TrackingMargin).ShouldBe((GotoSide.NormalKeepSmall, "3", "20"));
    }

    [Fact]
    public void A_GoTo_side_chosen_on_the_page_is_saved_over_one_chosen_since_it_was_opened()
    {
        _h.Configure(1, s => s with { Limits = null });
        var stale = new SlotSetupViewModel(Setup, 1);
        _h.Settings.UpdateSlot(1, s => s with
        {
            Limits = new LimitSettings { GotoSideNearMeridian = GotoSide.Shortest, KeepSideMaxMoveDegrees = 3 },
            LimitActions = s.LimitActions with { TrackingLimitMarginMinutes = 20 }
        });

        (stale.GotoSide, stale.KeepSideMove, stale.TrackingMargin) = (GotoSide.NormalKeepSmall, "8", "30");
        stale.Save().ShouldBeTrue(stale.ErrorMessage);

        Saved.Limits.ShouldBe(new LimitSettings
        {
            GotoSideNearMeridian = GotoSide.NormalKeepSmall, KeepSideMaxMoveDegrees = 8
        });
        Saved.LimitActions.TrackingLimitMarginMinutes.ShouldBe(30);
    }

    // A page opened with no limits saved, and limits saved in another tab since.
    private SlotSetupViewModel OpenedBefore(LimitSettings saved)
    {
        _h.Configure(1, s => s with { Limits = null });
        var stale = new SlotSetupViewModel(Setup, 1);
        _h.Settings.UpdateSlot(1, s => s with { Limits = saved });
        return stale;
    }

    [Fact]
    public void Limits_saved_in_another_tab_survive_a_save_that_changed_only_the_GoTo_side()
    {
        var stale = OpenedBefore(new LimitSettings(10, 5, 20));

        stale.GotoSide = GotoSide.Normal;
        stale.Save().ShouldBeTrue(stale.ErrorMessage);

        Saved.Limits.ShouldBe(new LimitSettings(10, 5, 20) { GotoSideNearMeridian = GotoSide.Normal });
    }

    [Fact]
    public void Limits_saved_in_another_tab_survive_a_save_that_changed_only_one_flip_angle()
    {
        var stale = OpenedBefore(new LimitSettings(10, 5, 20));

        stale.HourAngleWest = "30";
        stale.Save().ShouldBeTrue(stale.ErrorMessage);

        // The angle changed on both is the page's, and the rest are the other tab's.
        Saved.Limits.ShouldBe(new LimitSettings(10, 5, 30));
    }

    [Fact]
    public void Limits_changed_on_the_page_are_saved_over_those_of_another_tab()
    {
        var stale = OpenedBefore(new LimitSettings(10, 5, 20));

        (stale.MinimumAltitude, stale.HourAngleEast) = ("25", "8");
        stale.Save().ShouldBeTrue(stale.ErrorMessage);

        Saved.Limits.ShouldBe(new LimitSettings(25, 8, 20));
    }

    [Fact]
    public void Limits_put_back_to_none_in_another_tab_are_not_brought_back_by_one_flip_angle()
    {
        _h.Configure(1, s => s with { Limits = new LimitSettings(10, 5, 20) });
        var stale = new SlotSetupViewModel(Setup, 1);
        _h.Settings.UpdateSlot(1, s => s with { Limits = null });

        stale.HourAngleWest = "30";
        stale.Save().ShouldBeTrue(stale.ErrorMessage);

        Saved.Limits.ShouldBe(new LimitSettings { HourAngleLimitWestDegrees = 30 });
    }

    // A mount always has limit actions, the usual ones if none were saved, so there is always one to compare with.
    [Fact]
    public void Limit_actions_saved_in_another_tab_survive_a_save_that_changed_only_the_tracking_limit()
    {
        _h.Configure(1);
        Saved.LimitActions.ShouldBe(new LimitActionSettings());
        var stale = new SlotSetupViewModel(Setup, 1);
        var theirs = new LimitActionSettings
        {
            Meridian = LimitAction.Nothing, Horizon = LimitAction.Nothing, TrackingLimitMarginMinutes = 20
        };
        _h.Settings.UpdateSlot(1, s => s with { LimitActions = theirs });

        stale.TrackingLimit = "4";
        stale.Save().ShouldBeTrue(stale.ErrorMessage);

        Saved.LimitActions.ShouldBe(theirs with { TrackingLimitDegrees = 4 });
    }

    [Fact]
    public void Emptied_limits_with_nothing_else_chosen_are_still_saved_as_none()
    {
        _h.Configure(1);
        var view = new SlotSetupViewModel(Setup, 1)
        {
            MinimumAltitude = "", HourAngleEast = "", HourAngleWest = ""
        };

        view.Save().ShouldBeTrue(view.ErrorMessage);

        Saved.Limits.ShouldBeNull();
    }

    [Fact]
    public void A_second_settings_tab_does_not_put_back_what_the_first_changed()
    {
        var stale = new ServerSettingsViewModel(Server);
        var other = new ServerSettingsViewModel(Server) { LogRetentionDays = "300", CheckUpdates = false };
        other.Save().ShouldBeTrue(other.ErrorMessage);

        stale.Language = "de-DE";
        stale.Save().ShouldBeTrue(stale.ErrorMessage);

        _h.Settings.Server.LogRetentionDays.ShouldBe(300);
        _h.Settings.Server.Updates.CheckDaily.ShouldBeFalse();
        _h.Settings.Server.Language.ShouldBe("de-DE");
    }

    [Fact]
    public void A_tab_opened_before_an_import_does_not_undo_it()
    {
        _h.Configure(1);
        _h.Configure(2, s => s with { GuideRates = new GuideRateSettings(0.002, 0.003), SyncLimitDegrees = 40 });
        var stale = new SlotSetupViewModel(Setup, 1);
        var import = new GsServerImport(_h.Settings, _h.Monitor, _ => false, "", []);
        import.Apply(import.PreviewMount(1, import.Mounts(1).Single()), [ImportGroup.Guiding, ImportGroup.Limits]);

        stale.DisplayName = "Shed";
        stale.Save().ShouldBeTrue(stale.ErrorMessage);

        Saved.GuideRates.ShouldBe(new GuideRateSettings(0.002, 0.003));
        Saved.SyncLimitDegrees.ShouldBe(40);
        Saved.DisplayName.ShouldBe("Shed");
    }

    [Fact]
    public void Changes_to_the_server_settings_at_the_same_moment_all_survive()
    {
        for (var round = 0; round < 25; round++)
        {
            Settings.UpdateServer(s => s with { LogRetentionDays = 7, GamepadOn = false });
            Parallel.Invoke(
                () => Settings.UpdateServer(s => s with { LogRetentionDays = 30 }),
                () => Settings.UpdateServer(s => s with { GamepadOn = true }));

            (_h.Settings.Server.LogRetentionDays, _h.Settings.Server.GamepadOn).ShouldBe((30, true));
        }
    }

    [Fact]
    public void A_save_that_is_not_written_to_disk_says_so()
    {
        _h.Configure(1);
        var view = new SlotSetupViewModel(new Unwritten(Setup), 1) { DisplayName = "Shed" };

        view.Save().ShouldBeTrue();

        view.ErrorMessage.ShouldNotBeNull().ShouldContain("not written");
    }

    [Fact]
    public void A_value_that_waits_for_the_next_connection_is_named()
    {
        _h.Configure(1);
        _h.Session().Connect(1);
        var view = new SlotSetupViewModel(Setup, 1);
        view.MinPulseRa = "35";
        view.RaTrackingOffset = "10";

        view.Save().ShouldBeTrue(view.ErrorMessage);

        view.WaitingForConnection.ShouldBe(["MinPulseRa", "RaTrackingOffset"]);
        view.DisplayName = "Shed";
        view.Save().ShouldBeTrue(view.ErrorMessage);
        view.WaitingForConnection.ShouldBeEmpty();
    }
}
