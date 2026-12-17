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
using GS.Mounts.LocalServer.Hosting;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>A server COM started is not ended while a mount is open (a lost client's mount is left for the watchdog).</summary>
public sealed class ServerLifetimeOpenMountTests : IDisposable
{
    private readonly SessionHarness _h = new();
    private bool _open;

    public void Dispose() => _h.Dispose();

    private ServerLifetime Lifetime() =>
        new(_h.Clock, true, () => false, () => null, () => { }, () => _open);

    [Fact]
    public void An_unused_server_with_a_mount_open_does_not_exit()
    {
        using var lifetime = Lifetime();
        _open = true;
        lifetime.ObjectCreated();

        lifetime.ObjectReleased();
        lifetime.CheckExit();

        lifetime.ShutdownRequested.IsSet.ShouldBeFalse();
    }

    [Fact]
    public void It_exits_at_the_next_check_once_the_mount_is_closed()
    {
        using var lifetime = Lifetime();
        _open = true;
        lifetime.ObjectCreated();
        lifetime.ObjectReleased();

        _open = false;
        lifetime.CheckExit();

        lifetime.ShutdownRequested.IsSet.ShouldBeTrue();
    }

    [Fact]
    public void A_shutdown_asked_for_goes_ahead_with_a_mount_open()
    {
        using var lifetime = Lifetime();
        _open = true;

        lifetime.RequestShutdown();

        lifetime.ConfirmShutdown().ShouldBeTrue();
    }
}
