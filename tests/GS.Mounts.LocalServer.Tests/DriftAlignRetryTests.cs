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
using GS.Mounts.Infrastructure.Phd;
using GS.Mounts.LocalServer.Sessions;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>A star that PHD2 will not settle on: another is found, and tried, before the stage gives up.</summary>
public sealed partial class DriftAlignTests
{
    private static PhdException TimedOut(string said = "timed-out waiting for guider to settle", bool began = true) =>
        new($"PHD2 did not settle: {said}", failure: PhdFailure.NotSettled) { GuidingBegan = began };

    // A stand-in for PHD2 on a socket, for a test of the service with the real connection.
    private Phd2Tests.FakePhd? _phd;

    private Phd2Tests.FakePhd OnASocket()
    {
        var phd = _phd = new Phd2Tests.FakePhd();
        _world.ConnectInstead = async token =>
            await Phd2Client.ConnectAsync("127.0.0.1", phd.Port, cancellationToken: token);
        return phd;
    }

    private int Asked(string call) => _world.Made().Count(c => c == call || c.StartsWith(call + ":"));

    private void Confirmed()
    {
        Service.Start(DriftStage.Azimuth);
        WaitFor(DriftPhase.AwaitingConfirm);
        Service.Confirm();
    }

    private void FailedWith(string detail, DriftNote note = DriftNote.PhdFailed)
    {
        WaitFor(DriftPhase.Failed);
        Ended();
        var state = Service.Read();
        (state.Phase, state.Note, state.Detail).ShouldBe((DriftPhase.Failed, note, detail));
        state.SettleTry.ShouldBe(0);
        _world.DecMode.ShouldBe("Auto");
    }

    [Fact]
    public void A_star_that_does_not_settle_is_followed_by_another_and_the_stage_measures()
    {
        _world.GuideAsked = n => _world.Unsettled = n == 1 ? TimedOut() : null;

        Measuring();

        _world.Made().ShouldBe(["get_dec", "stop_capture", "set_dec:Off", "loop", "find_star", "guide:1.5:10:60",
            "loop", "find_star", "guide:1.5:10:60"]);
        var failed = Lines("settling on a star").ShouldHaveSingleItem();
        failed.ShouldBe("Drift Azimuth: settling on a star, try 1 of 3 failed: "
                        + "PHD2 did not settle: timed-out waiting for guider to settle; finding a star again");
        InOrder("phase Acquiring", "phase Settling", "PHD2 failed guide", "try 1 of 3 failed", "phase Acquiring",
            "to PHD2: loop", "to PHD2: find_star", "phase Settling", "to PHD2: guide", "phase Measuring");
        Service.Read().Phd.ShouldBe(DriftPhdLink.Guiding);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(3, 3)]
    [InlineData(0, 1)]
    [InlineData(-2, 1)]
    public void A_stage_whose_every_star_fails_to_settle_gives_up_after_the_tries_it_has(int set, int tries)
    {
        _fast = _fast with { SettleAttempts = set };
        _world.GuideAsked = n => _world.Unsettled = TimedOut($"reason {n}");

        Confirmed();

        FailedWith($"PHD2 did not settle: reason {tries}", DriftNote.PhdNotSettled);
        Service.Read().SettleTries.ShouldBe(tries);
        (Asked("loop"), Asked("find_star"), Asked("guide")).ShouldBe((tries, tries, tries));
        Lines("finding a star again").Length.ShouldBe(tries - 1);
        Lines("what failed in PHD2: NotSettled").ShouldHaveSingleItem();
        Lines("no more tries").ShouldHaveSingleItem().ShouldBe(
            $"Drift Azimuth: settling on a star, try {tries} of {tries} failed: PHD2 did not settle: reason {tries}; "
            + "no more tries");
    }

    private void Loses(string why, PhdEventKind kind = PhdEventKind.StarLost) => Guide.Say(new PhdEvent(kind, why));

    [Fact]
    public void PHD2s_last_reason_for_losing_the_star_goes_with_its_reason_for_not_settling()
    {
        _world.GuideAsked = n =>
        {
            _world.Unsettled = TimedOut();
            if (n < 3) Loses($"Star lost - reason {n}");
            // PHD2 gives no reason with this one.
            else Loses("", PhdEventKind.LockPositionLost);
        };

        Confirmed();

        FailedWith("PHD2 did not settle: timed-out waiting for guider to settle; Star lost - reason 2",
            DriftNote.PhdNotSettled);
    }

