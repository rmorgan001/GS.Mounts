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
using System.Globalization;
using GS.Mounts.Abstractions.Ui;

namespace GS.Mounts.WebUI.ViewModels;

/// <summary>GSServer's Cartes du Ciel dialog: get the observatory from the program, or send it the site.</summary>
public sealed class CdcViewModel(ICartesDuCiel program)
{
    private CancellationTokenSource? _asking;

    /// <summary>The dialog is showing.</summary>
    public bool IsOpen { get; private set; }

    public string Address { get; set; } = "127.0.0.1";

    /// <summary>The port, as typed.</summary>
    public string Port { get; set; } = "3292";

    /// <summary>Told the address and port an ask is made with.</summary>
    public Action<string, int>? Remember { get; init; }

    /// <summary>What the program said: latitude, longitude (east positive) and elevation; null before it has.</summary>
    public (double Latitude, double Longitude, double Elevation)? Place { get; private set; }

    /// <summary>The program has been given the site, and its person is to save it there.</summary>
    public bool Sent { get; private set; }

    public bool Busy { get; private set; }

    public string? ErrorMessage { get; private set; }

    public void ClearError() => ErrorMessage = null;

    public void Open(string? address = null, int? port = null)
    {
        if (address is not null) Address = address;
        if (port is { } p) Port = p.ToString(CultureInfo.CurrentCulture);
        Place = null;
        Sent = false;
        ErrorMessage = null;
        IsOpen = true;
    }

    public void Close()
    {
        _asking?.Cancel();
        IsOpen = false;
    }

    /// <summary>Asks the program where the observatory is.</summary>
    public Task GetAsync() => Ask(async (port, token) =>
    {
        Place = await program.GetObsAsync(Address.Trim(), port, token);
    });

    /// <summary>Gives the program the site.</summary>
    public Task SendAsync(double latitude, double longitude, double elevation) => Ask(async (port, token) =>
    {
        await program.SetObsAsync(Address.Trim(), port, latitude, longitude, elevation, token);
        Sent = true;
    });

    private async Task Ask(Func<int, CancellationToken, Task> ask)
    {
        ErrorMessage = null;
        Sent = false;
        if (!int.TryParse(Port, NumberStyles.Integer, CultureInfo.CurrentCulture, out var port))
        {
            ErrorMessage = "The port must be a whole number";
            return;
        }
        using var asking = new CancellationTokenSource();
        _asking = asking;
        Busy = true;
        try
        {
            Place = null;
            await ask(port, asking.Token);
            Remember?.Invoke(Address.Trim(), port);
        }
        catch (OperationCanceledException)
        {
            // The dialog was closed.
        }
        catch (Exception e) when (e is IOException or InvalidDataException or ArgumentException)
        {
            ErrorMessage = e.Message;
        }
        finally
        {
            // Only its own: a later asking that began while this one unwound is still busy, and can still be closed.
            if (_asking == asking)
            {
                Busy = false;
                _asking = null;
            }
        }
    }
}
