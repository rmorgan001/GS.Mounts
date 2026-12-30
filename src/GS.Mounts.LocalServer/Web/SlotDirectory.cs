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
using GS.Mounts.Abstractions;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Pointing;
using GS.Mounts.LocalServer.Sessions;

namespace GS.Mounts.LocalServer.Web;

/// <summary>The slots as the user interface sees them, from settings and the latest snapshots.</summary>
public sealed class SlotDirectory(
    SlotManager slots, ISettingsService settings, PulseHistory? pulses = null,
    Abstractions.Sites.ISiteManager? sites = null, Abstractions.Monitoring.IMonitor? monitor = null)
    : ISlotDirectory
{
    private readonly PulseHistory _pulses = pulses ?? new PulseHistory();

    public IMountPanel Panel(int slot) => new MountPanel(slots[slot], settings, _pulses, sites, monitor);

    public IMountPanel PhonePanel(int slot) =>
        new MountPanel(slots[slot], settings, _pulses, sites, monitor, MountPanel.PhoneClient, Caller.Phone);

    public IMountPanel GamepadPanel(int slot) =>
        new MountPanel(slots[slot], settings, _pulses, sites, monitor, caller: Caller.Gamepad);

    public string? Warning
    {
        get
        {
            var gone = sites is null
                ? []
                : slots.Sessions.Select(s => settings.GetSlot(s.Slot))
                    .Where(s => s.Site is { Mode: SiteMode.Linked } && sites.Resolve(s.Site) is null)
                    .Select(s => $"{SlotLabel.ChooserName(s.Slot)}'s site no longer exists; choose a site in its setup.");
            var all = new[] { settings.Warning, sites?.Warning }.OfType<string>().Concat(gone).ToList();
            return all.Count == 0 ? null : string.Join(" ", all);
        }
    }

    public IReadOnlyList<SlotOverview> Overview() => [.. slots.Sessions.Select(Row)];

    public MountHealthDetail Health(int slot)
    {
        var health = slots[slot].Health;
        return new MountHealthDetail(health.Current, health.History);
    }

    public void ClearEpisodes(int slot) => slots[slot].ClearEpisodes();

    public void StopAll()
    {
        // Logged first: the stop is not held up by it, and a stop that fails part way is still on record.
        UiLog.Write(monitor, 0, "StopAllMounts");
        slots.EmergencyStopAll();
    }

    private SlotOverview Row(MountSession session)
    {
        var slot = settings.GetSlot(session.Slot);
        var port = !slots.UsesPort(slot.DriverId) ? null : slot.Transport?.Kind switch
        {
            TransportKind.Serial => slots.SerialPortOf(slot.Transport),
            TransportKind.Udp => slot.Transport.Udp?.Address,
            _ => null
        };
        var mount = session.ActiveOrNull;
        var health = session.Health.Current;
        var polls = mount?.State.Timing;
        var pollStatus = health.Checks
            .FirstOrDefault(c => c.Name == Infrastructure.Health.HealthCheckNames.PollRate)?.Status
            ?? Abstractions.Health.HealthStatus.Unknown;
        return new SlotOverview(
            session.Slot, slot.DisplayName, slot.IsConfigured ? slot.DriverId : null, port,
            mount?.Link.State ?? LinkState.Disconnected, session.ClientCount, mount?.State.PollsPerSecond,
            mount?.Layer.Fault, slot.ControlMode, health, session.OpenAlerts, polls?.AchievedMs, polls?.TargetMs,
            pollStatus, session.ComClientCount, session.Episodes,
            // Only while a model runs: reading it builds the whole card's state.
            mount?.PointingModel is null ? null : Panel(session.Slot).ReadPointingModel(),
            MountPanel.Watching(session.Watchdog?.Status(), mount is not null));
    }
}
