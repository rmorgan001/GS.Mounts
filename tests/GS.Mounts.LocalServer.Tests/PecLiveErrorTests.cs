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
using GS.Mounts.Core.Domain;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>
/// The error PEC measures as it runs: the live chart's, and what a capture takes from PHD2.
/// </summary>
public sealed class PecLiveErrorTests : PecEngineTestBase
{
    [Fact]
    [Trait("Category", "Slow")]
    public void The_live_error_is_drawn_only_while_something_runs_and_is_kept_when_tracking_stops_and_goes_on_when_it_resumes()
    {
        var pec = ConnectAndTrack(out var session);
        var mount = session.Mount;
        // Nothing runs: nothing is recorded, though the engine has looked at the mount tracking, which is when it would
        // have been.
        mount.State.Current.Tracking.ShouldBeTrue();
        Looked(pec);
        pec.Read().Trace.ShouldBeEmpty();

        Capture(pec);
        pec.SetPlayback(true);
        Wait(() => pec.Read().Playback.Running && pec.Read().Trace.Count > 3, "playback to be recorded");

        // Tracking stops: what was drawn stays as it was, and is no longer added to.
        session.Command(layer => layer.Tracking = false);
        Wait(() => !mount.State.Current.Tracking, "the mount to say that tracking has stopped");
        // A look may be under way as tracking stops, and adds what it saw before. The second look to end from now began
        // with the mount no longer tracking, so what is drawn after it is all there is to be: looks made after that,
        // however late they come, leave it as it is. A line still added to would be longer for each of them.
        Looked(pec);
        var held = pec.Read().Trace;
        Looked(pec);
        pec.Read().Trace.Count.ShouldBe(held.Count, "the line was still added to with tracking stopped");
        held.Count.ShouldBeGreaterThan(3);

        // Tracking again: the line goes on to the right of what was drawn, not back over it.
        session.Command(layer => layer.Tracking = true);
        Wait(() => pec.Read().Trace.Count > held.Count + 3, "the recording to resume");

        var seconds = pec.Read().Trace.Select(t => t.Seconds).ToArray();
        seconds.ShouldBe([.. seconds.OrderBy(x => x)]);
        seconds.Take(held.Count).ShouldBe(held.Select(t => t.Seconds));
        Quiet(pec);
        Wait(() => pec.Read().Trace.Count == 0, "the recording to stop with playback");
    }

    [Fact]
    public void Watching_draws_the_error_with_no_curve_playing_until_it_is_stopped()
    {
        var pec = ConnectAndTrack(out var session);
        // Not asked to watch, the engine has looked at the mount tracking and drawn nothing.
        session.Mount.State.Current.Tracking.ShouldBeTrue();
        Looked(pec);
        pec.Read().Trace.ShouldBeEmpty();

        pec.SetWatch(true);
        Wait(() => pec.Read().Trace.Count > 3, "the error to be drawn");
        var watching = pec.Read();
        watching.Watching.ShouldBeTrue();
        watching.Playback.Running.ShouldBeFalse();

        pec.SetWatch(false);
        Wait(() => pec.Read().Trace.Count == 0, "the chart to clear");
        pec.Read().Watching.ShouldBeFalse();
    }

    // PHD2's distance is positive where it would pulse west, so the mount is behind: east. It is measured on the sky,
    // where the axis turns through more the nearer the pole.
    [Theory]
    [Trait("Category", "Slow")]
    [InlineData(0, 1.0)]
    [InlineData(60, 2.0)]
    public void A_PHD2_error_is_taken_as_east_of_where_the_axis_should_be_and_in_axis_seconds(
        double declination, double factor)
    {
        using var phd = new Phd2Tests.FakePhd();
        var pec = ConnectAndTrack(out var session);
        session.Command(layer =>
        {
            var there = session.Mount.State.Current.RaDec;
            layer.SlewToCoordinates(new EquatorialCoordinates((there.RightAscensionHours + 22) % 24, declination));
        });
        _ = session.Phd.Connect(
            new GS.Mounts.Abstractions.Settings.PhdSettings { Host = "127.0.0.1", Port = phd.Port });
        Wait(() => session.Phd.Read().Link == PhdLink.Connected, "PHD2");
        pec.StartCapture(PecSource.PhdUnguided, 1);
        // The capture is gathering by the time the step comes: the engine has looked since it began.
        Looked(pec, "the capture to be under way");

        phd.Send("""{"Event":"GuideStep","RADistanceRaw":1.0,"DECDistanceRaw":0.0}""");

        Wait(() => pec.Read().Capture.Samples.Count > 0, "the step to be taken");
        // One pixel of 2 seconds of arc.
        pec.Read().Capture.Samples[0].ErrorArcseconds.ShouldBe(-2 * factor, 0.02);
        pec.StopCapture();
    }

