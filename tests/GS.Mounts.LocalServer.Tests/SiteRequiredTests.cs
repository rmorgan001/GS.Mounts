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
using GS.Mounts.Core.Domain;
using GS.Mounts.LocalServer.Sessions;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>A mount's hemisphere and its angles come from its site, so it is not connected without one.</summary>
public sealed class SiteRequiredTests : IDisposable
{
    private readonly SessionHarness _h = new();

    public void Dispose() => _h.Dispose();

    [Fact]
    public void A_mount_with_no_site_is_not_connected_and_says_why()
    {
        _h.Settings.Save(SessionHarness.Simulated(1) with { Site = null });

        var refused = Should.Throw<SlotNotConfiguredException>(() => _h.Slots[1].Connect(1));

        refused.Message.ShouldBe("GS Mount 1 has no site \u2014 choose a site in Setup");
        _h.Slots[1].ActiveOrNull.ShouldBeNull();
    }

    [Fact]
    public void A_mount_with_a_site_still_connects()
    {
        _h.Settings.Save(SessionHarness.Simulated(1));

        _h.Slots[1].Connect(1);

        _h.Slots[1].ActiveOrNull.ShouldNotBeNull();
    }
}
