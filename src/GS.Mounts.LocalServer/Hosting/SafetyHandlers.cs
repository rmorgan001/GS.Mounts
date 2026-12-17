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
using GS.Mounts.LocalServer.Sessions;

namespace GS.Mounts.LocalServer.Hosting;

/// <summary>What Windows and the process tell the server.</summary>
public interface ISystemEvents
{
    /// <summary>The process is about to end: sign-out, shutdown, a crash or a signal. Says which.</summary>
    event EventHandler<string>? Ending;

    event EventHandler? Suspending;

    event EventHandler? Resumed;
}

/// <summary>
/// Stops the mounts on every path the server can detect (spec section 15), as a motor controller carries on with
/// its last command if the computer goes away.
/// </summary>
public sealed class SafetyHandlers : IDisposable
{
    /// <summary>How long stopping a mount may take as the process ends.</summary>
    public static TimeSpan Deadline { get; } = TimeSpan.FromMilliseconds(500);

    private readonly ISystemEvents _events;
    private readonly SlotManager _slots;
    private readonly ServerLifetime _lifetime;
    private readonly IMonitor _monitor;

    private readonly IAlertService? _alerts;
    private readonly Action<Alert>? _crashed;

    public SafetyHandlers(ISystemEvents events, SlotManager slots, ServerLifetime lifetime, IMonitor monitor,
        IAlertService? alerts = null, Action<Alert>? crashed = null)
    {
        _alerts = alerts;
        _crashed = crashed;
        _events = events;
        _slots = slots;
        _lifetime = lifetime;
        _monitor = monitor;
        events.Ending += OnEnding;
        events.Suspending += OnSuspending;
        events.Resumed += OnResumed;
    }

    public void Dispose()
    {
        _events.Ending -= OnEnding;
        _events.Suspending -= OnSuspending;
        _events.Resumed -= OnResumed;
    }

    private void OnEnding(object? sender, string reason)
    {
        // The stops first: logging can wait, the mounts cannot.
        _slots.EmergencyShutdownAll(Deadline);
        Log(MonitorType.Warning, $"The process is ending ({reason}); the mounts were stopped");
        // A sign-out or shutdown asked for by someone is not a failure; a crash is.
        var stopped = _alerts?.Raise(AlertCatalog.EmergencyStop,
            reason.Contains("exception", StringComparison.OrdinalIgnoreCase)
                ? AlertSeverity.Critical
                : AlertSeverity.Warning,
            null, "Safety", $"The process is ending ({reason}); the mounts were stopped", lasting: false);
        // A crash ends the process before anything is closed.
        _alerts?.Save();
        // Told before the process is gone, which it may be at once.
        if (stopped is { Severity: AlertSeverity.Critical }) _crashed?.Invoke(stopped);
        _lifetime.RequestShutdown();
    }

    // A sleep not yet woken from.
    private int _asleep;

    private void OnSuspending(object? sender, EventArgs e)
    {
        Interlocked.Exchange(ref _asleep, 1);
        _slots.SuspendAll();
        if (_alerts is null) Log(MonitorType.Warning, "The computer is going to sleep; the mounts were stopped");
        else
            _alerts.Raise(AlertCatalog.ServerSleep, AlertSeverity.Warning, null, "Safety",
                "The computer is going to sleep; the mounts were stopped");
    }

    private void OnResumed(object? sender, EventArgs e)
    {
        // Windows sends two for a wake by a person.
        if (Interlocked.Exchange(ref _asleep, 0) == 0) return;
        const string woken = "The computer has woken; reconnecting. Tracking stays off until asked for";
        Log(MonitorType.Information, woken);
        _alerts?.Note(AlertCatalog.ServerWoke, AlertSeverity.Info, null, "Safety", woken);
        _alerts?.Resolve(AlertCatalog.ServerSleep);
        _slots.ResumeAll();
    }

    private void Log(MonitorType type, string message) =>
        _monitor.Log(MonitorDevice.Server, MonitorCategory.Server, type, 0, message);
}
