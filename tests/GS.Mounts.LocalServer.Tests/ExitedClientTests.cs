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

/// <summary>
/// A program that is ended by force is a client no longer: Windows takes minutes to give up its objects, and until then
/// the count kept the mount connected.
/// </summary>
public sealed class ExitedClientTests : IDisposable
{
    private readonly SessionHarness _h = new(withAlerts: true);
    private readonly ServerLifetime _lifetime;
    private readonly List<Telescope1> _programs = [];

    public ExitedClientTests() => _lifetime = new ServerLifetime(_h.Clock, false, () => false, () => null, () => { });

    public void Dispose()
    {
        _lifetime.Dispose();
        _h.Dispose();
    }

    private MountSession Session => _h.Session(1);

    private void Card(bool on) => _h.Configure(1, s => s with { Watchdog = new WatchdogSettings { On = on } });

    // A telescope object of a program of its own, connected. Kept, so that no collection releases it for the test.
    private Telescope1 Program(int pid, string name)
    {
        _h.Processes.Add(new ProcessIdentity(pid, name, 9));
        var context = new ComContext(_lifetime, _h.Slots, _h.Monitor, _h.Settings, _h.Clock, _h.Processes, () => pid);
        var telescope = new Telescope1(context) { Connected = true };
        _programs.Add(telescope);
        return telescope;
    }

    private bool Logged(string part) => _h.Monitor.Entries.Any(e => e.Message.Contains(part, StringComparison.Ordinal));

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_killed_program_leaves_the_count_and_the_mount_stays_for_the_others(bool cardOn)
    {
        Card(cardOn);
        var nina = Program(555, "NINA");
        var phd = Program(556, "PHD2");

        _h.Processes.Exit(555);

        SessionHarness.Until(() => !Session.Clients.Contains(nina.InstanceId), "the killed program to be dropped");
        SessionHarness.Until(() => Logged($"Client {nina.InstanceId} was lost: 1 still connected"), "the line for it");
        phd.Connected.ShouldBeTrue();
        Session.IsOpen.ShouldBeTrue();
    }

    // With the card on, a mount left tracking is kept for the watchdog to park; with it off there is nothing to keep
    // it for.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_last_program_killed_leaves_a_tracking_mount_to_the_watchdog_or_closes_it(bool cardOn)
    {
        Card(cardOn);
        var nina = Program(555, "NINA");
        if (nina.AtPark) nina.Unpark();
        nina.Tracking = true;

        _h.Processes.Exit(555);

        SessionHarness.Until(() => Session.Clients.Count == 0, "the killed program to be dropped");
        if (cardOn)
        {
            SessionHarness.Until(() => Logged("left open for the watchdog"), "the mount to be kept");
            Session.IsOpen.ShouldBeTrue();
            Session.Mount.Layer.Tracking.ShouldBeTrue();
        }
        else
            SessionHarness.Until(() => !Session.IsOpen, "the mount to close");
    }
}
