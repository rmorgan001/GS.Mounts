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
using GS.Mounts.Abstractions.Link;
using GS.Mounts.Core.Domain;
using GS.Mounts.Infrastructure.Pulse;
using GS.Mounts.Infrastructure.Tests.Fakes;
using Shouldly;

namespace GS.Mounts.Infrastructure.Tests;

/// <summary>The pointing layer's view of the two pulse workers.</summary>
public sealed class PulseControlTests : IDisposable
{
    private readonly FakeClock _clock = new();
    private readonly FakePulseMount _mount;
    private readonly FakeWaiter _waiter;
    private readonly PulseWorker _ra;
    private readonly PulseWorker _dec;
    private readonly PulseControl _control;

    public PulseControlTests()
    {
        _mount = new(_clock);
        _waiter = new(_clock);
        _ra = Worker(Axis.Axis1);
        _dec = Worker(Axis.Axis2);
        _control = new PulseControl(_ra, _dec);
    }

    private PulseWorker Worker(Axis axis) =>
        new(axis, _mount, _mount, _clock, _waiter, _ => TimeSpan.Zero, () => 0.004);

    public void Dispose() => _control.Dispose();

    [Fact]
    public void Each_axis_has_its_own_worker()
    {
        _waiter.Hold();

        _control.Pulse(Axis.Axis2, 0.002, 1000);

        _control.IsPulsing(Axis.Axis2).ShouldBeTrue();
        _control.IsPulsing(Axis.Axis1).ShouldBeFalse();
        _dec.IsPulsing.ShouldBeTrue();
    }

    [Fact]
    public void Cancel_stops_the_axes_and_returns_when_the_pulses_have_ended()
    {
        _waiter.Hold();
        _control.Pulse(Axis.Axis1, 0.002, 1000);
        _control.Pulse(Axis.Axis2, 0.002, 1000);

        _control.Cancel();

        _control.IsPulsing(Axis.Axis1).ShouldBeFalse();
        _control.IsPulsing(Axis.Axis2).ShouldBeFalse();
        _mount.Calls.Count(c => c.StartsWith("stop")).ShouldBe(2);
        _mount.Calls.ShouldNotContain(c => c.StartsWith("restore"));
    }

    // The layer may be waiting in Cancel while a pulse fails, so the failure must not be reported on the
    // pulse thread, which would then wait for the layer.
    [Fact]
    public void A_fault_is_reported_away_from_the_pulse_thread()
    {
        // The start succeeds, then both attempts to restore fail.
        foreach (var status in new[] { ReplyStatus.Ok, ReplyStatus.NoReply, ReplyStatus.NoReply })
            _mount.Results.Enqueue(status);
        using var reported = new ManualResetEventSlim();
        // Not disposed: the handler may still be about to wait on it when the test ends, and what a pool thread
        // throws ends the whole test process.
        var release = new ManualResetEventSlim();
        string? thread = null;
        _control.Faulted += (_, _) =>
        {
            thread = Thread.CurrentThread.Name;
            reported.Set();
            // Held until the test lets go, well after it has given up waiting for the pulse thread.
            release.Wait(TimeSpan.FromSeconds(120));
        };

        _control.Pulse(Axis.Axis1, 0.002, 10);

        try
        {
            reported.Wait(TimeSpan.FromSeconds(30)).ShouldBeTrue();
            // The handler is still held: a pulse thread that waited for it would not be idle, however long it is given.
            _ra.Idle.Wait(TimeSpan.FromSeconds(30)).ShouldBeTrue("the pulse thread waited for the handler");
            thread.ShouldNotBe("Pulse-Axis1");
        }
        finally
        {
            release.Set();
        }
    }
}
