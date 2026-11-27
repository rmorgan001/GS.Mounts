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
using GS.Mounts.Abstractions.Timing;
using GS.Mounts.LocalServer.Hosting;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>Object counting, collection and when to exit (spec section 11.5).</summary>
public sealed class ServerLifetimeTests
{
    private sealed class Clock : IMountClock
    {
        private long _ticks = 1;

        public long TimestampFrequency => TimeSpan.TicksPerSecond;
        public long GetTimestamp() => _ticks;
        public TimeSpan GetElapsedTime(long start, long end) => TimeSpan.FromTicks(end - start);
        public DateTime ToUtc(long timestamp) => new(timestamp, DateTimeKind.Utc);
        public void Advance(double seconds) => _ticks += TimeSpan.FromSeconds(seconds).Ticks;
    }

    private readonly Clock _clock = new();
    private bool _pulsing;
    private long? _uiActive;
    private int _collections;

    private ServerLifetime Lifetime(bool byCom = true) =>
        new(_clock, byCom, () => _pulsing, () => _uiActive, () => _collections++);

    private bool Exiting(ServerLifetime lifetime) => lifetime.ShutdownRequested.IsSet;

    [Fact]
    public void Each_object_gets_its_own_instance_id()
    {
        using var lifetime = Lifetime();

        var first = lifetime.ObjectCreated();
        var second = lifetime.ObjectCreated();

        second.ShouldNotBe(first);
        lifetime.Objects.ShouldBe(2);
    }

    [Fact]
    public void A_server_started_by_COM_exits_when_the_last_object_goes()
    {
        using var lifetime = Lifetime();
        lifetime.ObjectCreated();
        lifetime.ObjectCreated();

        lifetime.ObjectReleased();
        Exiting(lifetime).ShouldBeFalse();
        lifetime.ObjectReleased();

        Exiting(lifetime).ShouldBeTrue();
    }

    [Fact]
    public void A_server_started_by_hand_stays()
    {
        using var lifetime = Lifetime(byCom: false);
        lifetime.ObjectCreated();

        lifetime.ObjectReleased();
        lifetime.CheckExit();

        Exiting(lifetime).ShouldBeFalse();
    }

    [Fact]
    public void A_lock_holds_the_server()
    {
        using var lifetime = Lifetime();
        lifetime.ObjectCreated();
        lifetime.Lock(true);
        lifetime.ObjectReleased();
        Exiting(lifetime).ShouldBeFalse();

        lifetime.Lock(false);

        Exiting(lifetime).ShouldBeTrue();
    }

    [Fact]
    public void A_recently_used_user_interface_holds_the_server_until_checked_again()
    {
        using var lifetime = Lifetime();
        lifetime.ObjectCreated();
        _uiActive = _clock.GetTimestamp();
        lifetime.ObjectReleased();
        _clock.Advance(29);
        lifetime.CheckExit();
        Exiting(lifetime).ShouldBeFalse();

        _clock.Advance(2);
        lifetime.CheckExit();

        Exiting(lifetime).ShouldBeTrue();
    }

    // The periodic check must not end a server COM has only just started, before its first object exists.
    [Fact]
    public void A_server_that_has_yet_to_be_used_waits_thirty_seconds()
    {
        using var lifetime = Lifetime();
        lifetime.CheckExit();
        Exiting(lifetime).ShouldBeFalse();

        _clock.Advance(31);
        lifetime.CheckExit();

        Exiting(lifetime).ShouldBeTrue();
    }

    [Fact]
    public void Collects_only_while_objects_exist_none_is_new_and_no_pulse_runs()
    {
        using var lifetime = Lifetime();
        lifetime.CollectIfQuiet();
        _collections.ShouldBe(0); // no objects

        lifetime.ObjectCreated();
        _clock.Advance(4);
        lifetime.CollectIfQuiet();
        _collections.ShouldBe(0); // too new

        _clock.Advance(2);
        _pulsing = true;
        lifetime.CollectIfQuiet();
        _collections.ShouldBe(0); // a pulse

        _pulsing = false;
        lifetime.CollectIfQuiet();
        _collections.ShouldBe(1);
    }

    [Fact]
    public void Shutdown_can_be_asked_for()
    {
        using var lifetime = Lifetime(byCom: false);

        lifetime.RequestShutdown();

        Exiting(lifetime).ShouldBeTrue();
    }
}
