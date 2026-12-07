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
using System.IO.Ports;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Domain;

namespace GS.Mounts.Infrastructure.Gps;

/// <summary>A GPS receiver on a serial port, opened only while it is read (as GSServer).</summary>
public sealed class SerialGpsReader(TimeProvider? time = null) : IGpsReader
{
    // So that giving up is noticed soon, whatever the receiver does.
    private const int ReadTimeoutMs = 500;
    private const int ShortestSeconds = 5;
    private const int LongestSeconds = 120;
    private const int LongestLine = 512;

    private readonly TimeProvider _time = time ?? TimeProvider.System;

    /// <inheritdoc />
    public IReadOnlyList<string> Ports() =>
        [.. SerialPort.GetPortNames().Distinct().OrderBy(p => p.Length).ThenBy(p => p, StringComparer.Ordinal)];

    /// <inheritdoc />
    public Task<GpsFix> ReadAsync(GpsRequest request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Port))
            return Task.FromException<GpsFix>(new ArgumentException("A serial port is needed"));
        if (request.Baud <= 0)
            return Task.FromException<GpsFix>(new ArgumentException("The baud rate must be above zero"));
        if (request.TimeoutSeconds is < ShortestSeconds or > LongestSeconds)
            return Task.FromException<GpsFix>(new ArgumentException($"Wait {ShortestSeconds} to {LongestSeconds} seconds"));
        // A serial read blocks, so it has a thread of its own.
        return Task.Factory.StartNew(() => Read(request, cancellationToken), cancellationToken,
            TaskCreationOptions.LongRunning, TaskScheduler.Default);
    }

    private GpsFix Read(GpsRequest request, CancellationToken cancellationToken)
    {
        using var serial = new SerialPort(request.Port, request.Baud, Parity.None, 8, StopBits.One)
        {
            ReadTimeout = ReadTimeoutMs,
            Handshake = Handshake.RequestToSendXOnXOff
        };
        serial.Open();
        var line = new System.Text.StringBuilder();
        return Wait(() =>
        {
            try
            {
                var started = _time.GetTimestamp();
                return Line(serial.ReadChar,
                    () => cancellationToken.IsCancellationRequested
                          || _time.GetElapsedTime(started).TotalMilliseconds >= ReadTimeoutMs, line);
            }
            catch (TimeoutException)
            {
                return null;
            }
        }, request, _time, cancellationToken);
    }

    /// <summary>
    /// Takes characters until a line is whole, giving up for now when overdue, whatever is arriving; what has come
    /// is kept in <paramref name="line"/> for the next call. A line without end is thrown away.
    /// </summary>
    internal static string? Line(Func<int> next, Func<bool> overdue, System.Text.StringBuilder line)
    {
        // Byte by byte, so that a receiver at the wrong speed cannot make a line without end.
        while (true)
        {
            var c = next();
            if (c == '\n')
            {
                var whole = line.ToString();
                line.Clear();
                return whole;
            }
            line.Append((char)c);
            if (line.Length > LongestLine) line.Clear();
            if (overdue()) return null;
        }
    }

    /// <summary>Takes lines until one gives a position or the time allowed has passed.</summary>
    internal static GpsFix Wait(
        Func<string?> line, GpsRequest request, TimeProvider time, CancellationToken cancellationToken)
    {
        var started = time.GetTimestamp();
        var allowed = TimeSpan.FromSeconds(request.TimeoutSeconds);
        while (time.GetElapsedTime(started) < allowed)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (line() is { } read
                && Nmea.Parse(read, request.Gga, request.Rmc, time.GetUtcNow().UtcDateTime) is { } fix)
                return fix;
        }
        throw new TimeoutException($"No position was received within {request.TimeoutSeconds} seconds");
    }
}
