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
using System.Globalization;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Pointing;
using Shouldly;
using static GS.Mounts.Drivers.Tests.GotoSideLayerTests;

namespace GS.Mounts.Drivers.Tests;

/// <summary>
/// A mount that must be stopped is stopped whatever becomes of the log: here the log throws at each line it is given.
/// </summary>
public sealed class FailingLogTests
{
    private const double Step = 0.5;
    internal const string Passed = "The west hour angle limit was passed; the mount was stopped";
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);

    // A German mount that may go 12 degrees past the meridian in the west.
    internal static LayerHarness German(Func<PointingOptions, PointingOptions>? more = null) =>
        Harness(GotoSide.KeepCurrent, 44, margin: 0, trackingLimit: 0, more: built =>
        {
            var options = built with
            {
                Geometry = built.Geometry with { HourAngleLimitEastDegrees = 5, HourAngleLimitWestDegrees = 12 }
            };
            return more?.Invoke(options) ?? options;
        });

    // Axis 2 always ends half a degree beyond where it was sent.
    internal static void MissEverySlew(LayerHarness h) =>
        h.Link.Alter = command => command.StartsWith("gototarget|2|", StringComparison.Ordinal)
            ? "gototarget|2|" + (double.Parse(command[13..], CultureInfo.InvariantCulture) + 0.5)
                .ToString(CultureInfo.InvariantCulture)
            : command;

    // From here on, until it is disposed of, the log throws: at every line, or at those of one name.
    private sealed class Failing : IDisposable
    {
        private readonly LayerHarness _h;
        private readonly string? _method;

        public Failing(LayerHarness h, string? method)
        {
            (_h, _method) = (h, method);
            h.Layer.Noted += Throw;
        }

        private void Throw(object? sender, LayerNote note)
        {
            if (_method is null || note.Method == _method) throw new IOException("The log is full");
        }

        public void Dispose() => _h.Layer.Noted -= Throw;
    }

    private static Failing FailTheLog(LayerHarness h, string? method = null) => new(h, method);

    // What a caller sees of a log that throws is not what is looked at here, but what becomes of the mount.
    internal static void Attempt(Action command)
    {
        try
        {
            command();
        }
        catch (IOException)
        {
        }
    }

    // One poll, half a second after the last. The server's poll thread goes on after one that threw, so this does too.
    internal static void Poll(LayerHarness h)
    {
        h.Clock.Advance(Step);
        var sent = h.Clock.GetTimestamp();
        Attempt(() => h.Layer.Update(h.Position(), sent));
    }

    internal static string[] StopsSince(LayerHarness h, int sent) =>
        [.. h.Link.SentSoFar().Skip(sent).Where(c => c.StartsWith("stop|", StringComparison.Ordinal))];

    // Both axes have been sent one stop, the notice was given once, and the mount stands still.
    internal static void IsStopped(LayerHarness h, int sent)
    {
        StopsSince(h, sent).ShouldBe(["stop|1|False", "stop|2|False"]);
        h.Faults.ShouldBe([Passed]);
        (h.Layer.Tracking, h.Layer.Slewing).ShouldBe((false, false));
        var at = h.Position();
        h.Clock.Advance(60);
        h.Position().ShouldBe(at);
    }

    // Each name is of a line written on the way to the stop; none is every line.
    [Theory]
    [InlineData(null)]
    [InlineData("set_LimitAlarm")]
    [InlineData("CheckAxisLimits")]
    [InlineData("set_Tracking")]
    [InlineData("SetTracking")]
    public void A_limit_met_while_tracking_stops_the_mount(string? method)
    {
        using var h = German();
        Stand(h, Up(h, 12.5 / 15));
        using var failing = FailTheLog(h, method);
        var sent = h.Link.SentSoFar().Length;

        for (var poll = 0; poll < 6; poll++) Poll(h);

        IsStopped(h, sent);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("set_LimitAlarm")]
    [InlineData("CheckAxisLimits")]
    public void A_limit_met_during_a_move_stops_the_mount(string? method)
    {
        using var h = German();
        h.Layer.ReSyncToPark(Up(h, 11 / 15.0));
        h.Layer.MoveAxis(Axis.Axis1, 2);
        using var failing = FailTheLog(h, method);
        var sent = h.Link.SentSoFar().Length;

        for (var poll = 0; poll < 6; poll++) Poll(h);

        IsStopped(h, sent);
        // Stopped by the first poll that saw it past the limit, or one step of the move later would be 13.5.
        h.Position().Axis1Degrees.ShouldBeLessThan(180 + 13.4);
    }

    // The first position from a poll has its side of the pier noted, before it is measured.
    [Fact]
    public void A_side_of_the_pier_that_cannot_be_noted_does_not_keep_that_poll_from_seeing_the_limit()
    {
        using var h = German();
        h.Layer.ReSyncToPark(Up(h, 11.9 / 15));
        h.Layer.MoveAxis(Axis.Axis1, 2);
        using var failing = FailTheLog(h, "set_IsSideOfPier");
        var sent = h.Link.SentSoFar().Length;

        Poll(h);

        StopsSince(h, sent).ShouldBe(["stop|1|False", "stop|2|False"]);
        h.Faults.ShouldBe([Passed]);
    }

    [Fact]
    public void A_slew_that_fails_is_over_and_a_limit_passed_afterwards_still_stops_the_mount()
    {
        using var h = German();
        MissEverySlew(h);
        h.Layer.Tracking = true;
        using var failing = FailTheLog(h);

        var slew = h.Layer.SlewToCoordinatesAsync(h.At(1, 20));
        SpinWait.SpinUntil(() => slew.IsCompleted, Limit).ShouldBeTrue("the slew did not end");

        (h.Layer.Slewing, h.Layer.Tracking).ShouldBe((false, true));
        slew.Exception!.InnerException.ShouldBeOfType<SlewException>().Reason.ShouldBe(SlewFailure.Missed);
        h.Layer.ReSyncToPark(Up(h, 12.5 / 15));
        var sent = h.Link.SentSoFar().Length;
        for (var poll = 0; poll < 6; poll++) Poll(h);
        IsStopped(h, sent);
    }

    [Fact]
    public void An_abort_stops_the_mount()
    {
        using var h = German();
        h.Layer.MoveAxis(Axis.Axis1, 2);
        h.Clock.Advance(1);
        using var failing = FailTheLog(h);
        var sent = h.Link.SentSoFar().Length;

        Attempt(h.Layer.AbortSlew);

        StopsSince(h, sent).Take(2).ShouldBe(["stop|1|False", "stop|2|False"]);
        h.Layer.Slewing.ShouldBeFalse();
    }

    [Fact]
    public void Closing_the_layer_stops_a_mount_that_tracks()
    {
        using var h = German();
        h.Layer.Tracking = true;
        using var failing = FailTheLog(h);
        var sent = h.Link.SentSoFar().Length;

        Attempt(h.Layer.Dispose);

        StopsSince(h, sent).ShouldBe(["stop|1|False", "stop|2|False"]);
    }

    [Fact]
    public void A_limit_met_while_settling_stops_the_mount()
    {
        using var h = German();
        h.Layer.SlewSettleTime = TimeSpan.FromSeconds(100);
        Stand(h, Up(h, 10.0 / 15));
        using var failing = FailTheLog(h);

        var slew = h.Layer.SlewToCoordinatesAsync(At(h, 11.9 / 15));
        SpinWait.SpinUntil(() => slew.IsCompleted, Limit).ShouldBeTrue("the slew did not end");

        (h.Layer.Slewing, h.Layer.Tracking).ShouldBe((false, false));
        h.Faults.ShouldBe([Passed]);
        h.Link.SentSoFar().Where(c => c.StartsWith("stop|", StringComparison.Ordinal)).TakeLast(2)
            .ShouldBe(["stop|1|False", "stop|2|False"]);
        var at = h.Position();
        h.Clock.Advance(60);
        h.Position().ShouldBe(at);
    }
}
