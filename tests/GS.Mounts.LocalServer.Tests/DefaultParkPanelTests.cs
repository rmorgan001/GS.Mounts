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
using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Domain;
using GS.Mounts.Infrastructure.Settings;
using GS.Mounts.LocalServer.Sessions;
using GS.Mounts.LocalServer.Voice;
using GS.Mounts.LocalServer.Web;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>
/// The mount panel, which every page works through, refuses to change, rename, replace or delete the built-in park
/// position, and takes it by its name where one is chosen.
/// </summary>
public sealed class DefaultParkPanelTests : IDisposable
{
    private const string CannotChange = "Default is the built-in park position: it cannot be changed or renamed";
    private const string NameTaken = "Default is the name of the built-in park position: choose another name";
    private const string CannotDelete = "Default is the built-in park position: it cannot be deleted";

    // Away from where the simulator starts and from a German mount's Default, which are both at 90, 90.
    private static readonly ParkPosition Roof = new("Roof", new AxisPosition(70, 60));
    private static readonly ParkPosition Lid = new("Lid", new AxisPosition(1, 2));

    private sealed class Speaker : ISpeech
    {
        public ConcurrentQueue<string> Said { get; } = new();

        public IReadOnlyList<string> Voices() => [];

        public void Say(string text, string voice, int volume) => Said.Enqueue(text);
    }

    private readonly Speaker _speaker = new();
    private readonly SessionHarness _h = new();
    private readonly SlotManager _slots;

    public DefaultParkPanelTests() =>
        _slots = new SlotManager(_h.Services with { Voice = new VoiceAnnouncer(_h.Settings, _speaker, _h.Monitor) });

    public void Dispose()
    {
        _slots.Dispose();
        _h.Dispose();
    }

    private IMountPanel Panel(int slot = 1) =>
        new SlotDirectory(_slots, _h.Settings, sites: _h.Sites, monitor: _h.Monitor).Panel(slot);

    private SlotSettings Saved => _h.Settings.GetSlot(1);

    private ActiveMount Mount => _slots[1].Mount;

    private void Configure(string? chosen, params ParkPosition[] positions) => _h.Configure(1, s => s with
    {
        Voice = true, Park = s.Park with { Positions = positions, Name = chosen }
    });

    private static void Refused(Action command, string message) =>
        Should.Throw<SettingsException>(command).Message.ShouldBe(message);

    private void ShouldHold(string? chosen, params ParkPosition[] positions)
    {
        Saved.Park.Positions.ShouldBe(positions);
        Saved.Park.Name.ShouldBe(chosen);
    }

    // Speech is said in the order it was asked for: had anything been announced before, it would be heard first.
    private void ShouldHaveAnnouncedNothing()
    {
        Panel().Announce(MountAnnouncement.SettingsSaved);
        SessionHarness.Until(() => _speaker.Said.Contains("1, settings saved"), "the settings to be said saved");
        _speaker.Said.ShouldBe(["1, settings saved"]);
    }

    private void ShouldStandAt(AxisPosition where)
    {
        var at = Mount.State.ReadFreshPosition();
        at.Axis1Degrees.ShouldBe(where.Axis1Degrees, 0.1);
        at.Axis2Degrees.ShouldBe(where.Axis2Degrees, 0.1);
    }

    private string[] Commands(string command) =>
        [.. _h.Monitor.Entries.Where(e => e.Slot == 1 && e.Message.Split('|')[0] == command).Select(e => e.Message)];

    // ---- Refused -----------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("Default")]
    [InlineData(" default ")]
    public void Default_cannot_be_changed_or_renamed(string name)
    {
        Configure("Roof", Roof);

        Refused(() => Panel().SaveParkPosition(name, Lid), CannotChange);
        // Its own name kept, as an edit of its angles would send it.
        Refused(() => Panel().SaveParkPosition(name, Lid with { Name = name }), CannotChange);

        ShouldHold("Roof", Roof);
        ShouldHaveAnnouncedNothing();
    }

    [Theory]
    [InlineData("Default")]
    [InlineData(" DEFAULT ")]
    public void The_name_is_refused_for_a_new_position_and_a_rename(string name)
    {
        Configure("Roof", Roof);

        Refused(() => Panel().SaveParkPosition(null, Lid with { Name = name }), NameTaken);
        Refused(() => Panel().SaveParkPosition("Roof", Roof with { Name = name }), NameTaken);

        ShouldHold("Roof", Roof);
        ShouldHaveAnnouncedNothing();
    }

    [Theory]
    [InlineData("Default")]
    [InlineData(" default ")]
    public void Default_cannot_be_deleted(string name)
    {
        Configure("Roof", Roof);

        Refused(() => Panel().DeleteParkPosition(name), CannotDelete);

        ShouldHold("Roof", Roof);
        ShouldHaveAnnouncedNothing();
    }

