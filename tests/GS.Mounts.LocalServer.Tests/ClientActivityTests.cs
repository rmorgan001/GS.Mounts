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
using ASCOM.DeviceInterface;
using GS.Mounts.LocalServer.Com;
using GS.Mounts.LocalServer.Hosting;
using GS.Mounts.LocalServer.Sessions;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>What the registry knows of each client's calls, for the watchdog (docs/specs/client-watchdog.md).</summary>
public sealed class ClientActivityTests : IDisposable
{
    private readonly ConnectionRegistry _registry = new();
    private readonly SessionHarness _h = new();
    private readonly ServerLifetime _lifetime;
    private readonly ComContext _context;

    public ClientActivityTests()
    {
        _lifetime = new ServerLifetime(_h.Clock, false, () => false, () => null, () => { });
        _context = new ComContext(_lifetime, _h.Slots, _h.Monitor, _h.Settings, _h.Clock);
        // Off until the owner turns it on, so the tests that need stamps turn it on.
        _h.Configure(1, c => c with { Watchdog = new Abstractions.Settings.WatchdogSettings { On = true } });
    }

    public void Dispose()
    {
        _lifetime.Dispose();
        _h.Dispose();
    }

    [Fact]
    public void Nothing_is_known_to_start_with()
    {
        _registry.AnyCall.ShouldBeFalse();
        _registry.NewestCall.ShouldBeNull();
        _registry.LastCall(5).ShouldBeNull();
        _registry.InCall(5).ShouldBeFalse();
        _registry.Snapshot().ShouldBeEmpty();
    }

    [Fact]
    public void A_touch_stamps_its_client_and_the_newest()
    {
        _registry.Touch(5, 100);
        _registry.Touch(6, 250);

        _registry.LastCall(5).ShouldBe(100);
        _registry.LastCall(6).ShouldBe(250);
        _registry.NewestCall.ShouldBe(250);
        _registry.AnyCall.ShouldBeTrue();
    }

    [Fact]
    public void A_call_in_progress_is_in_call_until_it_returns()
    {
        _registry.Enter(5, 100);
        _registry.InCall(5).ShouldBeTrue();
        _registry.Snapshot().Single().InCall.ShouldBeTrue();

        _registry.Leave(5, 400);

        _registry.InCall(5).ShouldBeFalse();
        _registry.LastCall(5).ShouldBe(400);
    }

    [Fact]
    public void Two_calls_at_once_are_in_call_until_both_return()
    {
        _registry.Enter(5, 100);
        _registry.Enter(5, 110);
        _registry.Leave(5, 120);
        _registry.InCall(5).ShouldBeTrue();
        _registry.Leave(5, 130);
        _registry.InCall(5).ShouldBeFalse();
    }

    [Fact]
    public void Removing_a_client_forgets_its_stamp_but_not_that_a_call_was_made()
    {
        _registry.Add(5);
        _registry.Touch(5, 100);

        _registry.Remove(5);

        _registry.LastCall(5).ShouldBeNull();
        _registry.AnyCall.ShouldBeTrue();
    }

    [Fact]
    public void Clearing_forgets_every_client()
    {
        _registry.Touch(5, 100);
        _registry.Touch(6, 100);

        _registry.Clear();

        _registry.Snapshot().ShouldBeEmpty();
    }

    [Fact]
    public void Clearing_also_forgets_that_a_call_was_made()
    {
        _registry.Touch(5, 100);

        _registry.Clear();

        _registry.AnyCall.ShouldBeFalse();
        _registry.NewestCall.ShouldBeNull();
    }

    [Fact]
    public void Any_call_in_progress_is_seen()
    {
        _registry.AnyInCall.ShouldBeFalse();
        _registry.Enter(5, 100);
        _registry.AnyInCall.ShouldBeTrue();
        _registry.Leave(5, 200);
        _registry.AnyInCall.ShouldBeFalse();
    }

    [Fact]
    public void Reset_forgets_that_any_call_was_made()
    {
        _registry.Touch(5, 100);

        _registry.Reset();

        _registry.AnyCall.ShouldBeFalse();
        _registry.NewestCall.ShouldBeNull();
    }

    [Fact]
    public void Nothing_is_kept_while_disabled()
    {
        _registry.Touch(5, 100);
        _registry.Enabled = false;

        _registry.Touch(6, 200);
        _registry.Enter(6, 210);

        _registry.Snapshot().ShouldBeEmpty();
        _registry.AnyCall.ShouldBeFalse();
        _registry.NewestCall.ShouldBeNull();
        _registry.InCall(6).ShouldBeFalse();
    }

    [Fact]
    public void The_web_ui_and_other_non_COM_ids_are_not_kept()
    {
        _registry.Touch(-1, 100);
        _registry.Touch(0, 100);

        _registry.Snapshot().ShouldBeEmpty();
    }

    [Fact]
    public void Touching_a_known_client_allocates_nothing()
    {
        _registry.Touch(5, 1);
        var before = GC.GetAllocatedBytesForCurrentThread();

        for (var i = 0; i < 100_000; i++)
        {
            _registry.Enter(5, i);
            _registry.Leave(5, i);
            _registry.Touch(5, i);
        }

        GC.GetAllocatedBytesForCurrentThread().ShouldBe(before);
    }

    [Fact]
    public void A_COM_call_stamps_its_client()
    {
        var telescope = new Telescope1(_context);
        _ = telescope.Name;

        var session = _h.Session(1);
        session.Clients.LastCall(telescope.InstanceId).ShouldNotBeNull();
        session.Clients.InCall(telescope.InstanceId).ShouldBeFalse();
        GC.KeepAlive(telescope);
    }

    [Fact]
    public void A_COM_call_that_fails_still_leaves()
    {
        var telescope = new Telescope1(_context);

        Should.Throw<Exception>(() => _ = ((ITelescopeV4)telescope).RightAscension);

        var session = _h.Session(1);
        session.Clients.LastCall(telescope.InstanceId).ShouldNotBeNull();
        session.Clients.InCall(telescope.InstanceId).ShouldBeFalse();
        GC.KeepAlive(telescope);
    }

    [Fact]
    public void A_slot_with_the_watchdog_off_keeps_no_stamps()
    {
        _h.Configure(1, s => s with { Watchdog = new() { On = false } });
        var telescope = new Telescope1(_context);
        telescope.Connected = true;
        _ = telescope.Name;

        _h.Session(1).Clients.Snapshot().ShouldBeEmpty();
        GC.KeepAlive(telescope);
    }
}
