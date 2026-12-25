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
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Pec;
using GS.Mounts.Drivers.Tests.SkyWatcher;
using GS.Mounts.Infrastructure.Logging;
using GS.Mounts.Localization;
using GS.Mounts.LocalServer.Sessions;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.Pages;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.JSInterop;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>
/// A curve that is out of step with the worm is told why, as far as the server knows: the words on the PEC tab once
/// gave "the mount was not parked when it connected" for every reason there is (the reviews of 2026-12-25, Medium 3,
/// "to know"). The reason is saved with the slot's settings, so it is still given at every later connection: it was
/// once kept for the connection it happened in only.
/// </summary>
public sealed class PecOutOfStepWordsTests : IDisposable
{
    private const int SkyWatcher = 6;
    private const string Old = "run:old";
    // Some 20 degrees of the fake mount's axis: far beyond what a read may be out by.
    private const long Far = 500_000;

    private const string NotParked = "The mount was not parked when it connected.";
    private const string Jumped = "The mount's step count jumped during this connection, as when its controller " +
                                  "starts again or it is slewed fast from its own hand control.";
    private const string ReSynced = "A ReSync has set the mount's step count afresh during this connection.";
    private const string AutoHomed =
        "An Auto Home has set the mount's step count from the home sensor during this connection.";
    private const string Imported = "The curve was imported, so where it starts on this worm is not known.";
    private const string NotKnown = "The mount's step count has started afresh since the curve was made.";
    private const string NotParkedEarlier = "The mount was not parked when an earlier connection was made.";
    private const string JumpedEarlier = "The mount's step count jumped during an earlier connection, as when its " +
                                         "controller starts again or it is slewed fast from its own hand control.";
    private const string ReSyncedEarlier = "A ReSync set the mount's step count afresh during an earlier connection.";
    private const string AutoHomedEarlier =
        "An Auto Home set the mount's step count from the home sensor during an earlier connection.";
    private const string ToDo = " This curve is probably out of step with the worm. Capture a new one (Tonight's PEC " +
                                "is quickest), or play it anyway if you know it is still in step.";

