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
using System.Diagnostics;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Timing;

namespace GS.Mounts.Infrastructure.Logging;

/// <summary>
/// Passes errors and warnings written to <see cref="Trace"/> to the monitor. The same words are passed on at most
/// once a minute, as a poll that fails does so many times a second.
/// </summary>
public sealed class MonitorTraceListener(IMonitor monitor, IMountClock clock) : TraceListener
{
    private static readonly TimeSpan Again = TimeSpan.FromMinutes(1);
    private const int MostRemembered = 200;
    private static readonly System.Text.RegularExpressions.Regex RequestNumber = new(@"\bRequest \d+\b");
    private readonly Dictionary<string, long> _passed = [];

    public override void TraceEvent(
        TraceEventCache? eventCache, string source, TraceEventType eventType, int id, string? message) =>
        Pass(eventType, message);

    public override void TraceEvent(
        TraceEventCache? eventCache, string source, TraceEventType eventType, int id, string? format,
        params object?[]? args) =>
        Pass(eventType, args is null || format is null
            ? format
            : string.Format(System.Globalization.CultureInfo.InvariantCulture, format, args));

    // Plain writes are not errors.
    public override void Write(string? message) { }

    public override void WriteLine(string? message) { }

    private void Pass(TraceEventType type, string? message)
    {
        if (type > TraceEventType.Warning || string.IsNullOrEmpty(message)) return;
        // The monitor's own failures would come straight back to it.
        if (message.StartsWith("Monitor: ", StringComparison.Ordinal)) return;
        var now = clock.GetTimestamp();
        // A mount's failure names its request, which differs every time.
        var same = RequestNumber.Replace(message, "Request #");
        lock (_passed)
        {
            if (_passed.TryGetValue(same, out var last) && clock.GetElapsedTime(last, now) < Again) return;
            if (_passed.Count >= MostRemembered) _passed.Clear();
            _passed[same] = now;
        }
        monitor.Log(MonitorDevice.Server, MonitorCategory.Server,
            type == TraceEventType.Warning ? MonitorType.Warning : MonitorType.Error, 0, message);
    }
}
