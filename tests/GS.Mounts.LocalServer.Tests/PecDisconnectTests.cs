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
using System.Text;
using GS.Mounts.Abstractions.Drivers;
using GS.Mounts.Abstractions.Link;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Timing;
using GS.Mounts.Drivers.SkyWatcher;
using GS.Mounts.Drivers.Tests.SkyWatcher;
using GS.Mounts.LocalServer.Sessions;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>A connection that ends while PEC is first looking at it.</summary>
public sealed class PecDisconnectTests : IDisposable
{
    private readonly SessionHarness _h = new();
    private readonly FakeSkyWatcher _fake = new();
    private readonly Listening _line;
    private readonly SlotManager _slots;

    public PecDisconnectTests()
    {
        _line = new Listening(_fake);
        _slots = new SlotManager(_h.Services with { Drivers = [.. _h.Services.Drivers, new Factory(_line)] });
    }

    public void Dispose()
    {
        _slots.Dispose();
        _h.Dispose();
    }

    [Fact]
    public void A_mount_that_has_gone_before_PEC_asks_about_its_worm_is_not_warned_about()
    {
        // The tab is off, so that PEC starts when it is asked for below and not at the connection.
        _h.Settings.Save(SessionHarness.Simulated(6) with { DriverId = "SkyWatcher", ShowPecTab = false });
        var session = _slots[6];
        session.Connect(1);
        var gone = new ManualResetEventSlim();
        // Whether the session was seen closed before the reply was let through. Noted on the link's thread, where a
        // failure would pass for a fault of the line, and judged below once that thread has said it is done.
        var closed = false;
        // The worm's steps are asked for by PEC alone, and nothing has asked for them yet. The voltage is not: the
        // connection asks for it at once and every ten seconds after, and that asking once passed for PEC's.
        string[] ofTheWorm = [":s1", ":X1000E"];
        bool OfTheWorm(string text) => ofTheWorm.Any(asked => text.StartsWith(asked, StringComparison.Ordinal));
        ofTheWorm.SelectMany(_fake.Commands).ShouldBeEmpty();
        // Set and read on the link's own thread, which sends one command at a time.
        var asking = false;
        // PEC has taken the mount and asks what it is, the controller's voltage with the rest: the mount goes just
        // then, and what comes back down the line is not an answer.
        _line.Asked = text =>
        {
            if (gone.IsSet) return;
            if (OfTheWorm(text)) asking = true;
            if (!asking || !text.StartsWith(":q1", StringComparison.Ordinal)) return;
            _ = session.DisconnectAsync(1);
            closed = SpinWait.SpinUntil(() => !session.IsOpen, TimeSpan.FromSeconds(30));
            _fake.Override[":q1"] = "=ZZZZZZ";
            gone.Set();
        };

        _ = session.Pec;

        // Longer than the wait for the session above, so that a session that never closes is what is told of.
        gone.Wait(TimeSpan.FromSeconds(90)).ShouldBeTrue("PEC was to ask about the worm, and the mount to go then");
        // Still open, the reply that is no answer would be a fault to warn of, and the test would show nothing.
        closed.ShouldBeTrue("the session was to be closed before the mount's reply came back");
        session.Disconnect(1);
        // Waits for the look that was under way: the state is read under the same lock.
        _ = session.Pec.Read();
        _h.Monitor.Entries.Where(e => e.Message.StartsWith("PEC")).ShouldBeEmpty();
    }

    // The fake controller, with word of what is about to reach it.
    private sealed class Listening(FakeSkyWatcher mount) : ITransport
    {
        /// <summary>Called with each command before the controller has it.</summary>
        public Action<string>? Asked { get; set; }

        public bool IsOpen => mount.IsOpen;
        public string Description => mount.Description;
        public string? ExclusiveKey => mount.ExclusiveKey;
        public int BytesToRead => mount.BytesToRead;
        public void Open() => mount.Open();
        public void Close() => mount.Close();
        public void Dispose() => mount.Dispose();
        public void DiscardInput() => mount.DiscardInput();
        public int Read(Span<byte> buffer, TimeSpan timeout) => mount.Read(buffer, timeout);

        public void Write(ReadOnlySpan<byte> data)
        {
            Asked?.Invoke(Encoding.ASCII.GetString(data).TrimEnd('\r'));
            mount.Write(data);
        }
    }

    private sealed class Factory(ITransport line) : IMountDriverFactory
    {
        private readonly SkyWatcherDriverFactory _real = new();
        public string DriverId => _real.DriverId;
        public IDriverSettingsDescriptor Settings => _real.Settings;
        public void Validate(SlotSettings slot) => _real.Validate(slot);

        public MountDevice Create(SlotSettings slot, IMountClock clock, IHighResolutionWaiter waiter) =>
            _real.Create(slot, clock, waiter) with { Transport = line };
    }
}
