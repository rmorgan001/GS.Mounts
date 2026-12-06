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
namespace GS.Mounts.Abstractions.Ui;

/// <summary>Cartes du Ciel's server, which GSServer reads the observatory from and sends the site to.</summary>
public interface ICartesDuCiel
{
    /// <summary>Asks for the observatory: latitude and longitude in degrees (east positive) and elevation in metres.</summary>
    /// <exception cref="IOException">The program did not answer.</exception>
    /// <exception cref="InvalidDataException">The answer holds no place.</exception>
    Task<(double Latitude, double Longitude, double Elevation)> GetObsAsync(
        string address, int port, CancellationToken cancellationToken);

    /// <summary>Gives it the site, which its person then saves in the program.</summary>
    /// <exception cref="IOException">The program did not answer.</exception>
    Task SetObsAsync(string address, int port, double latitude, double longitude, double elevation,
        CancellationToken cancellationToken);
}
