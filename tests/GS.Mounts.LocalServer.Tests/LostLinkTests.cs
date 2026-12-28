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
using GS.Mounts.Abstractions.Drivers;
using GS.Mounts.Abstractions.Link;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Timing;
using GS.Mounts.LocalServer.Sessions;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>A port that cannot be reopened after a serial fault (spec section 7.6).</summary>
public sealed class LostLinkTests : IDisposable
{
    private readonly SessionHarness _h = new();

    public void Dispose() => _h.Dispose();

    [Fact]
    [Trait("Category", "Slow")]
    public void Clients_are_disconnected_and_can_connect_again_later()
    {
        var factory = new Unplugged(_h);
        using var session = new MountSession(1, _h.Services with { Drivers = [factory] });
        session.Connect(1);
        session.Connect(2);

        factory.Gone = true;
        var faults = _h.Simulator.Faults(1);
        faults.DropSeconds = 3;
        faults.DropPercent = 100;

        SessionHarness.Until(() => !session.IsOpen, "the slot to disconnect", 30);
        session.IsConnected(1).ShouldBeFalse();
        // Nothing can be sent over a link that has been given up, and that it was lost has been said. The slot reads as
        // closed before the mount has been let go of, and the last stops would be tried while it is: it has been when
        // the log says so, which no wait of a length shows.
        SessionHarness.Until(
            () => _h.Monitor.Entries.Any(e => e.Message == "Disconnected"), "the mount to be let go of");
        _h.Monitor.Entries.ShouldNotContain(e => e.Message.Contains("sending the last stops"));
        session.IsConnected(2).ShouldBeFalse();
        Should.Throw<MountNotConnectedException>(() => _ = session.Mount);

        factory.Gone = false;
        // The simulated mount connected to now is a new one, with none of the old one's faults or silence.
        session.Connect(1);
        session.IsConnected(1).ShouldBeTrue();
        session.IsConnected(2).ShouldBeFalse();
    }

    [Fact]
    public void An_ordinary_disconnection_raises_no_warning()
    {
        var session = _h.Session();
        session.Connect(1);

        session.Disconnect(1);

        // A warning would come from a pool thread, set going by the link's thread as the link closed, and no wait of a
        // length shows that none is coming. The link is closed when the disconnection returns, so nothing more is set
        // going: when none of it is under way, whatever was to be said has been said.
        session.IsOpen.ShouldBeFalse();
        SessionHarness.Until(() => session.LinkWorkUnderWay == 0, "what the link's news started to finish");
        _h.Monitor.Entries.ShouldNotContain(e => e.Type == MonitorType.Warning || e.Type == MonitorType.Error);
    }
}
