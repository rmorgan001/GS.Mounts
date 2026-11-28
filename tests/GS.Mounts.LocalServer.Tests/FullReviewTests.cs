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
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>Faults found by reading the whole codebase.</summary>
public sealed class FullReviewTests : IDisposable
{
    private readonly SessionHarness _h = new();

    public void Dispose() => _h.Dispose();

    // The settings, with something else saved just before the first change laid over a slot.
    private sealed class Meanwhile(ISettingsService inner, Action first) : ISettingsService
    {
        private Action? _first = first;

        public ServerSettings Server => inner.Server;
        public string? Warning => inner.Warning;
        public bool IsReadOnly => inner.IsReadOnly;

        public event EventHandler<int>? SlotChanged
        {
            add => inner.SlotChanged += value;
            remove => inner.SlotChanged -= value;
        }

        public event EventHandler? ServerChanged
        {
            add => inner.ServerChanged += value;
            remove => inner.ServerChanged -= value;
        }

        public SlotSettings GetSlot(int slot) => inner.GetSlot(slot);

        public void UpdateSlot(int slot, SlotSettings settings) => inner.UpdateSlot(slot, settings);

        public SlotSettings UpdateSlot(int slot, Func<SlotSettings, SlotSettings> change)
        {
            Interlocked.Exchange(ref _first, null)?.Invoke();
            return inner.UpdateSlot(slot, change);
        }

        public void UpdateServer(ServerSettings settings) => inner.UpdateServer(settings);

        public void WatchSessions(Func<int, bool> isRunning) => inner.WatchSessions(isRunning);
    }

    [Fact]
    public void A_site_value_written_meanwhile_stays_when_a_client_writes_another()
    {
        var settings = new Meanwhile(_h.Settings, () => _h.Settings.UpdateSlot(
            1, s => s with { Site = SlotSite.Of(s.Site!.Custom! with { LongitudeDeg = 12 }) }));
        using var lifetime = new ServerLifetime(_h.Clock, false, () => false, () => null, () => { });
        var telescope = new Telescope1(
            new ComContext(lifetime, _h.Slots, _h.Monitor, settings, _h.Clock) { Sites = _h.Sites })
        {
            Connected = true
        };

        telescope.SiteLatitude = 40;

        var site = _h.Settings.GetSlot(1).Site!.Custom!;
        (site.LatitudeDeg, site.LongitudeDeg).ShouldBe((40, 12));
        telescope.Connected = false;
    }
}
