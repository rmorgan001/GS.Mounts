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
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Infrastructure.Phd;
using GS.Mounts.LocalServer.Sessions;
using Microsoft.Extensions.Time.Testing;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The guide star is found in a picture begun after PHD2 was asked to loop, never in an older one.</summary>
public sealed partial class DriftAlignTests
{
    // It goes on "asked to loop", or "found looping" where PHD2 refused to loop.
    private const string Waiting = "waiting for a picture begun after PHD2 was ";

    // The clock is moved by nothing but the test while this waits.
    private void WaitsForAPicture(int times = 1) =>
        SessionHarness.Until(() => Lines(Waiting).Length == times, $"wait {times} for a picture");

    // The stage is at its first wait for a picture, with PHD2 taking none but those the test has it take.
    private void WaitingForTheFirst()
    {
        _time = new FakeTimeProvider();
        _world.HoldPictures = true;
        Confirmed();
        WaitsForAPicture();
    }

    // From the hand test of 2026-12-29: PHD2 answers find_star from its last picture, which was from before the slew.
    [Theory]
    [InlineData("Stopped")]
    [InlineData("Looping")]
    public void The_star_is_found_in_a_picture_begun_after_PHD2_was_asked_to_loop(string before)
    {
        _time = new FakeTimeProvider();
        _world.HoldPictures = true;
        _world.Star = (10, 10);
        // One that is already looping reports pictures up to its answer. They are all from before it was asked.
        if (before == "Looping")
            _world.LoopAsked = guide =>
            {
                for (var frame = 1; frame <= 3; frame++) guide.Take(frame);
            };
        Confirmed();
        WaitsForAPicture();
        _time.Advance(TimeSpan.FromSeconds(4));

        // The one under way as it was asked, and the one begun after that, which alone holds the star of the new place.
        Guide.Take(4);
        _world.Star = (200, 200);
        Guide.Take(5);
        // With the clock still, so that the time logged is the time let by above.
        SessionHarness.Until(() => Asked("find_star") == 1, "PHD2 to be asked for a star");
        WaitFor(DriftPhase.Measuring);

        string[] old = before == "Looping" ? ["picture:1", "picture:2", "picture:3"] : [];
        _world.Made().SkipWhile(c => c != "loop").ShouldBe(
            ["loop", .. old, "picture:4", "picture:5", "find_star", "guide:1.5:10:60"]);
        Lines("PHD2 answered find_star").ShouldHaveSingleItem().ShouldContain("star at 200.00, 200.00");
        InOrder("PHD2 answered loop", $"{Waiting}asked to loop, 21.0 s at most",
            "the picture came after 4.0 s, frame 5", "to PHD2: find_star");
    }

    // None at all, or no more than the one that may have been under way when PHD2 was asked.
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void A_stage_ends_when_PHD2_takes_no_new_picture_in_the_time_allowed(int pictures)
    {
        WaitingForTheFirst();
        for (var frame = 1; frame <= pictures; frame++) Guide.Take(frame);

        _time!.Advance(TimeSpan.FromSeconds(21));

        FailedWith("PHD2 took no new picture in 21.0 s after it was asked to loop", DriftNote.PhdNoPicture);
        (Asked("loop"), Asked("find_star")).ShouldBe((1, 0), "it is not tried again");
        Lines("what failed in PHD2: NoPicture").ShouldHaveSingleItem();
    }

    [Theory]
    [InlineData(30_000, "105.0 s at most")]
    [InlineData(0, "60.0 s at most")] // no exposure is of no length: PHD2 has not said
    [InlineData(null, "60.0 s at most")]
    public void A_picture_is_waited_for_longer_when_PHD2_exposes_for_long_or_does_not_say(int? exposure, string limit)
    {
        if (exposure is { } known) _world.Exposure = known;
        else _world.NoExposure = new PhdException("PHD2 did not say how long it exposes");
        WaitingForTheFirst();

        // Well past the 21 seconds that the usual exposure is given.
        _time!.Advance(TimeSpan.FromSeconds(50));
        Guide.Take(1);
        Guide.Take(2);
        WaitFor(DriftPhase.Measuring);

        Lines(Waiting).ShouldHaveSingleItem().ShouldContain(limit);
    }

    // PHD2's automatic exposure goes up when the star is lost, which is when a star is found again.
    [Theory]
    [InlineData(10_000, "45.0 s at most")]
    [InlineData(null, "18.0 s at most")] // not to be read this time: the last answer stands
    public void The_exposure_is_read_afresh_for_each_try(int? then, string limit)
    {
        _time = new FakeTimeProvider();
        _world.Exposure = 1000;
        _world.GuideAsked = n =>
        {
            (_world.Unsettled, _world.HoldPictures) = (n == 1 ? TimedOut() : null, true);
            if (then is { } longer) _world.Exposure = longer;
            else _world.NoExposure = new PhdException("PHD2 did not say how long it exposes");
        };
        Confirmed();
        WaitsForAPicture(2);

        // Past the 18 seconds that go with the first exposure, when there is a longer one.
        _time.Advance(TimeSpan.FromSeconds(then is null ? 5 : 25));
        Guide.Take(1);
        Guide.Take(2);
        WaitFor(DriftPhase.Measuring);

        Lines(Waiting).Select(l => l[(l.LastIndexOf(", ") + 2)..]).ShouldBe(["18.0 s at most", limit]);
    }

