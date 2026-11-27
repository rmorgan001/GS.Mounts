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
using GS.Mounts.LocalServer.Sessions;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The computer is kept awake while a mount is connected, as GSServer does.</summary>
public sealed class KeepAwakeTests : IDisposable
{
    private sealed class Counter : IKeepAwake
    {
        private int _held;

        public int Held => Volatile.Read(ref _held);

        public IDisposable Hold(string reason)
        {
            Interlocked.Increment(ref _held);
            return new Release(this);
        }

        private sealed class Release(Counter counter) : IDisposable
        {
            public void Dispose() => Interlocked.Decrement(ref counter._held);
        }
    }

    private readonly SessionHarness _h = new();
    private readonly Counter _awake = new();

    public void Dispose() => _h.Dispose();

    private SlotManager Slots() => new(_h.Services with { KeepAwake = _awake });

    [Fact]
    public void Held_from_the_first_connection_to_the_last_disconnection()
    {
        using var slots = Slots();
        _awake.Held.ShouldBe(0);

        slots[1].Connect(1);
        slots[1].Connect(2);
        _awake.Held.ShouldBe(1);
        slots[1].Disconnect(1);
        _awake.Held.ShouldBe(1);
        slots[1].Disconnect(2);

        _awake.Held.ShouldBe(0);
    }

    [Fact]
    public void Not_held_after_a_failed_connection()
    {
        _h.Configure(1, s => s with { Site = null });
        using var slots = Slots();

        Should.Throw<Exception>(() => slots[1].Connect(1));

        _awake.Held.ShouldBe(0);
    }

    [Fact]
    public void Released_when_the_server_closes()
    {
        var slots = Slots();
        slots[1].Connect(1);

        slots.Dispose();

        _awake.Held.ShouldBe(0);
    }

    [Fact]
    public void Windows_accepts_the_request()
    {
        var awake = new WindowsKeepAwake();

        using var held = awake.Hold("GreenSwamp Mounts test");

        held.ShouldNotBeNull();
        Should.NotThrow(held.Dispose);
        Should.NotThrow(held.Dispose);
    }
}
