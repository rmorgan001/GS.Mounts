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
using GS.Mounts.Abstractions;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;

using GS.Mounts.Abstractions.Sites;
using GS.Mounts.Infrastructure.PointingModel;

namespace GS.Mounts.LocalServer.Sessions;

/// <summary>The six sessions. They share nothing that one slot could hold up another with.</summary>
public sealed class SlotManager : IDisposable
{
    // Longer than any stop takes: past this a caller stops waiting.
    private static readonly TimeSpan LongestStop = TimeSpan.FromSeconds(15);

    private readonly MountSession[] _sessions;
    private readonly IMonitor _monitor;

    private readonly ISettingsService _settings;
    private readonly ISiteManager _sites;
    private readonly SessionServices _services;

    public SlotManager(SessionServices services)
    {
        _sessions =
        [
            .. Enumerable.Range(1, SlotSettings.SlotCount).Select(slot => new MountSession(slot, services))
        ];
        _services = services;
        _monitor = services.Monitor;
        _settings = services.Settings;
        _settings.WatchSessions(slot => this[slot].IsRunning);
        _settings.SlotChanged += OnSlotChanged;
        _settings.ServerChanged += OnServerChanged;
        _sites = services.Sites;
        _sites.Changed += OnSiteChanged;
        // Kept from the start, so that the history is whole when first looked at.
        foreach (var session in _sessions) _ = session.Health;
    }

    private void OnSlotChanged(object? sender, int slot) => this[slot].ApplySettings();

    // The server's pointing model switch takes effect at once on every connected mount.
    private void OnServerChanged(object? sender, EventArgs e)
    {
        foreach (var session in _sessions.Where(s => s.IsOpen)) session.ApplySettings();
    }

    private void OnSiteChanged(object? sender, SiteChange change)
    {
        foreach (var slot in _sites.SlotsUsing(change.Id)) this[slot].ApplySettings();
    }

    public IReadOnlyList<MountSession> Sessions => _sessions;

    /// <summary>
    /// Delete all points (pointing model spec section 11.4): moves every slot's model files to deleted\. A model that runs is stopped
    /// first and starts again, from nothing, afterwards.
    /// </summary>
    /// <returns>How many mounts' files were moved.</returns>
    /// <exception cref="IOException">Files could not be moved.</exception>
    public int DeletePointingModels()
    {
        if (_services.PointingModelFolder is not { } folder) return 0;
        lock (_pointingDeleting)
        {
            foreach (var session in _sessions) session.StopPointingModel();
            try
            {
                return PointingModelFolders.DeleteAll(folder, DateTimeOffset.Now);
            }
            finally
            {
                foreach (var session in _sessions) session.RestartPointingModel();
            }
        }
    }

    private readonly object _pointingDeleting = new();

    /// <summary>The serial port a connection with these settings would use now.</summary>
    public string? SerialPortOf(Abstractions.Settings.TransportSettings transport) => _services.SerialPortOf(transport);

    /// <summary>Whether a driver's mount is reached through a port; one not installed is taken to be.</summary>
    public bool UsesPort(string? driverId) =>
        _services.Drivers.FirstOrDefault(d => d.DriverId == driverId)?.UsesPort ?? true;

    /// <summary>The session of a slot, numbered from 1.</summary>
    public MountSession this[int slot] => slot is >= 1 and <= SlotSettings.SlotCount
        ? _sessions[slot - 1]
        : throw new ArgumentOutOfRangeException(nameof(slot), slot, $"Slots are numbered 1 to {SlotSettings.SlotCount}");

    /// <summary>A mount is open on some slot.</summary>
    public bool AnyOpen => _sessions.Any(session => session.IsOpen);

    /// <summary>A guide pulse is being carried out on some slot.</summary>
    public bool AnyPulseActive => _sessions.Any(session => session.IsPulseGuiding);

    /// <summary>STOP ALL: every slot at once, so that none waits for another.</summary>
    public void EmergencyStopAll() => OnEverySlot("Stopping", session => session.EmergencyStop());

    /// <summary>Every slot at once stops its mount and stops taking commands.</summary>
    public void SuspendAll() => OnEverySlot("Suspending", session => session.Suspend());

    // A thread each, so that no slot waits for another, nothing depends on the thread pool, and one that fails
    // spares none. Waits for them all, up to a limit that no stop should come near.
    private void OnEverySlot(string what, Action<MountSession> action)
    {
        var threads = _sessions.Select(session => new Thread(() =>
        {
            try
            {
                action(session);
            }
            catch (Exception e)
            {
                _monitor.Log(MonitorDevice.Server, MonitorCategory.Server, MonitorType.Error, session.Slot,
                    $"{what} {SlotLabel.ChooserName(session.Slot)}: {e.Message}");
            }
        }) { IsBackground = true }).ToArray();
        foreach (var thread in threads) thread.Start();
        var limit = System.Diagnostics.Stopwatch.StartNew();
        foreach (var thread in threads)
        {
            var left = LongestStop - limit.Elapsed;
            if (left > TimeSpan.Zero) thread.Join(left);
        }
    }

    /// <summary>Begins reconnecting every slot after sleep, without waiting.</summary>
    public void ResumeAll()
    {
        foreach (var session in _sessions) session.ResumeAsync();
    }

    /// <summary>
    /// Stops every mount as the process ends. Each slot has a thread of its own, so that none waits for another
    /// and nothing depends on the thread pool.
    /// </summary>
    public void EmergencyShutdownAll(TimeSpan deadline)
    {
        var threads = _sessions.Where(s => s.IsOpen).Select(session => new Thread(() =>
        {
            try
            {
                session.EmergencyShutdown(deadline);
            }
            catch (Exception e)
            {
                System.Diagnostics.Trace.TraceError("Stopping mount {0}: {1}", session.Slot, e.Message);
            }
        }) { IsBackground = true }).ToArray();
        foreach (var thread in threads) thread.Start();
        var limit = System.Diagnostics.Stopwatch.StartNew();
        foreach (var thread in threads)
        {
            var left = deadline * 2 - limit.Elapsed;
            if (left > TimeSpan.Zero) thread.Join(left);
        }
    }

    public void Dispose()
    {
        _settings.SlotChanged -= OnSlotChanged;
        _settings.ServerChanged -= OnServerChanged;
        _sites.Changed -= OnSiteChanged;
        Parallel.ForEach(_sessions, session => session.Dispose());
    }
}