    private readonly FakeSkyWatcher _fake = new();
    private readonly SessionHarness _h;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerOptions.Web);

    public PecOutOfStepWordsTests() => _h = new SessionHarness(new FakeSkyWatcherFactory(_fake));

    public void Dispose() => _h.Dispose();

    private PecSettings Pec(int slot) => _h.Settings.GetSlot(slot).Pec;

    // Looks now and then: the engine's own timer shares the lock that reading its state takes.
    private static void Wait(Func<bool> condition, string what, int seconds = 30)
    {
        var end = DateTime.UtcNow.AddSeconds(seconds);
        while (!condition())
        {
            if (DateTime.UtcNow > end) throw new TimeoutException($"Waited for {what}");
            Thread.Sleep(100);
        }
    }

    // A slot with a curve made in an earlier run chosen; its step count counts from that run, or from another.
    private void Kept(int slot, string driver, bool atPark, string lineage = Old, bool pecTab = true)
    {
        _h.Settings.Save(SessionHarness.Simulated(slot) with
        {
            DriverId = driver, ShowPecTab = pecTab,
            Park = new ParkSettings { AtPark = atPark },
            Pec = new PecSettings { Model = "kept", Lineage = lineage, StepOffset = 1234 }
        });
        var folder = Path.Combine(_h.Services.PecFolder!, LogFiles.FolderOf(slot));
        Directory.CreateDirectory(folder);
        var curve = JsonSerializer.Deserialize<PecModel>(PecReviewTests.Curve("kept"), Json)! with { Lineage = Old };
        File.WriteAllText(Path.Combine(folder, "kept.json"), JsonSerializer.Serialize(curve, Json));
    }

    // Connected, and seen by the engine.
    private PecEngine Connected(int slot, bool atPark)
    {
        var session = _h.Slots[slot];
        session.Connect(1);
        session.ConnectedAtPark.ShouldBe(atPark);
        var pec = session.Pec;
        Wait(() => pec.Read().Available, "the engine to see the mount");
        return pec;
    }

    // The Simulator, which never connects parked, with the curve in step all the same: its step count is made to count
    // from the curve's run, as if the curve had been made during this connection. What is done to the count after that
    // is then the only reason there is, though the mount was not parked when it connected.
    private PecEngine SimulatorInStep(out MountSession session)
    {
        Kept(1, "Simulator", atPark: false);
        var pec = Connected(1, atPark: false);
        session = _h.Slots[1];
        _h.Settings.UpdateSlot(1, s => s with { Pec = s.Pec with { Lineage = Old } });
        pec.Read().OutOfSync.ShouldBeFalse();
        return pec;
    }

    // The mount is disconnected and connected again, parked or not as the slot is made to say (the Simulator never
    // connects parked, whatever it says), and the engine has seen it go and come back: what it says is of the new
    // connection.
    private void ConnectedAgain(int slot, PecEngine pec, bool atPark)
    {
        var session = _h.Slots[slot];
        session.Disconnect(1);
        Wait(() => !pec.Read().Available, "the engine to see the mount go");
        _h.Settings.UpdateSlot(slot, s => s with { Park = s.Park with { AtPark = atPark } });
        session.Connect(1);
        session.ConnectedAtPark.ShouldBe(atPark);
        Wait(() => pec.Read().Available, "the engine to see the mount again");
    }

    // What the settings file itself says ended a slot's step counts, oldest first.
    private (string Lineage, string Why)[] SavedEndings(int slot) =>
        [.. JsonDocument.Parse(File.ReadAllText(_h.SettingsFile)).RootElement.GetProperty("slots").EnumerateArray()
            .Single(s => s.GetProperty("slot").GetInt32() == slot).GetProperty("pec").GetProperty("lineagesEnded")
            .EnumerateArray()
            .Select(e => (e.GetProperty("lineage").GetString()!, e.GetProperty("why").GetString()!))];

    // The reason as the PEC tab is given it, which the Actions card and the phone's page must be given too.
    private static PecOutOfStep Why(PecEngine pec)
    {
        var why = pec.Read().OutOfSyncWhy;
        var status = pec.Status();
        status.OutOfSync.ShouldBe(why != PecOutOfStep.None);
        status.OutOfSyncWhy.ShouldBe(why);
        return why;
    }

    private int Said(string start) =>
        _h.Monitor.Entries.Count(e => e.Message.StartsWith(start, StringComparison.Ordinal));

    // What the PEC tab says of a curve out of step, under its name; null when it says nothing.
    private async Task<string?> TabSays(int slot)
    {
        var panel = new SlotDirectory(_h.Slots, _h.Settings).Panel(slot);
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddLocalization();
        services.AddSingleton<IJSRuntime>(new NoScript());
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, NullLoggerFactory.Instance);
        var page = WebUtility.HtmlDecode(await renderer.Dispatcher.InvokeAsync(async () =>
            (await renderer.RenderComponentAsync<PecCard>(ParameterView.FromDictionary(new Dictionary<string, object?>
            {
                ["Slot"] = slot, ["Panel"] = panel, ["State"] = panel.Read()
            }))).ToHtmlString()));
        var said = Regex.Match(page, "<p class=\"pec-sync\" role=\"alert\">(.*?)</p>", RegexOptions.Singleline);
        return said.Success ? said.Groups[1].Value : null;
    }

    private sealed class NoScript : IJSRuntime
    {
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) => default;

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken,
            object?[]? args) => default;
    }

    [Fact]
    public async Task A_curve_out_of_step_because_the_mount_connected_unparked_is_told_so()
    {
        Kept(SkyWatcher, "SkyWatcher", atPark: false);
        var pec = Connected(SkyWatcher, atPark: false);

        pec.Read().OutOfSync.ShouldBeTrue();
        Why(pec).ShouldBe(PecOutOfStep.NotParked);
        (await TabSays(SkyWatcher)).ShouldBe(NotParked + ToDo);
        Should.Throw<PecOutOfSyncException>(() => pec.SetPlayback(true)).Message
            .ShouldContain("the mount was not parked when it connected");

        // A jump after that is not why: the curve was out of step before it. The session says so once it has saved
        // the lineage the jump began, and has by then noted which lineage the jump ended: not the curve's.
        var unparked = Pec(SkyWatcher).Lineage;
        _fake.Axis1.Position += Far;
        Wait(() => Said("PEC: the mount's position jumped") > 0, "the session to tell of the jump");
        Pec(SkyWatcher).Lineage.ShouldNotBe(unparked);
        Why(pec).ShouldBe(PecOutOfStep.NotParked);
        (await TabSays(SkyWatcher)).ShouldBe(NotParked + ToDo);
    }

    [Fact]
    public async Task A_curve_out_of_step_because_the_step_count_jumped_is_not_told_that_the_mount_was_not_parked()
    {
        Kept(SkyWatcher, "SkyWatcher", atPark: true);
        var pec = Connected(SkyWatcher, atPark: true);
        // Parked since the run the curve was made in: in step, and nothing is said.
        pec.Read().OutOfSync.ShouldBeFalse();
        (await TabSays(SkyWatcher)).ShouldBeNull();

        // The controller's counter of axis 1 is somewhere else, and nothing was written through the server.
        _fake.Axis1.Position += Far;

        Wait(() => pec.Read().OutOfSync, "the curve to be out of step");
        Why(pec).ShouldBe(PecOutOfStep.Jumped);
        (await TabSays(SkyWatcher)).ShouldBe(Jumped + ToDo);
        var refused = Should.Throw<PecOutOfSyncException>(() => pec.SetPlayback(true)).Message;
        refused.ShouldContain("the mount's step count jumped during this connection");
        refused.ShouldNotContain("not parked");
    }

    [Fact]
    public async Task A_curve_out_of_step_because_of_a_ReSync_is_told_so()
    {
        var pec = SimulatorInStep(out var session);

        session.Command(layer => layer.ReSyncToHome());

        Wait(() => pec.Read().OutOfSync, "the curve to be out of step");
        Why(pec).ShouldBe(PecOutOfStep.ReSync);
        (await TabSays(1)).ShouldBe(ReSynced + ToDo);
        var refused = Should.Throw<PecOutOfSyncException>(() => pec.SetPlayback(true)).Message;
        refused.ShouldContain("a ReSync has set the step count afresh during this connection");
        refused.ShouldNotContain("not parked");
    }

    [Fact]
    public async Task A_curve_out_of_step_because_of_an_auto_home_is_told_so()
    {
        var pec = SimulatorInStep(out var session);
        var mount = session.Mount;

        session.Command(layer => { _ = layer.AutoHome(); });
        Wait(() => mount.Layer.AutoHomeOutcome is { End: AutoHomeEnd.Succeeded }, "the auto home to succeed", 60);

        Wait(() => pec.Read().OutOfSync, "the curve to be out of step");
        Why(pec).ShouldBe(PecOutOfStep.AutoHome);
        (await TabSays(1)).ShouldBe(AutoHomed + ToDo);
        var refused = Should.Throw<PecOutOfSyncException>(() => pec.SetPlayback(true)).Message;
        refused.ShouldContain("an auto home has set the step count from the home sensor during this connection");
        refused.ShouldNotContain("not parked");
    }

    [Fact]
    public async Task An_imported_curve_is_told_that_it_was_imported_and_not_that_the_mount_was_not_parked()
    {
        Kept(SkyWatcher, "SkyWatcher", atPark: true);
        var pec = Connected(SkyWatcher, atPark: true);

        pec.Select(pec.Import(PecReviewTests.Curve("carried"), "carried.json"));

        pec.Read().OutOfSync.ShouldBeTrue();
        Why(pec).ShouldBe(PecOutOfStep.Imported);
        (await TabSays(SkyWatcher)).ShouldBe(Imported + ToDo);
        var refused = Should.Throw<PecOutOfSyncException>(() => pec.SetPlayback(true)).Message;
        refused.ShouldContain("the curve was imported");
        refused.ShouldNotContain("not parked");
    }

    // The step count started afresh in some earlier connection, under a version that kept nothing of why, and the
    // mount has been parked since: no reason is claimed.
    [Fact]
    public async Task A_curve_whose_step_count_ended_before_a_parked_connection_is_told_only_what_is_known()
    {
        Kept(SkyWatcher, "SkyWatcher", atPark: true, lineage: "run:later");
        var pec = Connected(SkyWatcher, atPark: true);

        Pec(SkyWatcher).Lineage.ShouldBe("run:later");
        pec.Read().OutOfSync.ShouldBeTrue();
        Why(pec).ShouldBe(PecOutOfStep.NotKnown);
        (await TabSays(SkyWatcher)).ShouldBe(NotKnown + ToDo);
        var refused = Should.Throw<PecOutOfSyncException>(() => pec.SetPlayback(true)).Message;
        refused.ShouldContain("the step count has started afresh since the curve was made");
        refused.ShouldNotContain("not parked");
    }

    // The Simulator's controller loses its power on a connection that was not parked, with a curve that was in step:
    // the jump is the reason, and not how the mount connected.
    [Fact]
    public async Task A_curve_in_step_on_an_unparked_connection_is_told_of_the_jump_that_put_it_out()
    {
        var pec = SimulatorInStep(out _);

        _h.Simulator.Controller(1).LosePower();

        Wait(() => pec.Read().OutOfSync, "the curve to be out of step");
        Why(pec).ShouldBe(PecOutOfStep.Jumped);
        (await TabSays(1)).ShouldBe(Jumped + ToDo);
    }

    // The session keeps the reason, as it keeps the lineage: there may be no engine when the count jumps.
    [Fact]
    public void A_jump_made_with_the_PEC_tab_off_is_the_reason_given_once_the_tab_is_on()
    {
        Kept(SkyWatcher, "SkyWatcher", atPark: true, pecTab: false);
        var session = _h.Slots[SkyWatcher];
        session.Connect(1);
        session.ConnectedAtPark.ShouldBeTrue();

        _fake.Axis1.Position += Far;
        Wait(() => Pec(SkyWatcher).Lineage != Old, "a new lineage");

        _h.Settings.UpdateSlot(SkyWatcher, s => s with { ShowPecTab = true });
        session.ApplySettings();
        var pec = session.Pec;
        Wait(() => pec.Read().Available, "the engine to see the mount");
        Why(pec).ShouldBe(PecOutOfStep.Jumped);
    }

    // ---- At a later connection --------------------------------------------------------------------------

    // What ended a step count is saved with the slot's settings as the new one is, so it is still the reason given
    // when the mount connects again, parked: "during an earlier connection" by then.
    [Fact]
    public async Task At_the_next_parked_connection_after_a_jump_the_jump_is_still_the_reason_given()
    {
        Kept(SkyWatcher, "SkyWatcher", atPark: true);
        var pec = Connected(SkyWatcher, atPark: true);
        _fake.Axis1.Position += Far;
        Wait(() => pec.Read().OutOfSync, "the curve to be out of step");
        Why(pec).ShouldBe(PecOutOfStep.Jumped);
        var renewed = Pec(SkyWatcher).Lineage;
        // In the file itself, where a server that starts again finds it.
        SavedEndings(SkyWatcher).ShouldBe([(Old, "jumped")]);

        ConnectedAgain(SkyWatcher, pec, atPark: true);

        Pec(SkyWatcher).Lineage.ShouldBe(renewed);
        Why(pec).ShouldBe(PecOutOfStep.JumpedEarlier);
        (await TabSays(SkyWatcher)).ShouldBe(JumpedEarlier + ToDo);
        var refused = Should.Throw<PecOutOfSyncException>(() => pec.SetPlayback(true)).Message;
        refused.ShouldContain("the mount's step count jumped during an earlier connection");
        refused.ShouldNotContain("not parked");
    }

    // A connection made with the mount not parked is itself what ends a step count, and is noted as the others are:
    // the curves of that count are told so for good, and not only until the mount next connects parked.
    [Fact]
    public async Task A_curve_put_out_of_step_by_an_unparked_connection_is_still_told_so_at_a_later_parked_one()
    {
        Kept(SkyWatcher, "SkyWatcher", atPark: false);
        var pec = Connected(SkyWatcher, atPark: false);
        Why(pec).ShouldBe(PecOutOfStep.NotParked);
        SavedEndings(SkyWatcher).ShouldBe([(Old, "notParked")]);
        var renewed = Pec(SkyWatcher).Lineage;

        ConnectedAgain(SkyWatcher, pec, atPark: true);

        Pec(SkyWatcher).Lineage.ShouldBe(renewed);
        Why(pec).ShouldBe(PecOutOfStep.NotParkedEarlier);
        (await TabSays(SkyWatcher)).ShouldBe(NotParkedEarlier + ToDo);
        Should.Throw<PecOutOfSyncException>(() => pec.SetPlayback(true)).Message
            .ShouldContain("the mount was not parked when an earlier connection was made");
    }

    // The reason given is what ended the curve's own step count, whatever has ended others since: here a later
    // connection that was not parked, which ended the count the ReSync began and not the curve's.
    [Fact]
    public async Task A_ReSync_of_an_earlier_connection_is_the_reason_given_though_this_one_was_not_parked()
    {
        var pec = SimulatorInStep(out var session);
        session.Command(layer => layer.ReSyncToHome());
        Wait(() => pec.Read().OutOfSync, "the curve to be out of step");
        Why(pec).ShouldBe(PecOutOfStep.ReSync);
        var reSynced = Pec(1).Lineage;

        ConnectedAgain(1, pec, atPark: false);

        Pec(1).Lineage.ShouldNotBe(reSynced);
        Why(pec).ShouldBe(PecOutOfStep.ReSyncEarlier);
        (await TabSays(1)).ShouldBe(ReSyncedEarlier + ToDo);
        var refused = Should.Throw<PecOutOfSyncException>(() => pec.SetPlayback(true)).Message;
        refused.ShouldContain("a ReSync set the step count afresh during an earlier connection");
        refused.ShouldNotContain("not parked");
        // Both are kept, each against the count it ended, the older first.
        SavedEndings(1).TakeLast(2).ShouldBe([(Old, "reSync"), (reSynced, "notParked")]);
    }

    [Fact]
    public async Task An_auto_home_of_an_earlier_connection_is_the_reason_given_at_a_later_one()
    {
        var pec = SimulatorInStep(out var session);
        var mount = session.Mount;
        session.Command(layer => { _ = layer.AutoHome(); });
        Wait(() => mount.Layer.AutoHomeOutcome is { End: AutoHomeEnd.Succeeded }, "the auto home to succeed", 60);
        Wait(() => pec.Read().OutOfSync, "the curve to be out of step");
        Why(pec).ShouldBe(PecOutOfStep.AutoHome);

        ConnectedAgain(1, pec, atPark: false);

        Why(pec).ShouldBe(PecOutOfStep.AutoHomeEarlier);
        (await TabSays(1)).ShouldBe(AutoHomedEarlier + ToDo);
        var refused = Should.Throw<PecOutOfSyncException>(() => pec.SetPlayback(true)).Message;
        refused.ShouldContain("an auto home set the step count from the home sensor during an earlier connection");
        refused.ShouldNotContain("not parked");
    }

    // ---- The words --------------------------------------------------------------------------------------

    private static readonly PecOutOfStep[] Reasons =
        [.. Enum.GetValues<PecOutOfStep>().Where(why => why != PecOutOfStep.None)];

    [Fact]
    public async Task Each_reason_has_its_own_words_on_the_tab_and_in_both_questions()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddLocalization();
        await using var provider = services.BuildServiceProvider();
        var text = provider.GetRequiredService<IStringLocalizer<Strings>>();
        var whys = new Dictionary<PecOutOfStep, string>
        {
            [PecOutOfStep.NotParked] = NotParked, [PecOutOfStep.Jumped] = Jumped, [PecOutOfStep.ReSync] = ReSynced,
            [PecOutOfStep.AutoHome] = AutoHomed, [PecOutOfStep.Imported] = Imported, [PecOutOfStep.NotKnown] = NotKnown,
            [PecOutOfStep.NotParkedEarlier] = NotParkedEarlier, [PecOutOfStep.JumpedEarlier] = JumpedEarlier,
            [PecOutOfStep.ReSyncEarlier] = ReSyncedEarlier, [PecOutOfStep.AutoHomeEarlier] = AutoHomedEarlier
        };
        whys.Keys.ShouldBe(Reasons, ignoreOrder: true);

        foreach (var (why, words) in whys)
        {
            PecOutOfStepText.Note(text, why).ShouldBe(words + ToDo);
            PecOutOfStepText.ShortQuestion(text, why).ShouldBe(
                words + " The PEC curve is probably out of step and should be captured again. Use it anyway?");
            // An imported curve is to be resynced first, not captured again: it was never in step here.
            PecOutOfStepText.Question(text, why, "Tonight 3").ShouldBe(why == PecOutOfStep.Imported
                ? "Tonight 3 was imported, so where it starts on this worm is not known. Resync it first, or use it " +
                  "anyway?"
                : words + " Tonight 3 is probably out of step with the worm and should be captured again. Use it " +
                  "anyway?");
        }
        // Out of step with no reason given, as another kind of panel might say: no reason is made up.
        PecOutOfStepText.Note(text, PecOutOfStep.None).ShouldBe(NotKnown + ToDo);
    }

    [Theory]
    [InlineData("")]
    [InlineData(".de-DE")]
    [InlineData(".fr-FR")]
    [InlineData(".it-IT")]
    [InlineData(".zh-CN")]
    public void Each_reason_has_its_words_in_every_language_and_each_sentence_a_place_for_them(string language)
    {
        var words = XDocument.Load(Source("GS.Mounts.Localization", $"Strings{language}.resx")).Root!.Elements("data")
            .ToDictionary(d => d.Attribute("name")!.Value, d => d.Element("value")!.Value);

        foreach (var why in Reasons)
        {
            // A whole sentence, put before another: it ends as one, and has no place of its own to fill.
            words.ShouldContainKey("PecWhy" + why);
            var reason = words["PecWhy" + why];
            reason.ShouldMatch(@"[.。]$", why.ToString());
            reason.ShouldNotContain("{");
        }
        words["PecWhyNotParked"].ShouldNotBe(words["PecWhyNotKnown"]);
        // No two reasons are told in the same words: "this connection" and "an earlier one" are told apart.
        Reasons.Select(why => words["PecWhy" + why]).Distinct().Count().ShouldBe(Reasons.Length);
        words["PecOutOfSync"].ShouldStartWith("{0}");
        words["PecOutOfSyncShort"].ShouldStartWith("{0}");
        words["PecOutOfSyncQuestion"].ShouldStartWith("{1}");
        words["PecOutOfSyncQuestion"].ShouldContain("{0}");
    }

    // What is said of when a curve goes out of step, under every curve, in the tour and in the help, once named the
    // mount starting unparked and nothing else. A ReSync is spelt the same in every language, so it is what is looked
    // for: the note and the tour's words name it or a count "set afresh", and the help names it where playback asks
    // and where resyncing is explained.
    [Theory]
    [InlineData("", "En")]
    [InlineData(".de-DE", "De")]
    [InlineData(".fr-FR", "Fr")]
    [InlineData(".it-IT", "It")]
    [InlineData(".zh-CN", "Zh")]
    public void What_is_said_of_a_curve_going_out_of_step_names_more_than_an_unparked_start(
        string language, string help)
    {
        var words = XDocument.Load(Source("GS.Mounts.Localization", $"Strings{language}.resx")).Root!.Elements("data")
            .ToDictionary(d => d.Attribute("name")!.Value, d => d.Element("value")!.Value);
        words["PecResyncNote"].ShouldContain("ReSync");
        words["TourPecResyncBody"].ShouldNotBe(words["PecResyncNote"]);
        // The causes are listed after a colon, in each language's own.
        words["TourPecResyncBody"].ShouldMatch("^[^.。]*[:：]");

        var page = File.ReadAllText(Source("GS.Mounts.WebUI", "Help", $"Help{help}.razor"));
        var pec = page[page.IndexOf("<section id=\"pec\">", StringComparison.Ordinal)..];
        pec = pec[..pec.IndexOf("</section>", StringComparison.Ordinal)];
        var resyncing = pec.IndexOf("id=\"pec-resync\"", StringComparison.Ordinal);
        resyncing.ShouldBeGreaterThan(0);
        pec[..resyncing].ShouldContain("ReSync");
        pec[resyncing..].ShouldContain("ReSync");
    }

    [Theory]
    [InlineData("PecCard.razor", "PecOutOfStepText.Note(Text, pec.OutOfSyncWhy)")]
    [InlineData("PecCard.razor", "PecOutOfStepText.Question(Text, pec.OutOfSyncWhy, model.Name)")]
    [InlineData("ActionsCard.razor", "PecOutOfStepText.ShortQuestion(Text, View.Pec.OutOfSyncWhy)")]
    [InlineData("HcActions.razor", "PecOutOfStepText.ShortQuestion(Text, pec.OutOfSyncWhy)")]
    public void Every_page_that_says_a_curve_is_out_of_step_gives_the_reason_it_was_given(string page, string words)
    {
        var source = File.ReadAllText(Source("GS.Mounts.WebUI", "Pages", page));

        source.ShouldContain(words);
        // The sentences are put together in one place, with their reason: none is asked for without one.
        source.ShouldNotContain("\"PecOutOfSync");
    }

    private static string Source(params string[] path)
    {
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "GS.Mounts.sln"))) root = Path.GetDirectoryName(root)!;
        return Path.Combine([root, "src", .. path]);
    }
}