    [Fact]
    public void A_reason_for_losing_the_star_is_not_kept_for_the_next_stage()
    {
        _world.GuideAsked = _ =>
        {
            _world.Unsettled = TimedOut();
            Loses("Star lost - low HFD");
        };
        Confirmed();
        FailedWith("PHD2 did not settle: timed-out waiting for guider to settle; Star lost - low HFD",
            DriftNote.PhdNotSettled);
        _world.GuideAsked = null;

        Confirmed();

        FailedWith("PHD2 did not settle: timed-out waiting for guider to settle", DriftNote.PhdNotSettled);
    }

    // It was another star, or the knob being turned.
    [Fact]
    public void A_star_lost_before_the_tries_began_is_not_given_as_the_reason()
    {
        Measuring();
        Loses("Star lost - while measuring");
        Feed(2);
        WaitFor(DriftPhase.Adjusting);
        _world.Unsettled = TimedOut();
        var loops = Asked("loop");
        _world.LoopAsked = _ =>
        {
            if (Asked("loop") == loops + 1) Loses("Star lost - as the knob was turned");
        };

        Service.MeasureAgain();

        FailedWith("PHD2 did not settle: timed-out waiting for guider to settle", DriftNote.PhdNotSettled);
    }

    [Fact]
    public void Three_tries_are_made_unless_told_otherwise() => new DriftOptions().SettleAttempts.ShouldBe(3);

    [Fact]
    public void A_second_try_that_finds_no_star_is_followed_by_a_third_that_does_not_ask_PHD2_to_loop_again()
    {
        _world.GuideAsked = n =>
        {
            _world.Unsettled = n == 1 ? TimedOut() : null;
            // Every look for a star of the second try.
            if (n == 1) _world.FailFinds = _fast.FindStarAttempts;
        };

        Measuring();

        (Asked("loop"), Asked("find_star"), Asked("guide")).ShouldBe((2, 1 + _fast.FindStarAttempts + 1, 2));
        InOrder("try 1 of 3 failed: PHD2 did not settle", "try 2 of 3 failed: no star; finding a star again",
            "phase Measuring");
    }

    [Fact]
    public void The_try_being_made_is_shown_until_the_stage_measures()
    {
        var (find, guide) = (new TaskCompletionSource(), new TaskCompletionSource());
        _world.GuideAsked = n =>
        {
            _world.Unsettled = n == 1 ? TimedOut() : null;
            if (n == 1) _world.HoldFind = find;
            else _world.HoldGuide = guide;
        };
        Confirmed();
        Until(() => Asked("find_star") == 2, "the second look for a star");

        Shown().ShouldBe((DriftPhase.Acquiring, 2, 3));
        find.SetResult();
        Until(() => Asked("guide") == 2, "the second try to settle");
        Shown().ShouldBe((DriftPhase.Settling, 2, 3));
        guide.SetResult();
        WaitFor(DriftPhase.Measuring);
        Shown().ShouldBe((DriftPhase.Measuring, 0, 3));

        (DriftPhase, int, int) Shown()
        {
            var state = Service.Read();
            return (state.Phase, state.SettleTry, state.SettleTries);
        }
    }

    // The stop is that of the stage's own words: which stage it was is what the button they name goes by.
    [Theory]
    [InlineData(DriftStage.Azimuth)]
    [InlineData(DriftStage.Altitude)]
    public void Guiding_stopped_in_PHD2_ends_either_stage_with_a_note_of_its_own(DriftStage stage)
    {
        _world.Unsettled = new PhdException("PHD2 did not settle: Guiding stopped", failure: PhdFailure.GuidingStopped);

        Service.Start(stage);
        WaitFor(DriftPhase.AwaitingConfirm);
        Service.Confirm();

        FailedWith("PHD2 did not settle: Guiding stopped", DriftNote.PhdGuidingStopped);
        Service.Read().Stage.ShouldBe(stage);
    }

    // As it was before there were further tries.
    [Fact]
    public void A_first_try_that_finds_no_star_ends_the_stage()
    {
        _world.FailFinds = int.MaxValue;

        Confirmed();

        FailedWith("no star", DriftNote.PhdNoStar);
        (Asked("loop"), Asked("find_star"), Asked("guide")).ShouldBe((1, _fast.FindStarAttempts, 0));
        Lines("settling on a star").ShouldBeEmpty();
    }

    [Fact]
    public void A_last_try_that_finds_no_star_ends_the_stage_with_that()
    {
        _world.GuideAsked = _ =>
        {
            _world.Unsettled = TimedOut();
            _world.FailFinds = int.MaxValue;
        };

        Confirmed();

        FailedWith("no star", DriftNote.PhdNoStar);
        (Asked("loop"), Asked("guide")).ShouldBe((2, 1));
        Lines("try 3 of 3 failed: no star; no more tries").ShouldHaveSingleItem();
    }

