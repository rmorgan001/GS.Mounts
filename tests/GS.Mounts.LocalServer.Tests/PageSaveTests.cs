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
    public void A_save_of_the_Setup_page_keeps_the_three()
    {
        _h.Configure(1, s => s with
        {
            Limits = s.Limits! with { GotoSideNearMeridian = GotoSide.NormalKeepSmall, KeepSideMaxMoveDegrees = 3 },
            LimitActions = s.LimitActions with { TrackingLimitMarginMinutes = 20 }
        });
        void AreKept()
        {
            Saved.Limits.ShouldNotBeNull().GotoSideNearMeridian.ShouldBe(GotoSide.NormalKeepSmall);
            Saved.Limits.KeepSideMaxMoveDegrees.ShouldBe(3);
            Saved.LimitActions.TrackingLimitMarginMinutes.ShouldBe(20);
        }

        var view = new SlotSetupViewModel(Setup, 1) { HourAngleEast = "5", TrackingLimit = "4" };
        view.Save().ShouldBeTrue(view.ErrorMessage);
        (Saved.Limits!.HourAngleLimitEastDegrees, Saved.LimitActions.TrackingLimitDegrees).ShouldBe((5, 4));
        AreKept();

        // Emptied, the boxes put the limits back to their defaults, and these are not among the boxes.
        (view.MinimumAltitude, view.HourAngleEast, view.HourAngleWest) = ("", "", "");
        view.Save().ShouldBeTrue(view.ErrorMessage);
        Saved.Limits!.HourAngleLimitEastDegrees.ShouldBe(15);
        AreKept();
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
