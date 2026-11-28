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
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Setup;
using GS.Mounts.Abstractions.Timing;
using GS.Mounts.LocalServer.Hosting;
using GS.Mounts.LocalServer.Sessions;

namespace GS.Mounts.LocalServer.Com;

/// <summary>What every served object is given. COM objects hold nothing else but who they are (ADR rule 6).</summary>
public sealed record ComContext(
    ServerLifetime Lifetime, SlotManager Slots, IMonitor Monitor, ISettingsService Settings, IMountClock Clock)
{
    /// <summary>The saved observing sites, or null if there are none to link to.</summary>
    public Abstractions.Sites.ISiteManager? Sites { get; init; }

    /// <summary>Opens setup pages, or null if there is no user interface to show them.</summary>
    public ISetupCoordinator? Setup { get; init; }
}
