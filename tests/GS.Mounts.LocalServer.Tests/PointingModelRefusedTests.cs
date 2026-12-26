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
using System.Reflection;
using ASCOM.DeviceInterface;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Infrastructure.PointingModel;
using GS.Mounts.LocalServer.Com;
using GS.Mounts.LocalServer.Hosting;
using GS.Mounts.LocalServer.Web;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>
/// What a person is told on the page and by the alerts when a pointing model's file is held by another program or in a
/// newer format (docs/specs/pointing-model.md, section 10.3). The files are held by the test until it lets them go.
/// </summary>
public sealed class PointingModelRefusedTests : IDisposable
{
    private const string Newer = """{ "SchemaVersion": 2 }""";
    private readonly SessionHarness _h = new(withAlerts: true);
    private readonly ServerLifetime _lifetime;
    private readonly ITelescopeV4 _telescope;
    private readonly string _folder;

    public PointingModelRefusedTests()
    {
        _lifetime = new ServerLifetime(_h.Clock, false, () => false, () => null, () => { });
        _telescope = new Telescope1(new ComContext(_lifetime, _h.Slots, _h.Monitor, _h.Settings, _h.Clock));
        _h.Settings.UpdateServer(_h.Settings.Server with { PointingModel = true });
        var root = (string)typeof(SessionHarness)
            .GetField("_folder", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(_h)!;
        _folder = Directory.CreateDirectory(Path.Combine(root, "PointingModels", "Mount1")).FullName;
    }

    public void Dispose()
    {
        _lifetime.Dispose();
        _h.Dispose();
    }

    private string In(string name) => Path.Combine(_folder, name);

    private FileStream Hold(string name, FileShare share = FileShare.None) =>
        new(In(name), FileMode.Open, FileAccess.Read, share);

    private PointingModelService Service => _h.Slots[1].Mount.PointingModel!;

    private Task Done() => Service.Drain().WaitAsync(TimeSpan.FromSeconds(60));

    // The tries at a held file run one after another without the wait between them, and an answer is waited for far
    // longer than any computer needs: no test turns on which of the two is the longer.
    private static void NoWaits(PointingModelService service)
    {
        Set("HeldWait", (Action)(() => { }));
        Set("AnswerWait", TimeSpan.FromMinutes(5));

        void Set(string name, object value) => typeof(PointingModelService)
            .GetProperty(name, BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(service, value);
    }

    private async Task<(IMountPanel Panel, Guid Model)> Connected()
    {
        _telescope.Connected = true;
        NoWaits(Service);
        await Done();
        var panel = new MountPanel(_h.Slots[1], _h.Settings, new PulseHistory());
        return (panel, panel.ReadPointingModel().ModelId);
    }

    private Alert[] Files() => [.. _h.Alerts!.All().Where(a => a.Key == AlertCatalog.PointingModelFiles(1))];

    private Alert[] Lost() => [.. _h.Alerts!.All().Where(a => a.Key == AlertCatalog.PointingModelLost(1))];

    [Theory]
    [InlineData(FileShare.None)]
    [InlineData(FileShare.Read)]
    public async Task A_rename_of_a_model_whose_file_is_held_is_refused_to_the_one_who_asked(FileShare share)
    {
        var (panel, model) = await Connected();

        using (Hold("Model 1a.json", share))
            Should.Throw<Exception>(() => panel.PointingChangeModel(model, "Esprit", "", "", false)).Message.ShouldBe(
                "The pointing model Model 1a was not renamed, and nothing else typed was saved: another program holds "
                + "Model 1a.json");

        panel.ReadPointingModel().ModelName.ShouldBe("Model 1a");
        File.Exists(In("Model 1a.json")).ShouldBeTrue();
        panel.PointingChangeModel(model, "Esprit", "", "", false);
        panel.ReadPointingModel().ModelName.ShouldBe("Esprit");
    }

    [Theory]
    [InlineData(FileShare.None)]
    [InlineData(FileShare.Read)]
    public async Task A_delete_of_a_model_whose_file_is_held_is_refused_to_the_one_who_asked(FileShare share)
    {
        var (panel, model) = await Connected();

        using (Hold("Model 1a.json", share))
            Should.Throw<Exception>(() => panel.PointingDeleteModel(model)).Message
                .ShouldBe("The pointing model Model 1a was not deleted: another program holds Model 1a.json");

        var state = panel.ReadPointingModel();
        state.ModelId.ShouldBe(model);
        state.Models.ShouldHaveSingleItem();
        state.DeletedModels.ShouldBeEmpty();
        File.Exists(In("Model 1a.json")).ShouldBeTrue();
    }

    [Fact]
    public async Task A_model_whose_file_a_newer_version_has_written_since_is_neither_renamed_nor_deleted_and_that_is_said()
    {
        var (panel, model) = await Connected();
        File.WriteAllText(In("Model 1a.json"), Newer);
        const string why = "Model 1a.json was written by a newer version of GS.Mounts and is left as it is";

        Should.Throw<Exception>(() => panel.PointingChangeModel(model, "Esprit", "", "", false)).Message
            .ShouldBe("The pointing model Model 1a was not renamed, and nothing else typed was saved: " + why);
        Should.Throw<Exception>(() => panel.PointingDeleteModel(model)).Message
            .ShouldBe("The pointing model Model 1a was not deleted: " + why);

        File.ReadAllText(In("Model 1a.json")).ShouldBe(Newer);
    }

    [Theory]
    [InlineData(FileShare.None, false)]
    [InlineData(FileShare.Read, false)]
    [InlineData(FileShare.None, true)]
    public async Task An_undo_of_a_delete_that_cannot_be_made_is_refused_to_the_one_who_asked(FileShare share, bool newer)
    {
        var (panel, model) = await Connected();
        panel.PointingDeleteModel(model);
        await Done();
        var file = Directory.GetFiles(In("deleted"), "Model 1a.json", SearchOption.AllDirectories).ShouldHaveSingleItem();
        if (newer) File.WriteAllText(file, Newer);

        using (newer ? null : new FileStream(file, FileMode.Open, FileAccess.Read, share))
            Should.Throw<Exception>(() => panel.PointingUndoDelete(model)).Message.ShouldBe(
                "The pointing model Model 1a was not brought back: " + (newer
                    ? "Model 1a.json was written by a newer version of GS.Mounts and is left as it is"
                    : "another program holds Model 1a.json"));

        File.Exists(file).ShouldBeTrue();
        panel.ReadPointingModel().Models.ShouldAllBe(m => m.Id != model);
        if (newer) return;
        panel.PointingUndoDelete(model);
        panel.ReadPointingModel().Models.ShouldContain(m => m.Id == model);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_frame_left_as_it_is_raises_one_alert_at_a_connect_and_is_tried_once(bool newer)
    {
        File.WriteAllText(In("frame.json"), Newer);
        using (newer ? null : Hold("frame.json")) _telescope.Connected = true;

        Files().ShouldHaveSingleItem().Count.ShouldBe(1);
        // In the server every error anything logs becomes an alert of its own.
        _h.Monitor.Entries.ShouldNotContain(e => e.Type == MonitorType.Error);
        _h.Monitor.Entries.Count(e => e.Message.StartsWith("The pointing model could not start", StringComparison.Ordinal))
            .ShouldBe(1);
        _h.Slots[1].Mount.PointingModel.ShouldBeNull();
    }

    [Fact]
    public async Task After_a_frame_was_left_the_switch_turned_off_and_on_tries_it_again()
    {
        File.WriteAllText(In("frame.json"), Newer);
        _telescope.Connected = true;
        _h.Slots[1].Mount.PointingModel.ShouldBeNull();
        File.Delete(In("frame.json"));

        _h.Settings.UpdateServer(_h.Settings.Server with { PointingModel = false });
        _h.Settings.UpdateServer(_h.Settings.Server with { PointingModel = true });

        SessionHarness.Until(() => _h.Slots[1].Mount.PointingModel is not null, "the model to start with the switch");
        await Done();
    }

    [Fact]
    public async Task The_alert_of_an_edit_not_saved_ends_when_the_edit_is_saved()
    {
        var (panel, model) = await Connected();
        using (Hold("Model 1a.json"))
        {
            panel.PointingChangeModel(model, "Model 1a", "Esprit", "", false);
            Files().ShouldHaveSingleItem().Resolved.ShouldBeFalse();
            panel.ReadPointingModel().ModelUnsaved.ShouldBeTrue();
        }

        panel.PointingChangeModel(model, "Model 1a", "Esprit", "a note", false);

        Files().ShouldHaveSingleItem().Resolved.ShouldBeTrue();
        panel.ReadPointingModel().ModelUnsaved.ShouldBeFalse();
        File.ReadAllText(In("Model 1a.json")).ShouldContain("Esprit");
    }

    [Fact]
    public async Task An_edit_lost_at_the_end_leaves_an_alert_that_says_so()
    {
        var (panel, model) = await Connected();
        using (Hold("Model 1a.json"))
        {
            panel.PointingChangeModel(model, "Model 1a", "Esprit", "", false);
            _telescope.Connected = false;
        }

        Files().ShouldHaveSingleItem().Resolved.ShouldBeTrue("it is no longer to be saved later");
        var alert = Lost().ShouldHaveSingleItem();
        alert.Message.ShouldContain("is lost: another program holds Model 1a.json");

        // Nothing makes good what is lost: the next connect, with nothing wrong, leaves it to be read.
        _telescope.Connected = true;
        await Done();
        alert = Lost().ShouldHaveSingleItem();
        (alert.Resolved, alert.Acknowledged).ShouldBe((false, false));
    }

    [Fact]
    public async Task What_a_second_disconnect_loses_is_added_to_the_alert_until_it_is_read()
    {
        const string log = "Model 1a.points.jsonl";
        await Connected();
        await Sync(1);
        // Another program has it open for reading, all the while: it can be read and not written.
        using (Hold(log, FileShare.Read))
        {
            await Sync(5);
            _telescope.Connected = false;
            await Connected();
            await Sync(1);
            _telescope.Connected = false;

            var alert = Lost().ShouldHaveSingleItem();
            const string why = "another program holds " + log;
            alert.Message.ShouldBe(
                $"The last 5 syncs of the pointing model Model 1a could not be saved and are lost: {why}. "
                + $"The last sync of the pointing model Model 1a could not be saved and is lost: {why}");
            _h.Monitor.Entries.Count(e => e.Message.Contains("The last 5 syncs", StringComparison.Ordinal))
                .ShouldBe(1, "the log has each loss once");

            // Once it is read, what is lost later is told by itself.
            _h.Alerts!.Acknowledge(alert.Id);
            await Connected();
            await Sync(2);
            _telescope.Connected = false;
        }

        Lost().Single(a => !a.Acknowledged).Message.ShouldStartWith("The last 2 syncs");
    }

    private async Task Sync(int count)
    {
        _telescope.Tracking = true;
        for (var i = 0; i < count; i++)
            _telescope.SyncToCoordinates(_telescope.RightAscension, _telescope.Declination - 0.01);
        await Done();
    }

    // The user did as the alert says.
    [Theory]
    [InlineData("Model 1a.json")]
    [InlineData("Model 1a.points.jsonl")]
    [InlineData("frame.json")]
    public async Task The_alert_that_no_model_is_in_use_ends_with_the_next_connect_that_finds_nothing_wrong(string held)
    {
        await Connected();
        _telescope.Connected = false;
        if (!File.Exists(In(held))) File.WriteAllText(In(held), "");
        using (Hold(held)) _telescope.Connected = true;
        _h.Slots[1].Mount.PointingModel.ShouldBeNull();
        var alert = Files().ShouldHaveSingleItem();
        (alert.Count, alert.Resolved).ShouldBe((1, false));
        alert.Message.ShouldContain("Connect it again once no other program holds the file");
        _h.Monitor.Entries.ShouldNotContain(e => e.Type == MonitorType.Error);

        _telescope.Connected = false;
        _telescope.Connected = true;
        await Done();

        Files().ShouldHaveSingleItem().Resolved.ShouldBeTrue();
    }

    [Fact]
    public async Task What_is_still_so_when_something_else_is_mended_is_listed_quietly()
    {
        var (panel, model) = await Connected();
        panel.PointingNewModel("Other", "");
        using (Hold("Other.json"))
        {
            using (Hold("Model 1a.json"))
            {
                panel.PointingChangeModel(model, "Model 1a", "Esprit", "", false);
                panel.PointingChangeModel(panel.ReadPointingModel().ModelId, "Other", "Reflector", "", false);
            }

            panel.PointingChangeModel(model, "Model 1a", "Esprit", "a note", false);

            var still = Files().Where(a => !a.Resolved).ShouldHaveSingleItem();
            still.Quiet.ShouldBeTrue("it has been told of once");
            still.Message.ShouldContain("Other");
            still.Message.ShouldNotContain("Model 1a");
        }
    }

    [Fact]
    public async Task Choosing_copying_and_exporting_a_model_that_cannot_be_read_are_refused_to_the_one_who_asked()
    {
        var (panel, model) = await Connected();
        panel.PointingNewModel("Other", "");
        var other = panel.ReadPointingModel().ModelId;
        File.WriteAllText(In("Model 1a.points.jsonl"), "");

        using (Hold("Model 1a.points.jsonl"))
        {
            Should.Throw<Exception>(() => panel.PointingSelectModel(model)).Message.ShouldBe(
                "The pointing model Model 1a was not chosen, and Other is still in use: The syncs of the pointing "
                + "model Model 1a could not be read: another program holds Model 1a.points.jsonl");
            Should.Throw<Exception>(() => panel.PointingCopyModel(model, "Copy")).Message
                .ShouldBe("The pointing model Model 1a was not copied: another program holds Model 1a.points.jsonl");
            Should.Throw<Exception>(() => panel.PointingExportModel(model)).Message
                .ShouldBe("The pointing model Model 1a was not exported: another program holds Model 1a.points.jsonl");
        }

        panel.ReadPointingModel().ModelId.ShouldBe(other);
        panel.ReadPointingModel().Models.Count.ShouldBe(2);
    }

    [Fact]
    public async Task A_new_model_that_cannot_be_written_is_refused_to_the_one_who_asked()
    {
        var (panel, model) = await Connected();
        // The name of the file it is first written to is taken by a folder.
        Directory.CreateDirectory(In("Other.json.tmp"));

        Should.Throw<Exception>(() => panel.PointingNewModel("Other", "")).Message
            .ShouldStartWith("No new pointing model was made: ");

        panel.ReadPointingModel().ModelId.ShouldBe(model);
    }

    [Fact]
    public async Task The_syncs_of_a_model_whose_log_is_held_are_shown_as_not_known()
    {
        var (panel, model) = await Connected();
        File.WriteAllText(In("Model 1a.points.jsonl"), "");

        using (Hold("Model 1a.points.jsonl")) panel.PointingNewModel("Other", "");

        panel.ReadPointingModel().Models.Single(m => m.Id == model).Syncs.ShouldBeNull();
    }
}
