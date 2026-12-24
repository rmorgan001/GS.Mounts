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
using System.Text.RegularExpressions;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Drivers.Tests.SkyWatcher;
using GS.Mounts.LocalServer.Sessions;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>PPEC and its training, GSServer's PPEC bar, at the foot of the hand control.</summary>
public sealed class PPecTests : IDisposable
{
    // Digit A: 2 is PPEC on, 1 training. Digit B: this mount has PPEC.
    private const string Off = "0E6000";
    private const string Training = "1E6000";

    private readonly SessionHarness _h = new();
    private readonly FakeSkyWatcher _mount = new();
    private readonly SlotManager _slots;

    public PPecTests() =>
        _slots = new SlotManager(_h.Services with
        {
            Drivers = [.. _h.Services.Drivers, new FakeSkyWatcherFactory(_mount)]
        });

    public void Dispose()
    {
        _slots.Dispose();
        _h.Dispose();
    }

    private IMountPanel Connected(string capabilities = Off)
    {
        _mount.Axis1.Capabilities = _mount.Axis2.Capabilities = capabilities;
        _h.Settings.Save(SessionHarness.Simulated(6) with { DriverId = "SkyWatcher" });
        _slots[6].Connect(1);
        return new SlotDirectory(_slots, _h.Settings).Panel(6);
    }

    // 5 of the PEC review: the mount's own correction and the server's would correct the same error twice.
    [Fact]
    public void A_curve_is_not_played_while_the_mounts_own_correction_is_on()
    {
        Connected("2E6000");
        var pec = _slots[6].Pec;
        pec.Select(pec.Import(PecReviewTests.Curve("mine"), "mine.json"));

        Should.Throw<InvalidOperationException>(() => pec.SetPlayback(true, true)).Message.ShouldContain("PPEC");
        Should.Throw<InvalidOperationException>(() => pec.StartCapture(Abstractions.Ui.PecSource.Simulator, 1)).Message.ShouldContain("PPEC");
    }

    [Fact]
    public void The_mounts_own_correction_is_not_switched_on_under_a_playing_curve()
    {
        var panel = Connected();
        var pec = _slots[6].Pec;
        pec.Select(pec.Import(PecReviewTests.Curve("mine"), "mine.json"));
        var until = DateTime.UtcNow.AddSeconds(15);
        while (!pec.Read().Available && DateTime.UtcNow < until) Thread.Sleep(100);
        pec.SetPlayback(true, true);

        Should.Throw<InvalidOperationException>(() => panel.SetPPec(true)).Message.ShouldContain("PEC");
    }

    // The review of 2026-12-24: the controller goes on training across connections, and a curve or a capture could start
    // under it.
    [Fact]
    public void A_curve_is_not_played_nor_a_capture_started_while_the_mount_is_training_its_own()
    {
        Connected(Training);
        var pec = _slots[6].Pec;
        pec.Select(pec.Import(PecReviewTests.Curve("mine"), "mine.json"));
        SessionHarness.Until(() => pec.Read().Available, "the engine to see the mount", 15);

        Should.Throw<InvalidOperationException>(() => pec.SetPlayback(true, true)).Message.ShouldContain("PPEC training");
        Should.Throw<InvalidOperationException>(() => pec.StartCapture(PecSource.Simulator, 1))
            .Message.ShouldContain("PPEC training");

        pec.IsPlaying.ShouldBeFalse();
        var status = pec.Status();
        status.Ready.ShouldBeFalse();
        status.Unavailable.ShouldNotBeNull().ShouldContain("PPEC training");
    }

    // On, the refusal says so, and not that it is training.
    [Fact]
    public void The_refusal_says_whether_the_mounts_own_correction_is_on_or_being_trained()
    {
        Connected("2E6000");
        var pec = _slots[6].Pec;
        pec.Select(pec.Import(PecReviewTests.Curve("mine"), "mine.json"));

        var why = Should.Throw<InvalidOperationException>(() => pec.SetPlayback(true, true)).Message;

        why.ShouldContain("PPEC off");
        why.ShouldNotContain("training");
    }

