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
using GS.Mounts.Core.Astronomy;
using GS.Mounts.Core.Domain;

namespace GS.Mounts.Core.Pointing;

/// <summary>
/// The points of a spiral search: a square of seven by seven steps walked outwards from its centre, as GSServer
/// GenerateSpiral. A step is an angle of right ascension and one of declination; as there, the first is not widened
/// towards the poles.
/// </summary>
public sealed class SpiralSearch
{
    /// <summary>The number of the last point; the centre is 0.</summary>
    public const int Last = 48;

    private const double ExtraReach = 1.4;
    private const double LeastReachDegrees = 1;

    // Steps of right ascension and declination from the centre, point by point.
    private static readonly (int Ra, int Dec)[] Steps = Walk();

    private readonly double _width;
    private readonly double _height;

    /// <summary>A search around a place.</summary>
    /// <param name="centre">Where it starts.</param>
    /// <param name="widthDegrees">A step of right ascension, in degrees.</param>
    /// <param name="heightDegrees">A step of declination, in degrees.</param>
    public SpiralSearch(EquatorialCoordinates centre, double widthDegrees, double heightDegrees)
    {
        Centre = centre;
        _width = widthDegrees;
        _height = heightDegrees;
    }

    /// <summary>Where the search started.</summary>
    public EquatorialCoordinates Centre { get; }

    /// <summary>
    /// How far from the centre the mount can be and still be searching: the farthest corner and a little more.
    /// </summary>
    public double ReachDegrees
    {
        get
        {
            var corners = from ra in new[] { -3, 3 }
                          from dec in new[] { -3, 3 }
                          let declination = Math.Clamp(Centre.DeclinationDegrees + dec * _height, -90, 90)
                          select Separation(Centre, new EquatorialCoordinates(
                              Angles.Normalize24(Centre.RightAscensionHours + ra * _width / 15), declination));
            return Math.Max(LeastReachDegrees, corners.Max() * ExtraReach);
        }
    }

    /// <summary>A point's steps of right ascension and declination from the centre.</summary>
    public static (int RightAscension, int Declination) Offset(int index) => Steps[index];

    /// <summary>A point of the search.</summary>
    /// <exception cref="InvalidOperationException">The point would be beyond a pole.</exception>
    public EquatorialCoordinates At(int index)
    {
        if (index is < 0 or > Last)
            throw new ArgumentOutOfRangeException(nameof(index), index, $"The points are 0 to {Last}");
        var (ra, dec) = Steps[index];
        var declination = Centre.DeclinationDegrees + dec * _height;
        if (Math.Abs(declination) > 90) throw new InvalidOperationException("That point is beyond the pole");
        return new EquatorialCoordinates(
            Angles.Normalize24(Centre.RightAscensionHours + ra * _width / 15), declination);
    }

    /// <summary>The angle between two places in the sky, in degrees.</summary>
    public static double Separation(EquatorialCoordinates a, EquatorialCoordinates b)
    {
        const double radians = Math.PI / 180;
        var dec1 = a.DeclinationDegrees * radians;
        var dec2 = b.DeclinationDegrees * radians;
        var ra = (a.RightAscensionHours - b.RightAscensionHours) * 15 * radians;
        // The haversine form keeps its accuracy for small angles.
        var h = Math.Pow(Math.Sin((dec1 - dec2) / 2), 2)
                + Math.Cos(dec1) * Math.Cos(dec2) * Math.Pow(Math.Sin(ra / 2), 2);
        return 2 * Math.Asin(Math.Min(1, Math.Sqrt(h))) / radians;
    }

    private static (int, int)[] Walk()
    {
        var points = new List<(int Ra, int Dec)> { (0, 0) };
        var (ra, dec) = (0, 0);
        // Down, right, then one step longer up and left, and so on.
        for (var length = 1; points.Count <= Last; length++)
        {
            var back = length % 2 == 1 ? -1 : 1;
            for (var i = 0; i < length; i++) points.Add((ra += back, dec));
            for (var i = 0; i < length; i++) points.Add((ra, dec -= back));
        }
        return [.. points.Take(Last + 1)];
    }
}

/// <summary>The step of a search that fills the field of view, in seconds of arc, with GSServer's figures.</summary>
public static class FieldOfView
{
    /// <summary>A side of a camera's sensor, in millimetres, at a focal length.</summary>
    public static int Camera(double sensorMillimetres, double focalMillimetres) =>
        (int)(sensorMillimetres * 3460 / focalMillimetres * 60);

    /// <summary>An eyepiece's field stop, in millimetres, at a focal length.</summary>
    public static int Eyepiece(double stopMillimetres, double focalMillimetres) =>
        (int)(stopMillimetres / focalMillimetres * 57.3 * 3600);
}