    // Saved, the position would be given a number, and a limit or the watchdog that names Default would follow it there:
    // the mount would park unattended at the angles that were typed.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void What_parks_at_Default_is_not_moved_to_a_position_given_its_name(bool limit)
    {
        void Park(params ParkPosition[] positions) => _h.Configure(1, s => s with
        {
            Voice = true, Park = s.Park with { Positions = positions, Name = null },
            LimitActions = limit
                ? s.LimitActions with { Meridian = LimitAction.Park, MeridianPark = "Default" }
                : s.LimitActions,
            Watchdog = limit ? s.Watchdog : s.Watchdog with { ParkName = "Default" }
        });

        void ShouldStillNameDefault() =>
            (limit ? Saved.LimitActions.MeridianPark : Saved.Watchdog.ParkName).ShouldBe("Default");

        Park();
        Refused(() => Panel().SaveParkPosition(null, Lid with { Name = "Default" }), NameTaken);
        ShouldHold(null);
        ShouldStillNameDefault();

        Park(Roof);
        Refused(() => Panel().SaveParkPosition("Roof", Roof with { Name = " default " }), NameTaken);
        ShouldHold(null, Roof);
        ShouldStillNameDefault();
        ShouldHaveAnnouncedNothing();
    }

    [Fact]
    public void A_numbered_one_is_the_users_to_change()
    {
        Configure("Default1", Roof with { Name = "Default1" });

        Panel().SaveParkPosition("Default1", Lid);
        ShouldHold("Lid", Lid);

        Panel().SaveParkPosition("Lid", Lid with { Name = "Default1" });
        ShouldHold("Default1", Lid with { Name = "Default1" });

        Panel().DeleteParkPosition("Default1");
        ShouldHold(null);
    }

    [Fact]
    public void A_refused_command_is_in_the_log()
    {
        Refused(() => Panel().DeleteParkPosition("Default"), CannotDelete);
        Refused(() => Panel().SaveParkPosition("Default", Lid), CannotChange);

        Commands("DeleteParkPosition").ShouldBe(["DeleteParkPosition|Default"]);
        Commands("SaveParkPosition").ShouldBe(["SaveParkPosition|Default|Lid|1|2"]);
    }

    // ---- Chosen by its name ------------------------------------------------------------------------------------

    [Theory]
    [InlineData("default")]
    [InlineData(null)]
    public void Default_can_be_chosen_by_name_or_by_null(string? name)
    {
        Configure("Roof", Roof);

        Panel().ChoosePark(name);

        ShouldHold(null, Roof);
        Commands("ChoosePark").ShouldBe(["ChoosePark|Default"]);
        SessionHarness.Until(() => !_speaker.Said.IsEmpty, "the choice to be said");
        _speaker.Said.ShouldBe(["1, park position Default chosen"]);
    }

    [Theory]
    [InlineData("Default")]
    [InlineData(null)]
    public void ReSync_to_Default_by_name_sets_the_usual_position(string? name)
    {
        Configure("Roof", Roof);
        _slots[1].Connect(1);
        // The simulator starts at Default, so it is put somewhere else first.
        Panel().ReSync(false, "Roof");
        ShouldStandAt(Roof.Position);
        var before = Mount.Layer.ReSyncCount;

        Panel().ReSync(false, name);

        ShouldStandAt(new AxisPosition(90, 90));
        Mount.Layer.ReSyncCount.ShouldBe(before + 1);
        Commands("ReSyncCommand").ShouldBe(["ReSyncCommand|Park|Roof", "ReSyncCommand|Park|Default"]);
    }

    // The settings no longer say where its Default is, but the connected mount knows.
    [Fact]
    public void ReSync_to_Default_works_for_a_connected_fork_whose_site_is_gone()
    {
        _h.Configure(1, s => s with
        {
            DriverSettings = new JsonObject { ["mountType"] = "Polar" }, Park = s.Park with { Positions = [Roof] }
        });
        _slots[1].Connect(1);
        _h.Settings.UpdateSlot(1, s => s with { Site = null });
        Panel().ReSync(false, "Roof");
        ShouldStandAt(Roof.Position);
        var before = Mount.Layer.ReSyncCount;

        Panel().ReSync(false, "Default");

        ShouldStandAt(DefaultPark.Position(AlignmentMode.Polar, 51.5).ShouldNotBeNull());
        Mount.Layer.ReSyncCount.ShouldBe(before + 1);
    }

    [Fact]
    public void ReSync_to_a_position_that_is_not_saved_is_refused()
    {
        Configure("Roof", Roof);
        _slots[1].Connect(1);

        Refused(() => Panel().ReSync(false, "Gone"), "There is no park position named Gone");

        Mount.Layer.ReSyncCount.ShouldBe(0);
    }

    // Saved as chosen, it would be found nowhere, and the mount would park at Default.
    [Fact]
    public void A_position_that_is_not_saved_cannot_be_chosen()
    {
        Configure("Roof", Roof);

        Refused(() => Panel().ChoosePark("Gone"), "There is no park position called Gone");

        ShouldHold("Roof", Roof);
    }

    // ---- Where it is -------------------------------------------------------------------------------------------

    [Fact]
    public void Where_Default_is_is_known_with_no_mount_connected()
    {
        Panel().Read().Connected.ShouldBeFalse();
        Panel().Read().UsualPark.ShouldBe(new AxisPosition(90, 90));

        _h.Configure(1, s => s with { DriverSettings = new JsonObject { ["mountType"] = "Polar" } });
        Panel().Read().UsualPark.ShouldBe(DefaultPark.Position(AlignmentMode.Polar, 51.5).ShouldNotBeNull());

        _h.Settings.UpdateSlot(1, s => s with { Site = null });
        Panel().Read().UsualPark.ShouldBeNull();

        _h.Settings.GetSlot(2).IsConfigured.ShouldBeFalse();
        Panel(2).Read().UsualPark.ShouldBeNull();
    }
}