    [Fact]
    public void Play_on_connect_does_not_start_a_curve_while_the_mount_is_training_its_own()
    {
        _mount.Axis1.Capabilities = _mount.Axis2.Capabilities = Training;
        // Parked, with a curve that counts from what the slot's step count does: it would play by itself.
        _h.Settings.Save(SessionHarness.Simulated(6) with
        {
            DriverId = "SkyWatcher", ShowPecTab = true,
            Park = new Abstractions.Settings.ParkSettings { AtPark = true },
            Pec = new Abstractions.Settings.PecSettings { Model = "kept", Lineage = "run:kept", PlayOnConnect = true }
        });
        var folder = Path.Combine(_h.Services.PecFolder!, Infrastructure.Logging.LogFiles.FolderOf(6));
        Directory.CreateDirectory(folder);
        var json = new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerOptions.Web);
        var curve = System.Text.Json.JsonSerializer.Deserialize<Core.Pec.PecModel>(PecReviewTests.Curve("kept"), json)!
            with { Lineage = "run:kept" };
        File.WriteAllText(Path.Combine(folder, "kept.json"), System.Text.Json.JsonSerializer.Serialize(curve, json));

        _slots[6].Connect(1);

        SessionHarness.Until(
            () => _h.Monitor.Entries.Any(e => e.Message.StartsWith("PEC: starting PEC playback on connecting")),
            "playback to be refused", 15);
        _h.Monitor.Entries.Single(e => e.Message.StartsWith("PEC: starting PEC playback on connecting"))
            .Message.ShouldContain("PPEC training");
        _slots[6].Pec.IsPlaying.ShouldBeFalse();
        _h.Monitor.Entries.ShouldNotContain(e => e.Message.StartsWith("PEC playback started"));
    }

    // The driver's own API, which a program reaches through the mount API, is held to the same rule as the hand control.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_program_does_not_switch_the_mounts_own_on_or_train_it_under_a_playing_curve(bool training)
    {
        Connected();
        var pec = _slots[6].Pec;
        pec.Select(pec.Import(PecReviewTests.Curve("mine"), "mine.json"));
        SessionHarness.Until(() => pec.Read().Available, "the engine to see the mount", 15);
        pec.SetPlayback(true, true);
        var api = (Api.Contracts.ISkyWatcherApi)_slots[6].Mount.Driver.Extension!;

        Should.Throw<InvalidOperationException>(() =>
        {
            if (training) api.SetPPecTraining(true);
            else api.SetPPec(true);
        }).Message.ShouldContain("PEC");

        Sent().ShouldBeEmpty();
        pec.IsPlaying.ShouldBeTrue();
        // Off is always allowed.
        api.SetPPec(false);
        api.SetPPecTraining(false);
        Sent().ShouldBe(["3", "1"]);
    }

    // The :W commands sent to the RA axis for PPEC: 0 and 1 train and stop, 2 and 3 switch on and off.
    private List<string> Sent()
    {
        lock (_mount.Received)
            return [.. _mount.Received.Where(c => Regex.IsMatch(c, "^:W10[0-3]0000")).Select(c => c.Substring(4, 1))];
    }

    private bool Saved() => _h.Settings.GetSlot(6).DriverSettings["pPec"]?.GetValue<bool>() == true;

    [Fact]
    public void It_is_switched_on_and_off_and_the_choice_is_kept()
    {
        var panel = Connected();
        panel.Read().PPec.ShouldBe(new PPecState(false, false));

        panel.SetPPec(true);

        (panel.Read().PPec!.On, Saved()).ShouldBe((true, true));
        panel.SetPPec(false);
        (panel.Read().PPec!.On, Saved()).ShouldBe((false, false));
        Sent().ShouldBe(["2", "3"]);
    }

    [Fact]
    public void Training_needs_tracking_to_be_on()
    {
        var panel = Connected();

        Should.Throw<InvalidOperationException>(() => panel.SetPPecTraining(true))
            .Message.ShouldBe("Tracking must be on first");

        Sent().ShouldBeEmpty();
    }

    [Fact]
    public void Training_is_started_and_can_be_stopped()
    {
        var panel = Connected();
        panel.SetTracking(true);
        _mount.Axis1.Capabilities = Training;

        panel.SetPPecTraining(true);

        panel.Read().PPec!.Training.ShouldBeTrue();
        _slots[6].Mount.PPec!.Look();
        panel.Read().PPec!.Training.ShouldBeTrue();
        panel.SetPPecTraining(false);
        panel.Read().PPec!.Training.ShouldBeFalse();
        Sent().ShouldBe(["0", "1"]);
    }

    // As GSServer, which switches the correction off and on again so that the new training is taken up.
    [Fact]
    public void When_the_mount_finishes_training_PPEC_is_restarted_if_it_was_on()
    {
        var panel = Connected();
        panel.SetTracking(true);
        panel.SetPPec(true);
        _mount.Axis1.Capabilities = Training;
        panel.SetPPecTraining(true);

        _mount.Axis1.Capabilities = Off;

        SessionHarness.Until(() => Sent().Count == 4, "PPEC to be restarted");
        Sent().ShouldBe(["2", "0", "3", "2"]);
        panel.Read().PPec.ShouldBe(new PPecState(true, false));
    }

    [Fact]
    public void Training_already_under_way_is_seen_on_connecting()
    {
        var panel = Connected(Training);

        panel.Read().PPec.ShouldBe(new PPecState(false, true));
    }

    [Theory]
    [InlineData("0C6000")]
    [InlineData("000000")]
    public void A_mount_without_it_offers_nothing(string capabilities)
    {
        var panel = Connected(capabilities);

        panel.Read().PPec.ShouldBeNull();
        Should.Throw<NotSupportedException>(() => panel.SetPPec(true));
    }

    // The hand control has the switch, so the driver's dialog does not; saving the setup page keeps the choice.
    [Fact]
    public void The_driver_s_settings_leave_it_to_the_hand_control()
    {
        var panel = Connected();
        panel.SetPPec(true);
        var view = new SlotSetupViewModel(
            new SlotSetup(_slots, _h.Settings, [.. _h.Services.Drivers, new FakeSkyWatcherFactory(_mount)]), 6);

        view.DriverFields.Select(field => field.Key).ShouldNotContain("pPec");
        view.DriverFields.Select(field => field.Key).ShouldContain("alternatePPec");
        view.Save().ShouldBeTrue(view.ErrorMessage);

        Saved().ShouldBeTrue();
    }

    private async Task<string> HandCard(int slot)
    {
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(
            port, new SlotDirectory(_slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock),
            setup: new SlotSetup(_slots, _h.Settings, _h.Services.Drivers));
        using var client = new HttpClient { BaseAddress = host.Address };
        var page = WebUtility.HtmlDecode(await client.GetStringAsync($"/mount/{slot}"));
        return Regex.Match(page, "<section class=\"move\".*?</section>", RegexOptions.Singleline).Value;
    }

    private static string Button(string card, string name) =>
        Regex.Match(card, $"<button[^>]*class=\"{name}[^\"]*\"[^>]*>").Value;

    [Fact]
    public async Task The_hand_control_has_its_buttons_at_the_foot()
    {
        Connected();

        var card = await HandCard(6);

        var guide = card.IndexOf("class=\"pad guide\"", StringComparison.Ordinal);
        card.IndexOf(">PPEC</h3>", StringComparison.Ordinal).ShouldBeGreaterThan(guide);
        Button(card, "ppec-on").ShouldNotBeEmpty();
        Button(card, "ppec-on").ShouldNotContain("disabled");
        // Not tracking yet.
        Button(card, "ppec-training").ShouldContain("disabled");
        Button(card, "ppec-training").ShouldContain("Tracking must be on first");
    }

    private static string Text(string card, string name) =>
        Regex.Match(card, $"<button[^>]*class=\"{name}[^\"]*\"[^>]*>(.*?)</button>", RegexOptions.Singleline).Groups[1].Value;

    // Short words, the tick saying what is on; no second line of words.
    [Theory]
    [InlineData(Off, "On/Off", "Training")]
    [InlineData("2E6000", "\u2713 On/Off", "Training")]
    [InlineData(Training, "On/Off", "\u2713 Training")]
    public async Task The_buttons_are_short_and_a_tick_says_what_is_on(string capabilities, string on, string training)
    {
        Connected(capabilities);

        var card = await HandCard(6);

        Text(card, "ppec-on").ShouldBe(on);
        Text(card, "ppec-training").ShouldBe(training);
        card.ShouldNotContain("ppec-state");
    }

    [Fact]
    public async Task On_a_mount_without_it_the_buttons_cannot_be_pressed()
    {
        Connected("000000");

        var card = await HandCard(6);

        foreach (var name in new[] { "ppec-on", "ppec-training" })
        {
            Button(card, name).ShouldContain("disabled");
            Button(card, name).ShouldContain("Needs a connected mount that has PPEC");
        }
    }
}
