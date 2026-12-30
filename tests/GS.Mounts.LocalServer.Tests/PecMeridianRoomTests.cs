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
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Pointing;
using GS.Mounts.LocalServer.Sessions;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.Pages;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>
/// What the PEC card says before a capture or a resync that the meridian limit would cut short, and the slew to the
/// normal side it offers first (docs/specs/goto-side.md).
/// </summary>
public sealed class PecMeridianRoomTests : PecEngineTestBase
{
    private const string Offer = "Counterweight down first";

    // A worm of eight minutes, on a quick Simulator, with twenty degrees west of the meridian allowed.
    private IMountPanel Tracking(out MountSession session, double wormSeconds = 480, bool limitsOn = true)
    {
        _h.Settings.UpdateSlot(1, s => s with
        {
            DriverSettings = new JsonObject { ["maximumRate"] = 20, ["acceleration"] = 20 },
            Pec = s.Pec with { WormPeriodSeconds = wormSeconds, CaptureCycles = 3 },
            LimitActions = s.LimitActions with { On = limitsOn }
        });
        ConnectAndTrack(out session);
        var panel = new SlotDirectory(_h.Slots, _h.Settings).Panel(1);
        panel.Connect();
        Wait(() => panel.Read().Snapshot is { Tracking: true, Slew: SlewState.None }, "the mount to be seen to track");
        return panel;
    }

    // Counterweight up, half an hour past the meridian: some fifty minutes short of the limit.
    private static void StandCounterweightUp(IMountPanel panel, MountSession session)
    {
        var geometry = new AxisGeometry(session.Mount.Layer.Options.Geometry);
        var up = geometry.Alternate(geometry.PrimaryFromHourAngle(0.5, 40));
        session.Command(layer => layer.ReSyncToPark(up));
        Wait(() => panel.Read() is
            {
                Meridian: { CounterweightUp: true, SecondsLeft: > 1800 and < 3600 }, Snapshot.Slew: SlewState.None
            },
            "the mount to be seen counterweight up");
    }

    // The mount as it is, but this long before its limit.
    private static MountPanelState With(IMountPanel panel, double secondsLeft)
    {
        var state = panel.Read();
        return state with { Meridian = state.Meridian! with { SecondsLeft = secondsLeft } };
    }

    private sealed class NoScript : IJSRuntime
    {
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) => default;

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken,
            object?[]? args) => default;
    }

    private static ServiceProvider Provider() => new ServiceCollection().AddLogging().AddLocalization()
        .AddSingleton<IJSRuntime>(new NoScript()).BuildServiceProvider();

    private static async Task<TestRenderer> Card(IServiceProvider services, IMountPanel panel, MountPanelState state)
    {
        var page = new TestRenderer(services);
        await Draw(page, panel, state);
        return page;
    }

    private static async Task Draw(TestRenderer page, IMountPanel panel, MountPanelState state)
    {
        await page.Show(builder =>
        {
            builder.OpenComponent<PecCard>(0);
            builder.AddAttribute(1, "Slot", 1);
            builder.AddAttribute(2, "Panel", panel);
            builder.AddAttribute(3, "State", state);
            builder.CloseComponent();
        });
        page.Failures.ShouldBeEmpty();
    }

    private static async Task Press(TestRenderer page, string words)
    {
        await page.Fire((await page.Read()).Elements.First(e => e.Name == "button" && e.Inner.Trim() == words));
        page.Failures.ShouldBeEmpty();
    }

    // Presses a start button, reads the question it asks, and answers no.
    private static async Task<string> Asked(TestRenderer page, string start)
    {
        await Press(page, start);
        var asked = (await page.Read()).Elements.Single(e => e["role"] == "alertdialog").Inner;
        await Press(page, "Cancel");
        return asked;
    }

    [Fact]
    public async Task A_capture_longer_than_the_time_to_the_meridian_limit_says_so_in_its_question()
    {
        var panel = Tracking(out _);
        await using var services = Provider();
        // Three turns and a minute are 25 minutes; the one turn of tonight's capture and a minute are nine.
        using var page = await Card(services, panel, With(panel, 1230));

        (await Asked(page, "Start capture")).ShouldContain(
            "The mount reaches the meridian limit in 20 min, and this takes 25 min.");
        (await Asked(page, "Capture 1 turn and play")).ShouldNotContain("meridian");
    }

    [Fact]
    public async Task With_the_counterweight_up_the_card_offers_to_slew_to_the_normal_side_first()
    {
        var panel = Tracking(out var session, wormSeconds: 1800);
        StandCounterweightUp(panel, session);
        var from = panel.Read().Snapshot!.RaDec;
        await using var services = Provider();
        using var page = await Card(services, panel, With(panel, 7200));

        // Asked with time enough, the question does not change under the pointer as the time runs short.
        await Press(page, "Start capture");
        await Draw(page, panel, panel.Read());
        (await page.Read()).Elements.Single(e => e["role"] == "alertdialog").Inner.ShouldNotContain(Offer);
        await Press(page, "Cancel");
        (await Asked(page, "Start capture")).ShouldContain($"“{Offer}” swings the telescope across");
        session.Mount.Layer.Slewing.ShouldBeFalse("nothing moves until it is chosen");
        await Press(page, "Start capture");
        await Press(page, Offer);

        (await page.Read()).Elements.ShouldNotContain(e => e["role"] == "alertdialog");
        Wait(() => panel.Read() is { Meridian.CounterweightUp: false, Snapshot.Slew: SlewState.None },
            "the mount to turn over", 90);
        var at = panel.Read().Snapshot!.RaDec;
        at.RightAscensionHours.ShouldBe(from.RightAscensionHours, 0.01);
        at.DeclinationDegrees.ShouldBe(from.DeclinationDegrees, 0.1);
        panel.ReadPec().Capture.Stage.ShouldBe(PecCaptureStage.Idle, "the capture is not started by it");
        _h.Monitor.Records.Where(r => r.Method == "GotoSideDecision").ShouldHaveSingleItem()
            .Message.ShouldContain("|Caller|Pec|Asked||Kind|GoTo|");
    }

    [Fact]
    public async Task A_resync_is_judged_by_its_own_turns()
    {
        var panel = Tracking(out _);
        panel.SelectPecModel(panel.ImportPecModel(PecReviewTests.Curve("first"), "first.json"));
        await using var services = Provider();
        // Half a turn and a minute are five minutes, and one turn and a minute nine.
        using var page = await Card(services, panel, With(panel, 400));

        (await Asked(page, "Resync curve")).ShouldNotContain("meridian");
        var turns = (await page.Read()).Elements.Single(e => e.Name == "select" && e.Inner.Contains("value=\"0.5\""));
        await page.Fire(turns, "onchange", new ChangeEventArgs { Value = "1" });
        (await Asked(page, "Resync curve")).ShouldContain(
            "The mount reaches the meridian limit in 6 min, and this takes 9 min.");
    }

    [Fact]
    public async Task With_limits_off_nothing_is_said()
    {
        var panel = Tracking(out var session, wormSeconds: 1800, limitsOn: false);
        // Where the question speaks of the limit, and makes its offer, with limits on.
        StandCounterweightUp(panel, session);
        await using var services = Provider();
        using var page = await Card(services, panel, panel.Read());

        var asked = await Asked(page, "Start capture");

        asked.ShouldNotContain("meridian");
        asked.ShouldNotContain(Offer);
    }
}
