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
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Domain;

namespace GS.Mounts.WebUI.ViewModels;

/// <summary>The GPS dialog: reads a position for the observing site.</summary>
public sealed class GpsViewModel(IGpsReader reader, IComputerClock? clock = null)
{
    private bool _applied;

    /// <summary>The port and speed read with last time, put on show when the dialog first opens.</summary>
    public string? RememberedPort { get; init; }

    public int? RememberedBaud { get; init; }

    /// <summary>The seconds waited for a position last time.</summary>
    public int? RememberedTimeout { get; init; }

    /// <summary>Told the port, the speed and the seconds a read is made with.</summary>
    public Action<string, int, int>? Remember { get; init; }

    /// <summary>A fix has been read and the computer can be told the time.</summary>
    public bool CanSetClock => clock is not null && Fix is not null;

    /// <summary>The time the computer's clock was set to, shown as hours, minutes and seconds in UTC; null if it was not.</summary>
    public string? ClockMessage { get; private set; }

    /// <summary>
    /// Sets the computer's clock to the time the receiver gave, carried forward by the time since the computer read it.
    /// </summary>
    public void SetClock()
    {
        ClockMessage = null;
        if (clock is null || Fix is not { } fix) return;
        try
        {
            var utc = fix.Utc + (clock.UtcNow - fix.PcUtc);
            clock.Set(utc);
            ClockMessage = utc.ToString("HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);
        }
        catch (Exception e)
        {
            ErrorMessage = e.Message;
        }
    }

    private CancellationTokenSource? _reading;

    public bool IsOpen { get; private set; }
    public IReadOnlyList<string> Ports { get; private set; } = [];
    public string Port { get; set; } = "";

    /// <summary>The computer was asked for its serial ports and has none.</summary>
    public bool NoPorts { get; private set; }
    public int Baud { get; set; } = 4800;
    public int TimeoutSeconds { get; set; } = 20;
    public bool Gga { get; set; } = true;
    public bool Rmc { get; set; } = true;
    public bool Busy => _reading is not null;

    /// <summary>The position last read, or null.</summary>
    public GpsFix? Fix { get; private set; }

    /// <summary>Why the last read failed, or null.</summary>
    /// <summary>Told of each refusal or failure as it happens.</summary>
    public Action<string>? Failed { get; init; }

    public string? ErrorMessage
    {
        get => _error;
        private set
        {
            _error = value;
            if (value is not null) PageFailures.Report(Failed, value);
        }
    }

    private string? _error;

    /// <summary>The refusal has been read.</summary>
    public void ClearError() => ErrorMessage = null;

    public void Open()
    {
        IsOpen = true;
        Fix = null;
        ClockMessage = null;
        ErrorMessage = null;
        NoPorts = false;
        try
        {
            Ports = reader.Ports();
            NoPorts = Ports.Count == 0;
        }
        catch (Exception e)
        {
            Ports = [];
            ErrorMessage = e.Message;
        }
        if (!_applied)
        {
            _applied = true;
            if (RememberedBaud is { } baud) Baud = baud;
            if (RememberedTimeout is { } seconds) TimeoutSeconds = seconds;
            if (Port.Length == 0 && RememberedPort is { } port) Port = port;
        }
        if (!Ports.Contains(Port)) Port = Ports.Count > 0 ? Ports[0] : "";
    }

    /// <summary>Closes the dialog, giving up any read under way.</summary>
    public void Close()
    {
        IsOpen = false;
        // The read given up is let go at once; it ends when it next looks, and is no longer listened to.
        _reading?.Cancel();
        _reading = null;
    }

    public async Task RetrieveAsync()
    {
        if (_reading is not null) return;
        Fix = null;
        ErrorMessage = null;
        if (Port.Length == 0 || (!Gga && !Rmc))
        {
            ErrorMessage = Port.Length == 0 ? "A serial port is needed" : "Choose GGA, RMC or both";
            return;
        }
        // A wait that cannot be used is not kept; the read says so.
        Remember?.Invoke(Port, Baud, Math.Clamp(TimeoutSeconds, 5, 120));
        ClockMessage = null;
        using var reading = new CancellationTokenSource();
        _reading = reading;
        try
        {
            var fix = await reader.ReadAsync(new GpsRequest(Port, Baud, TimeoutSeconds, Gga, Rmc), reading.Token);
            if (_reading == reading) Fix = fix;
        }
        catch (OperationCanceledException)
        {
            // The dialog was closed.
        }
        catch (Exception e)
        {
            // Whatever stopped the read, the message is for the person who asked.
            if (_reading == reading) ErrorMessage = e.Message;
        }
        finally
        {
            if (_reading == reading) _reading = null;
        }
    }
}