    // "Reverse PHD2's right ascension" turns the same error the other way.
    [Fact]
    [Trait("Category", "Slow")]
    public void Reversing_PHD2s_right_ascension_takes_its_error_as_west()
    {
        using var phd = new Phd2Tests.FakePhd();
        var pec = ConnectAndTrack(out var session);
        _h.Settings.UpdateSlot(1, s => s with { Pec = s.Pec with { ReversePhd = true } });
        session.Command(layer =>
        {
            var there = session.Mount.State.Current.RaDec;
            layer.SlewToCoordinates(new EquatorialCoordinates((there.RightAscensionHours + 22) % 24, 0));
        });
        _ = session.Phd.Connect(
            new GS.Mounts.Abstractions.Settings.PhdSettings { Host = "127.0.0.1", Port = phd.Port });
        Wait(() => session.Phd.Read().Link == PhdLink.Connected, "PHD2");
        pec.StartCapture(PecSource.PhdUnguided, 1);
        // The capture is gathering by the time the step comes: the engine has looked since it began.
        Looked(pec, "the capture to be under way");

        phd.Send("""{"Event":"GuideStep","RADistanceRaw":1.0,"DECDistanceRaw":0.0}""");

        Wait(() => pec.Read().Capture.Samples.Count > 0, "the step to be taken");
        pec.Read().Capture.Samples[0].ErrorArcseconds.ShouldBe(2, 0.02);
        pec.StopCapture();
    }

    // Guiding, the star stays where it is because the mount was moved: a mount guided west to hold it would have been
    // east of where it should be by as much, which is an error below nothing.
    [Fact]
    [Trait("Category", "Slow")]
    public void A_guided_capture_takes_what_the_mount_was_moved_west_off_the_error()
    {
        using var phd = new Phd2Tests.FakePhd();
        var pec = ConnectAndTrack(out var session);
        session.Command(layer =>
        {
            var there = session.Mount.State.Current.RaDec;
            layer.SlewToCoordinates(new EquatorialCoordinates((there.RightAscensionHours + 22) % 24, 0));
        });
        _ = session.Phd.Connect(
            new GS.Mounts.Abstractions.Settings.PhdSettings { Host = "127.0.0.1", Port = phd.Port });
        Wait(() => session.Phd.Read().Link == PhdLink.Connected, "PHD2");
        pec.StartCapture(PecSource.PhdGuided, 1);
        // The capture has gathered a position of before the pulse: the engine has looked since it began.
        Looked(pec, "the capture to be under way");

        // A second west at half the sidereal rate: 7.5 seconds of arc.
        var mount = session.Mount;
        session.Command(layer => layer.PulseGuide(GuideDirection.West, 1000, 0.5 * 15.041 / 3600));
        // The step comes once the whole pulse is in what the capture has gathered: the mount says the pulse is over, it
        // has been read since, and the engine has looked since that read. A step is placed between the positions
        // gathered either side of it, and one from before the pulse ended would give it only a part of the pulse.
        Wait(() => !mount.Layer.IsPulseGuiding, "the pulse to be over");
        var over = _h.Clock.GetTimestamp();
        Wait(() => mount.State.Current.SampleTicks > over, "a position of after the pulse");
        var looks = pec.Looks;
        Wait(() => pec.Looks >= looks + 2, "the capture to gather a position of after the pulse");
        phd.Send("""{"Event":"GuideStep","RADistanceRaw":0.0,"DECDistanceRaw":0.0}""");

        Wait(() => pec.Read().Capture.Samples.Count > 0, "the step to be taken");
        var capture = pec.Read().Capture;
        capture.Message.ShouldBeNull();
        capture.Samples[0].ErrorArcseconds.ShouldBe(-7.5, 1.0);
        pec.StopCapture();
    }
}
