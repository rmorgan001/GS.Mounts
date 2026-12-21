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
using GS.Mounts.Abstractions.Health;
using GS.Mounts.Infrastructure.Health;
using GS.Mounts.LocalServer.Sessions;
using GS.Mounts.LocalServer.Web;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>What each slot's health did since it was last acknowledged, as the Overview gets it.</summary>
public sealed class SlotEpisodeTests : IDisposable
{
    private readonly SessionHarness _h = new();
    private readonly HealthEpisodeLog _episodes = new(TimeProvider.System);

    public void Dispose() => _h.Dispose();

    [Fact]
    public void A_slot_with_nothing_to_report_has_no_episodes()
    {
        using var slots = new SlotManager(_h.Services with { Episodes = _episodes });
        var directory = new SlotDirectory(slots, _h.Settings);

        directory.Overview().ShouldAllBe(row => row.Episodes == null);
    }

    [Fact]
    public void A_failed_connection_is_one_red_episode_on_the_overview()
    {
        var factory = new Unplugged(_h) { Gone = true };
        using var slots = new SlotManager(_h.Services with { Drivers = [factory], Episodes = _episodes });
        Should.Throw<Exception>(() => slots[1].Connect(1));
        ((MountHealthService)slots[1].Health).Evaluate();

        var row = new SlotDirectory(slots, _h.Settings).Overview().Single(r => r.Slot == 1);

        var e = row.Episodes.ShouldNotBeNull();
        (e.Count, e.Worst).ShouldBe((1, OverallHealth.Red));
    }

    [Fact]
    public void Acknowledging_clears_the_slot_for_every_viewer()
    {
        var factory = new Unplugged(_h) { Gone = true };
        using var slots = new SlotManager(_h.Services with { Drivers = [factory], Episodes = _episodes });
        Should.Throw<Exception>(() => slots[1].Connect(1));
        ((MountHealthService)slots[1].Health).Evaluate();
        var one = new SlotDirectory(slots, _h.Settings);
        var other = new SlotDirectory(slots, _h.Settings);

        one.AcknowledgeEpisodes(1);

        other.Overview().Single(r => r.Slot == 1).Episodes.ShouldBeNull();
    }

    [Fact]
    public void Without_a_log_the_overview_has_no_episodes_and_acknowledging_does_nothing()
    {
        using var slots = new SlotManager(_h.Services);
        var directory = new SlotDirectory(slots, _h.Settings);

        directory.AcknowledgeEpisodes(1);

        directory.Overview().ShouldAllBe(row => row.Episodes == null);
    }
}