    // The connection is not PHD2's to give another star through.
    [Fact]
    public void A_connection_lost_while_a_star_is_found_again_ends_the_stage_and_is_no_failed_try()
    {
        _world.DeadWhenDropped = true;
        _world.GuideAsked = _ =>
        {
            _world.Unsettled = TimedOut();
            _world.HoldFind = new TaskCompletionSource();
        };
        Confirmed();
        Until(() => Asked("find_star") == 2, "the second look for a star");

        Guide.Drop();
        _world.HoldFind!.SetException(new PhdException("The connection to PHD2 closed"));

        FailedWith("The connection to PHD2 has closed");
        Asked("loop").ShouldBe(2);
        Lines("settling on a star").ShouldHaveSingleItem("the first try's").ShouldContain("try 1 of 3");
    }

    [Theory]
    [InlineData("guide")]
    [InlineData("loop")]
    public void A_request_that_PHD2_refuses_is_not_tried_again(string refused)
    {
        var refusal = new PhdException("PHD2: refused", 1);
        _world.GuideAsked = _ => (_world.Unsettled, _world.NoLoop) =
            refused == "guide" ? (refusal, null) : (TimedOut(), refusal);

        Confirmed();

        FailedWith("PHD2: refused");
        (Asked("loop"), Asked("guide")).ShouldBe((refused == "guide" ? 1 : 2, 1));
    }

    [Fact]
    public void Guiding_stopped_in_PHD2_while_it_settles_ends_the_stage_with_no_other_try()
    {
        _world.Unsettled = new PhdException("PHD2 did not settle: angehalten", failure: PhdFailure.GuidingStopped);

        Confirmed();

        FailedWith("PHD2 did not settle: angehalten", DriftNote.PhdGuidingStopped);
        (Asked("loop"), Asked("guide")).ShouldBe((1, 1));
        Lines("guiding was stopped in PHD2 on try 1 of 3").ShouldHaveSingleItem();
        Lines("what failed in PHD2: GuidingStopped").ShouldHaveSingleItem();
    }

    // The settle failed as one whose time ran out does: PHD2 has not said that guiding stopped, or not yet, and its
    // words are in another language. Its state tells.
    [Theory]
    [InlineData("Stopped", 1)]
    [InlineData("Looping", 1)]
    [InlineData("Selected", 1)]
    [InlineData("Paused", 1)]
    [InlineData("Stopped", 3)] // after the last try too: what ended the stage is to be right
    public void A_PHD2_that_guides_no_more_after_a_settle_that_failed_was_stopped_there(string state, int at)
    {
        _world.GuideAsked = n =>
            (_world.Unsettled, _world.UnsettledState) = (TimedOut("Zeit abgelaufen"), n == at ? state : "Guiding");

        Confirmed();

        FailedWith("PHD2 did not settle: Zeit abgelaufen", DriftNote.PhdGuidingStopped);
        (Asked("loop"), Asked("guide")).ShouldBe((at, at));
        Lines($"guiding was stopped in PHD2 on try {at} of 3").ShouldHaveSingleItem()
            .ShouldContain($"state is {state}");
        Lines("what failed in PHD2: GuidingStopped").ShouldHaveSingleItem();
        Lines("no more tries").ShouldBeEmpty();
    }

    // PHD2 may lose the star before it has begun to guide on it, and is then left looping, or with the star selected.
    // Nobody stopped anything.
    [Theory]
    [InlineData("Looping")]
    [InlineData("Selected")]
    [InlineData("Stopped")]
    [InlineData("Paused")]
    public void A_settle_that_fails_before_guiding_began_is_tried_again_whatever_PHD2s_state(string state)
    {
        _world.GuideAsked = n =>
            (_world.Unsettled, _world.UnsettledState) = (TimedOut($"reason {n}", began: false), state);

        Confirmed();

        FailedWith("PHD2 did not settle: reason 3", DriftNote.PhdNotSettled);
        // A PHD2 that loops still is not asked to.
        var loops = state is "Looping" or "Selected" ? 1 : 3;
        (Asked("loop"), Asked("find_star"), Asked("guide")).ShouldBe((loops, 3, 3));
        Lines("finding a star again").Length.ShouldBe(2);
        Lines("what failed in PHD2: NotSettled").ShouldHaveSingleItem();
        Lines("guiding was stopped in PHD2").ShouldBeEmpty();
    }

