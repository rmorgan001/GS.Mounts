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
using System.ServiceProcess;
using GS.Mounts.Abstractions.Health;
using Microsoft.Win32;

namespace GS.Mounts.LocalServer.Health;

/// <summary>
/// Whether Windows has a source of time: its time service is not disabled, nor set to leave the clock alone. Whether
/// it is running now says nothing, as Windows starts it only when there is work for it. Read once a minute on a pool
/// thread, as asking can be slow.
/// </summary>
public sealed class WindowsClockSync : IClockSync, IDisposable
{
    private const string Parameters = @"SYSTEM\CurrentControlSet\Services\W32Time\Parameters";

    private static readonly TimeSpan Every = TimeSpan.FromSeconds(60);

    private readonly Timer _timer;
    // 0 unknown, 1 known, 2 none.
    private volatile int _state;

    public WindowsClockSync() => _timer = new Timer(_ => Read(), null, TimeSpan.Zero, Every);

    /// <inheritdoc />
    public bool? SourceKnown => _state switch { 1 => true, 2 => false, _ => null };

    public void Dispose() => _timer.Dispose();

    /// <summary>Synchronising is not switched off.</summary>
    /// <param name="start">How the time service is started.</param>
    /// <param name="type">Its Type parameter.</param>
    public static bool HasSource(ServiceStartMode start, string? type) =>
        start != ServiceStartMode.Disabled && !string.Equals(type, "NoSync", StringComparison.OrdinalIgnoreCase);

    private void Read()
    {
        try
        {
            using var service = new ServiceController("w32time");
            using var key = Registry.LocalMachine.OpenSubKey(Parameters);
            _state = HasSource(service.StartType, key?.GetValue("Type") as string) ? 1 : 2;
        }
        catch (Exception e)
        {
            // Not being able to ask says nothing of the clock.
            _state = 0;
            System.Diagnostics.Trace.TraceWarning("The time service could not be read: {0}", e.Message);
        }
    }
}