    private const string WaitingForTheNext = "waiting for the next picture to find a star in";

    // PHD2 has found no star in the first new picture, and takes no other but by the test.
    private void NoStarInTheFirst()
    {
        WaitingForTheFirst();
        _world.FailFinds = 1;
        Guide.Take(1);
        Guide.Take(2);
        SessionHarness.Until(() => Lines(WaitingForTheNext).Length == 1, "the wait for the next picture");
    }

    [Fact]
    public void A_further_look_for_a_star_is_made_in_the_next_picture()
    {
        NoStarInTheFirst();
        // A second was all that was let by before, and the look was then in the same picture.
        _time!.Advance(TimeSpan.FromSeconds(5));

        Guide.Take(3);
        WaitFor(DriftPhase.Measuring);

        _world.Made().SkipWhile(c => c != "loop").ShouldBe(
            ["loop", "picture:1", "picture:2", "find_star", "picture:3", "find_star", "guide:1.5:10:60"]);
        Lines(WaitingForTheNext).ShouldHaveSingleItem().ShouldContain("21.0 s at most");
    }

    [Fact]
    public void A_further_look_that_gets_no_picture_ends_the_stage()
    {
        NoStarInTheFirst();

        _time!.Advance(TimeSpan.FromSeconds(21));

        FailedWith("PHD2 took no new picture in 21.0 s while a star was looked for", DriftNote.PhdNoPicture);
        Asked("find_star").ShouldBe(1);
        Lines("what failed in PHD2: NoPicture").ShouldHaveSingleItem();
    }