    [Theory]
    [InlineData("Guiding")]
    [InlineData("LostLock")]
    [InlineData("SomethingNew")]
    [InlineData(null)] // it cannot be read
    public void A_PHD2_that_guides_on_or_does_not_say_is_given_another_star(string? state)
    {
        _world.GuideAsked = n =>
        {
            _world.Unsettled = n == 1 ? TimedOut() : null;
            if (state is null) _world.NoState = new InvalidOperationException("not to be had");
            else _world.UnsettledState = state;
        };

        Measuring();

        Asked("guide").ShouldBe(2);
        Lines(state is null
            ? "PHD2 failed get_app_state: InvalidOperationException"
            : $"PHD2 answered get_app_state: {state}").Length.ShouldBe(2, "after the settle, and before the next loop");
        InOrder("get_app_state", "try 1 of 3 failed", "phase Measuring");
    }

    [Fact]
    public void A_PHD2_found_calibrating_before_a_further_try_is_left_alone_and_the_stage_ends()
    {
        _world.GuideAsked = _ => (_world.Unsettled, _world.UnsettledState) = (TimedOut(), "Calibrating");

        Confirmed();
        WaitFor(DriftPhase.Failed);
        Ended();

        Service.Read().Note.ShouldBe(DriftNote.PhdNotCalibrated);
        _world.Made().SkipWhile(c => !c.StartsWith("guide:")).ShouldBe(["guide:1.5:10:60", "set_dec:Auto"]);
    }

    // What the second try is at when Stop is pressed. A settle may fail at the same moment as the stop, or guiding be
    // stopped in PHD2 too: that is no ground for a third try either, nor for a stage said to have failed.
    [Theory]
    [InlineData("finding")]
    [InlineData("settling")]
    [InlineData("failing to settle")]
    [InlineData("stopped in PHD2")]
    [InlineData("reading the state")]
    public void Stop_during_the_second_try_ends_the_stage_with_no_third(string at)
    {
        var hold = new TaskCompletionSource();
        (_world.FindHeedsCancel, _world.GuideHeedsCancel) = (true, at == "settling");
        _world.GuideAsked = n =>
        {
            _world.Unsettled = TimedOut();
            if (n == 1 && at == "finding") _world.HoldFind = hold;
            if (n == 2 && at == "stopped in PHD2")
                _world.Unsettled = new PhdException("PHD2 did not settle", failure: PhdFailure.GuidingStopped);
            if (n == 2 && at == "reading the state") _world.HoldState = hold;
            else if (n == 2) _world.HoldGuide = hold;
        };
        Confirmed();
        Until(() => at switch
        {
            "finding" => Asked("find_star") == 2,
            "reading the state" => Asked("get_app_state") == 1,
            _ => Asked("guide") == 2
        }, "the second try");

        Service.Stop();
        // In the other cases nothing lets go but the stop itself.
        if (at is "failing to settle" or "stopped in PHD2") hold.SetResult();
        Ended();

        Service.Read().Phase.ShouldBe(DriftPhase.Idle);
        (Asked("loop"), Asked("guide")).ShouldBe((2, at == "finding" ? 1 : 2));
        (_world.DecMode, _owed.Mode).ShouldBe(("Auto", null));
    }

    [Fact]
    public void A_mount_that_moves_during_the_second_try_ends_the_stage_with_no_third()
    {
        var hold = new TaskCompletionSource();
        _world.GuideAsked = n =>
        {
            _world.Unsettled = TimedOut();
            if (n == 2) _world.HoldGuide = hold;
        };
        Confirmed();
        Until(() => Asked("guide") == 2, "the second try");

        _mount.Mount = _mount.Mount! with { Tracking = false };
        WaitFor(DriftPhase.Failed);
        // The watch has the stage end just after it has said why.
        Until(() => _world.GuideCaller.IsCancellationRequested, "the watch to end the stage");
        hold.SetResult();
        Ended();

        Service.Read().Note.ShouldBe(DriftNote.MountChanged);
        (Asked("loop"), Asked("guide")).ShouldBe((2, 2));
    }

    [Fact]
    public void Measure_again_has_the_same_tries()
    {
        Measuring();
        Feed(2);
        WaitFor(DriftPhase.Adjusting);
        _world.GuideAsked = n => _world.Unsettled = n < 4 ? TimedOut() : null;

        Service.MeasureAgain();
        WaitFor(DriftPhase.Measuring);

        Asked("guide").ShouldBe(4, "one for the first measurement and three for the second");
        InOrder("measuring again", "try 1 of 3 failed", "try 2 of 3 failed", "phase Measuring");
        _mount.Slews.Count.ShouldBe(1);
    }

