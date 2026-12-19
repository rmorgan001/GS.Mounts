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
using GS.Mounts.Abstractions.Timing;
using Microsoft.AspNetCore.Components.Server.Circuits;

namespace GS.Mounts.LocalServer.Web;

/// <summary>
/// Knows when a browser was last on the user interface, so that a server COM started stays while one is
/// (spec section 11.5).
/// </summary>
public sealed class CircuitTracker(IMountClock clock, IMonitor? monitor = null) : CircuitHandler
{
    private readonly Lock _gate = new();
    private int _open;
    private long? _closed;

    /// <summary>Clock timestamp of the last activity: now while a browser is connected; null if none ever was.</summary>
    public long? LastActivity
    {
        get { lock (_gate) return _open > 0 ? clock.GetTimestamp() : _closed; }
    }

    /// <summary>A browser or the window is on the pages now.</summary>
    public bool AnyOpen
    {
        get { lock (_gate) return _open > 0; }
    }

    private int Open()
    {
        lock (_gate) return _open;
    }

    public void Opened()
    {
        lock (_gate) _open++;
    }

    public void Closed()
    {
        lock (_gate)
        {
            _open--;
            _closed = clock.GetTimestamp();
        }
    }

    public override Task OnConnectionUpAsync(Circuit circuit, CancellationToken cancellationToken)
    {
        Opened();
        UiLog.Data(monitor, 0, "BrowserConnected", Open().ToString(System.Globalization.CultureInfo.InvariantCulture));
        return Task.CompletedTask;
    }

    public override Task OnConnectionDownAsync(Circuit circuit, CancellationToken cancellationToken)
    {
        Closed();
        UiLog.Data(monitor, 0, "BrowserDisconnected", Open().ToString(System.Globalization.CultureInfo.InvariantCulture));
        return Task.CompletedTask;
    }
}
