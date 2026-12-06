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
using System.Text.RegularExpressions;

namespace GS.Mounts.Infrastructure.Cdc;

/// <summary>What Cartes du Ciel's server says and is told, as GSServer words it.</summary>
public static partial class CartesDuCielProtocol
{
    /// <summary>The name the program is given for the observatory.</summary>
    public const string Name = "GS Mounts";

    /// <summary>The command that sets the observatory. Cartes du Ciel counts longitude west, so east is minus.</summary>
    public static string SetCommand(double latitude, double longitude, double elevation) =>
        string.Create(CultureInfo.InvariantCulture,
            $"SETOBS LAT:{(latitude > 0 ? "+" : "-")}{Dms(Math.Abs(latitude))}LON:{(longitude > 0 ? "-" : "+")}{Dms(Math.Abs(longitude))}ALT:{elevation}mOBS:{Name}");

    /// <summary>Checks the reply to SETOBS: Cartes du Ciel starts a refusal with "Failed" or "Error".</summary>
    /// <param name="reply">What the program said.</param>
    /// <exception cref="InvalidDataException">The program refused.</exception>
    public static void CheckReply(string reply)
    {
        var said = reply.Trim();
        if (said.StartsWith("Failed", StringComparison.OrdinalIgnoreCase) || said.StartsWith("Error", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Cartes du Ciel refused the observatory: " + said);
    }

    /// <summary>Reads the reply to GETOBS: latitude and longitude in degrees, east positive, and elevation in metres.</summary>
    /// <exception cref="InvalidDataException">The reply holds no latitude, longitude and elevation.</exception>
    public static (double Latitude, double Longitude, double Elevation) ParseObs(string reply)
    {
        var latitude = Between(reply, "LAT:", "LON:");
        var longitude = Between(reply, "LON:", "ALT:");
        var elevation = Between(reply, "ALT:", "OBS");
        if (latitude is null || longitude is null || elevation is null)
            throw new InvalidDataException("Cartes du Ciel did not say where the observatory is");
        var altitude = elevation.Replace("m", "", StringComparison.OrdinalIgnoreCase).Trim();
        if (!double.TryParse(altitude, NumberStyles.Float, CultureInfo.InvariantCulture, out var metres))
            throw new InvalidDataException("Cartes du Ciel did not say where the observatory is");
        return (Degrees(latitude), -Degrees(longitude), metres);
    }

    private static string? Between(string text, string start, string end)
    {
        var from = text.IndexOf(start, StringComparison.Ordinal);
        if (from < 0) return null;
        from += start.Length;
        var to = text.IndexOf(end, from, StringComparison.Ordinal);
        return to < 0 ? null : text[from..to];
    }

    private static string Dms(double degrees)
    {
        var thousandths = (long)Math.Round(degrees * 3600 * 1000);
        var seconds = thousandths % 60000 / 1000.0;
        return string.Create(CultureInfo.InvariantCulture,
            $"{thousandths / 3600000}d{thousandths / 60000 % 60:00}m{seconds:00.000}s");
    }

    private static double Degrees(string text)
    {
        var match = Dms().Match(text.Trim());
        if (!match.Success) throw new InvalidDataException("Cartes du Ciel did not say where the observatory is");
        var value = double.Parse(match.Groups["d"].Value, CultureInfo.InvariantCulture)
                    + double.Parse(match.Groups["m"].Value, CultureInfo.InvariantCulture) / 60
                    + double.Parse(match.Groups["s"].Value, CultureInfo.InvariantCulture) / 3600;
        return match.Groups["sign"].Value == "-" ? -value : value;
    }

    [GeneratedRegex(@"^(?<sign>[+-]?)(?<d>\d+(?:\.\d+)?)d(?<m>\d+(?:\.\d+)?)m(?<s>\d+(?:\.\d+)?)s$", RegexOptions.IgnoreCase)]
    private static partial Regex Dms();
}