    // With the real connection, to a stand-in for PHD2 that speaks its protocol: it says that guiding stopped when it
    // is asked to loop while it guides, and that must not be taken for Stop or Loop clicked in PHD2. It may say so
    // before or after it answers, up to the moment it starts to guide again.
    [Theory]
    [InlineData("before loop is answered", "Zeit abgelaufen")]
    [InlineData("after loop is answered", "Zeit abgelaufen")]
    [InlineData("after guide is answered", "Zeit abgelaufen")]
    [InlineData("before loop is answered", "timed-out waiting for guider to settle")]
    public void Guiding_that_stops_because_the_stage_asks_PHD2_to_loop_is_not_taken_for_a_stop_in_PHD2(
        string when, string error)
    {
        var phd = OnASocket();
        var guided = 0;
        const string stopped = """{"Event":"GuidingStopped"}""";
        // Two settles fail, so that a stop reported for the second loop has a failure to be mistaken in.
        phd.Answer = request => Method(request) switch
        {
            "loop" when guided > 0 && when == "before loop is answered" => [stopped, .. Plain(request)],
            "loop" when guided > 0 && when == "after loop is answered" =>
                [Answer(request, "0"), stopped, .. Pictures],
            "guide" => ++guided > 1 && when == "after guide is answered"
                ? [Answer(request, "0"), stopped, .. Settles(guided == 3 ? null : error)]
                : [Answer(request, "0"), .. Settles(guided == 3 ? null : error)],
            "get_app_state" when guided > 0 => [Answer(request, "\"Guiding\"")],
            _ => Plain(request)
        };

        Measuring();
        Service.Stop();
        Ended();

        phd.Asked.Count(r => Method(r) == "guide").ShouldBe(3);
        Lines("PHD2 reports GuidingStopped").Length.ShouldBe(2);
        InOrder("try 1 of 3 failed", "try 2 of 3 failed", "phase Measuring");
    }

    [Fact]
    public void Guiding_stopped_by_hand_in_a_PHD2_that_is_not_in_English_ends_the_stage_on_the_second_try()
    {
        var phd = OnASocket();
        var guided = 0;
        const string stopped = """{"Event":"GuidingStopped"}""";
        phd.Answer = request => Method(request) switch
        {
            "loop" when guided > 0 => [stopped, .. Plain(request)],
            "guide" when ++guided == 1 => [Answer(request, "0"), .. Settles("Zeit abgelaufen")],
            "guide" => [Answer(request, "0"), .. Settles("angehalten", stopped)],
            "get_app_state" when guided > 0 => [Answer(request, "\"Guiding\"")],
            _ => Plain(request)
        };

        Confirmed();
        WaitFor(DriftPhase.Failed);
        Ended();

        var state = Service.Read();
        (state.Note, state.Detail).ShouldBe((DriftNote.PhdGuidingStopped, "PHD2 did not settle: angehalten"));
        phd.Asked.Count(r => Method(r) == "guide").ShouldBe(2);
        Lines("guiding was stopped in PHD2 on try 2 of 3").ShouldHaveSingleItem();
    }

    private static string Method(JsonObject request) => request["method"]!.ToString();

    private static string Answer(JsonObject request, string result) =>
        $$"""{"jsonrpc":"2.0","result":{{result}},"id":{{request["id"]}}}""";

    // PHD2 begins to guide and to settle, and ends well, or with an error after what comes before it.
    private static string[] Settles(string? error, params string[] before) =>
    [
        """{"Event":"StartGuiding"}""", """{"Event":"SettleBegin"}""", .. before,
        error is null
            ? """{"Event":"SettleDone","Status":0}"""
            : new JsonObject { ["Event"] = "SettleDone", ["Status"] = 1, ["Error"] = error }.ToJsonString()
    ];

    private static string[] Plain(JsonObject request) =>
    [
        Answer(request, Method(request) switch
        {
            "get_connected" or "get_calibrated" => "true",
            "get_app_state" => "\"Stopped\"",
            "get_dec_guide_mode" => "\"Auto\"",
            "get_pixel_scale" => "2.0",
            "get_exposure" => "2000",
            "find_star" => "[100,100]",
            _ => "0"
        }),
        .. Method(request) == "loop" ? Pictures : []
    ];

    private static readonly string[] Pictures =
        ["""{"Event":"LoopingExposures","Frame":1}""", """{"Event":"LoopingExposures","Frame":2}"""];
}
