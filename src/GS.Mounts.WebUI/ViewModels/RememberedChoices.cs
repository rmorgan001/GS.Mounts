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

namespace GS.Mounts.WebUI.ViewModels;

/// <summary>
/// What a dialog remembers of the person's choice in the server's settings: the GPS port and the Cartes du Ciel address.
/// Each is saved and logged only when it changed.
/// </summary>
public static class RememberedChoices
{
    /// <summary>Remembers the GPS port, speed and wait.</summary>
    public static void Gps(ISettingsService settings, IMonitor? monitor, string port, int baud, int seconds)
    {
        var server = settings.Server;
        if (server.GpsPort == port && server.GpsBaud == baud && server.GpsTimeout == seconds) return;
        settings.UpdateServer(server with { GpsPort = port, GpsBaud = baud, GpsTimeout = seconds });
        UiLog.Write(monitor, 0, "RememberGpsPort", $"{port}|{baud}|{seconds}");
    }

    /// <summary>Remembers the address and port of Cartes du Ciel.</summary>
    public static void Cdc(ISettingsService settings, IMonitor? monitor, string address, int port)
    {
        var server = settings.Server;
        if (server.CdcAddress == address && server.CdcPort == port) return;
        settings.UpdateServer(server with { CdcAddress = address, CdcPort = port });
        UiLog.Write(monitor, 0, "RememberCdcAddress", $"{address}:{port}");
    }
}
