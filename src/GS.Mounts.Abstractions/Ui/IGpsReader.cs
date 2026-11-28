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
using GS.Mounts.Core.Domain;

namespace GS.Mounts.Abstractions.Ui;

/// <summary>How to read a GPS receiver.</summary>
/// <param name="Port">The serial port.</param>
/// <param name="Baud">Its speed.</param>
/// <param name="TimeoutSeconds">How long to wait for a position, 1 to 120.</param>
/// <param name="Gga">Take GGA sentences.</param>
/// <param name="Rmc">Take RMC sentences.</param>
public sealed record GpsRequest(string Port, int Baud, int TimeoutSeconds, bool Gga, bool Rmc);

/// <summary>A GPS receiver on a serial port of the server's computer.</summary>
public interface IGpsReader
{
    /// <summary>The serial ports present.</summary>
    IReadOnlyList<string> Ports();

    /// <summary>Waits for a position.</summary>
    /// <exception cref="TimeoutException">None came in time.</exception>
    Task<GpsFix> ReadAsync(GpsRequest request, CancellationToken cancellationToken);
}