    // It is PHD2's camera that is at fault, not the star: no try at another is made.
    [Fact]
    public void A_further_look_that_gets_no_picture_on_a_further_try_ends_the_stage_too()
    {
        _time = new FakeTimeProvider();
        _world.GuideAsked = _ => (_world.Unsettled, _world.FailFinds, _world.HoldPictures) = (TimedOut(), 1, true);
        Confirmed();
        WaitsForAPicture(2);
        Guide.Take(1);
        Guide.Take(2);
        SessionHarness.Until(() => Lines(WaitingForTheNext).Length == 1, "the wait for the next picture");

        _time.Advance(TimeSpan.FromSeconds(21));

        FailedWith("PHD2 took no new picture in 21.0 s while a star was looked for", DriftNote.PhdNoPicture);
        Asked("loop").ShouldBe(2);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_further_look_that_waits_for_a_picture_ends_with_Stop_or_with_the_connection(bool stopped)
    {
        _world.DeadWhenDropped = true;
        NoStarInTheFirst();

        if (stopped) Service.Stop();
        else Guide.Drop();
        Ended();

        Service.Read().Phase.ShouldBe(stopped ? DriftPhase.Idle : DriftPhase.Failed);
        Service.Read().Detail.ShouldBe(stopped ? null : "The connection to PHD2 has closed");
        Asked("find_star").ShouldBe(1);
        (_world.DecMode, _owed.Mode).ShouldBe(("Auto", null));
    }

    [Fact]
    public void Stop_while_a_picture_is_waited_for_ends_the_stage_and_puts_the_guide_mode_back()
    {
        WaitingForTheFirst();

        Service.Stop();
        Ended();

        Service.Read().Phase.ShouldBe(DriftPhase.Idle);
        Asked("find_star").ShouldBe(0);
        (_world.DecMode, _owed.Mode).ShouldBe(("Auto", null));
    }

    [Fact]
    public void A_connection_lost_while_a_picture_is_waited_for_ends_the_stage()
    {
        _world.DeadWhenDropped = true;
        WaitingForTheFirst();

        Guide.Drop();

        FailedWith("The connection to PHD2 has closed");
        Asked("find_star").ShouldBe(0);
    }

    [Fact]
    public void Each_further_try_finds_its_star_in_a_new_picture()
    {
        _world.GuideAsked = n => (_world.Unsettled, _world.HoldPictures) = (n < 3 ? TimedOut() : null, true);
        Confirmed();
        for (var wait = 2; wait <= 3; wait++)
        {
            WaitsForAPicture(wait);
            Guide.Take(10 * wait);
            Guide.Take(10 * wait + 1);
        }
        WaitFor(DriftPhase.Measuring);

        _world.Made().SkipWhile(c => c != "loop").Where(c => !c.StartsWith("guide")).ShouldBe(
        [
            "loop", "find_star", "loop", "picture:20", "picture:21", "find_star",
            "loop", "picture:30", "picture:31", "find_star"
        ]);
    }

    // Looping is a PHD2 in which Stop and then Loop were clicked while the knob was turned. It refuses to loop.
    [Theory]
    [InlineData("Guiding")]
    [InlineData("Looping")]
    public void Measure_again_finds_its_star_in_a_new_picture(string state)
    {
        Measuring();
        Feed(2);
        WaitFor(DriftPhase.Adjusting);
        (_world.AppState, _world.HoldPictures) = (state, true);

        Service.MeasureAgain();
        WaitsForAPicture(2);
        Guide.Take(20);
        Guide.Take(21);
        WaitFor(DriftPhase.Measuring);

        _world.Made().TakeLast(5).ShouldBe(["loop", "picture:20", "picture:21", "find_star", "guide:1.5:10:60"]);
    }

    // It said Looping as it ended the stop that came before a short slew.
    [Fact]
    public void A_PHD2_that_refuses_to_loop_and_then_takes_no_picture_is_asked_once_more()
    {
        _time = new FakeTimeProvider();
        _world.HoldPictures = true;
        _mount.Slew = new TaskCompletionSource();
        Confirmed();
        WaitFor(DriftPhase.Slewing);
        _world.AppState = "Looping";
        _mount.Slew.SetResult();
        WaitsForAPicture();

        // Its last picture, and the stop is over.
        Guide.Take(1);
        _world.AppState = "Stopped";
        _time.Advance(TimeSpan.FromSeconds(21));
        WaitsForAPicture(2);
        Guide.Take(2);
        Guide.Take(3);
        WaitFor(DriftPhase.Measuring);

        _world.Made().SkipWhile(c => c != "loop").ShouldBe(
            ["loop", "picture:1", "loop", "picture:2", "picture:3", "find_star", "guide:1.5:10:60"]);
    }

    // The PHD2 that comes back may expose for longer, in another profile: its own exposure is what counts.
    [Fact]
    public void A_reconnection_that_gets_no_new_picture_fails_and_the_next_finds_the_star_in_one()
    {
        _time = new FakeTimeProvider();
        Measuring();
        (_world.AppState, _world.HoldPictures, _world.Exposure) = ("Stopped", true, 5000);
        Guide.Drop();
        Until(() => Lines(Waiting).Length == 2, "the first try to wait");
        var before = Asked("find_star");
        Lines(Waiting).Last().ShouldContain("30.0 s at most");

        _time.Advance(TimeSpan.FromSeconds(30));
        Until(() => Lines(Waiting).Length == 3, "the second try to wait");

        Lines("reconnection try 1 failed at waiting for a picture").ShouldHaveSingleItem()
            .ShouldContain("no new picture in 30.0 s");
        Asked("find_star").ShouldBe(before);
        Guide.Take(1);
        Guide.Take(2);
        Until(() => Lines("got through").Length == 1, "the reconnection");
        _world.Made().TakeLast(5).ShouldBe(["loop", "picture:1", "picture:2", "find_star", "guide:1.5:10:60"]);
    }

    // Whichever wait it is in, after loop or for a further look, and whether no picture comes or the connection goes:
    // the try has failed, its line says that a picture was waited for, and the next try is made.
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void A_reconnection_that_ends_as_it_waits_for_a_picture_says_so_and_is_tried_again(
        bool furtherLook, bool closed)
    {
        _time = new FakeTimeProvider();
        Measuring();
        (_world.AppState, _world.HoldPictures, _world.FailFinds) = ("Stopped", true, furtherLook ? 1 : 0);
        var before = Asked("find_star");
        Guide.Drop();
        Until(() => Lines(Waiting).Length == 2, "the first try to wait");
        if (furtherLook)
        {
            Guide.Take(1);
            Guide.Take(2);
            SessionHarness.Until(() => Lines(WaitingForTheNext).Length == 1, "the wait for the next picture");
        }

        if (closed) Guide.Drop();
        else _time.Advance(TimeSpan.FromSeconds(21));
        Until(() => Lines(Waiting).Length == 3, "the second try to wait");

        Lines("reconnection try 1 failed at waiting for a picture after").ShouldHaveSingleItem()
            .ShouldContain(closed ? "The connection to PHD2 has closed" : "PHD2 took no new picture in 21.0 s");
        Asked("find_star").ShouldBe(before + (furtherLook ? 1 : 0));
        Guide.Take(3);
        Guide.Take(4);
        Until(() => Lines("reconnection try 2 got through").Length == 1, "the reconnection");
        _world.Made().TakeLast(5).ShouldBe(["loop", "picture:3", "picture:4", "find_star", "guide:1.5:10:60"]);
    }
}
