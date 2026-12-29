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
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.LocalServer.Com;
using GS.Mounts.LocalServer.Hosting;
using GS.Mounts.LocalServer.Sessions;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>Which program a COM client is, found once on its first call (docs/specs/client-watchdog.md, Rule 3).</summary>
public sealed class ClientProcessIdentityTests : IDisposable
{
    private static readonly ProcessIdentity Nina = new(4321, "NINA", 777);

    private readonly SessionHarness _h = new();
    private readonly ServerLifetime _lifetime;
    private readonly FakeProcessTable _table = new();
    private int? _caller = 4321;

    public ClientProcessIdentityTests()
    {
        _lifetime = new ServerLifetime(_h.Clock, false, () => false, () => null, () => { });
        _table.Add(Nina);
    }

    public void Dispose()
    {
        GC.KeepAlive(_telescopes);
        _lifetime.Dispose();
        _h.Dispose();
    }

    // A telescope that is no longer referred to is collected, and its activity is forgotten with it: in a Release build
    // that may be in the middle of a test, after its last use there. So the class refers to them until it is over.
    private readonly List<Telescope1> _telescopes = [];

    private Telescope1 Client(bool watchProcesses = true)
    {
        _h.Configure(1, c => c with { Watchdog = new WatchdogSettings { On = true, WatchProcesses = watchProcesses } });
        _h.Session(1).Clients.WatchProcesses = watchProcesses;
        var context = new ComContext(_lifetime, _h.Slots, _h.Monitor, _h.Settings, _h.Clock, _table, () => _caller);
        var telescope = new Telescope1(context);
        _telescopes.Add(telescope);
        return telescope;
    }

    [Fact]
    public void The_registry_asks_for_an_identity_once_for_a_com_client_that_has_called()
    {
        var clients = new ConnectionRegistry { WatchProcesses = true };
        clients.NeedsIdentity(5).ShouldBeFalse("no entry yet");

        clients.Touch(5, 100);
        clients.NeedsIdentity(5).ShouldBeTrue();

        clients.SetIdentity(5, Nina);
        clients.NeedsIdentity(5).ShouldBeFalse();
        clients.Snapshot().Single().Identity.ShouldBe(Nina);
    }

    [Fact]
    public void A_failed_lookup_is_remembered_and_not_asked_again()
    {
        var clients = new ConnectionRegistry { WatchProcesses = true };
        clients.Touch(5, 100);

        clients.SetIdentity(5, null);

        clients.NeedsIdentity(5).ShouldBeFalse();
        var entry = clients.Snapshot().Single();
        (entry.Identity, entry.Unreadable).ShouldBe((null, true));
    }

    [Fact]
    public void The_web_pages_and_a_registry_that_does_not_watch_are_never_asked()
    {
        var off = new ConnectionRegistry();
        off.Touch(5, 100);
        off.NeedsIdentity(5).ShouldBeFalse();

        var on = new ConnectionRegistry { WatchProcesses = true };
        on.Touch(-1, 100);
        on.NeedsIdentity(-1).ShouldBeFalse();
    }

    [Fact]
    public void Forgetting_drops_the_activity_and_keeps_the_connection()
    {
        var clients = new ConnectionRegistry { WatchProcesses = true };
        clients.Add(5);
        clients.Touch(5, 100);
        clients.Enter(5, 120);

        clients.Forget(5).ShouldBeTrue();

        clients.Snapshot().ShouldBeEmpty();
        clients.InCall(5).ShouldBeFalse();
        clients.Contains(5).ShouldBeTrue();
        clients.Forget(5).ShouldBeFalse();
    }

    [Fact]
    public void Resetting_forgets_identities()
    {
        var clients = new ConnectionRegistry { WatchProcesses = true };
        clients.Touch(5, 100);
        clients.SetIdentity(5, Nina);

        clients.Reset();
        clients.Touch(5, 200);

        clients.NeedsIdentity(5).ShouldBeTrue();
    }

    [Fact]
    public void The_first_call_names_the_program_and_later_ones_do_not_look_again()
    {
        var telescope = Client();

        _ = telescope.Name;
        _ = telescope.Description;
        _ = telescope.Connected;

        _h.Session(1).Clients.Snapshot().Single().Identity.ShouldBe(Nina);
        _table.IdentifyCalls.ShouldBe(1);
    }

    [Fact]
    public void Watching_off_looks_at_nothing()
    {
        var telescope = Client(watchProcesses: false);

        _ = telescope.Name;

        _table.IdentifyCalls.ShouldBe(0);
        _h.Session(1).Clients.Snapshot().Single().Identity.ShouldBeNull();
        _h.Session(1).Clients.NeedsIdentity(telescope.InstanceId).ShouldBeFalse();
    }

    [Fact]
    public void A_caller_that_cannot_be_read_or_a_table_that_throws_does_not_fail_the_call()
    {
        _caller = null;
        var unreadable = Client();
        _ = unreadable.Name;
        _h.Session(1).Clients.Snapshot().Single().Unreadable.ShouldBeTrue();

        _caller = 4321;
        _table.Throw = true;
        var other = Client();
        Should.NotThrow(() => _ = other.Name);
    }
}
