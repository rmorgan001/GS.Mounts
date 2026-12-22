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
namespace GS.Mounts.Abstractions.Settings;

/// <summary>The mount drawn in the 3D view. The viewer knows each by its name in lower case.</summary>
public enum Model3DMount
{
    /// <summary>Sky-Watcher EQ6-R Pro.</summary>
    Eq6rPro,
    /// <summary>Sky-Watcher HEQ5 Pro.</summary>
    Heq5Pro,
    /// <summary>Sky-Watcher EQ8-R Pro.</summary>
    Eq8rPro,
    /// <summary>ZWO AM5.</summary>
    Am5,
    /// <summary>iOptron CEM70.</summary>
    Cem70,
    /// <summary>Sky-Watcher CQ350 Pro.</summary>
    Cq350Pro,
    /// <summary>Sky-Watcher EQM-35 Pro.</summary>
    Eqm35Pro,
    /// <summary>Sky-Watcher Wave 150i Pro.</summary>
    Wave150iPro,
    /// <summary>iOptron CEM40.</summary>
    Cem40,
    /// <summary>A generic fork mount: on a wedge (polar), or straight up (altazimuth).</summary>
    Fork
}

/// <summary>The telescope drawn on it. The viewer knows each by its name.</summary>
public enum Model3DOta
{
    /// <summary>Refractor.</summary>
    Refractor,
    /// <summary>Reflector.</summary>
    Reflector,
    /// <summary>Schmidt-Cassegrain.</summary>
    SchmidtCassegrain,
    /// <summary>Ritchey-Chretien.</summary>
    RitcheyChretien,
    /// <summary>Ritchey-Chretien, truss tube.</summary>
    RitcheyChretienTruss,
    /// <summary>Newtonian.</summary>
    Newtonian,
    /// <summary>Maksutov-Cassegrain.</summary>
    MaksutovCassegrain
}

/// <summary>What the mount stands on. The viewer knows each by its name in lower case.</summary>
public enum Model3DSupport
{
    /// <summary>Small tripod.</summary>
    SmallTripod,
    /// <summary>Medium tripod.</summary>
    MediumTripod,
    /// <summary>Large tripod.</summary>
    LargeTripod,
    /// <summary>Small pier.</summary>
    SmallPier,
    /// <summary>Medium pier.</summary>
    MediumPier,
    /// <summary>Large pier.</summary>
    LargePier
}

/// <summary>Which side of a fork mount its telescope is on.</summary>
public enum ForkSide
{
    /// <summary>Left.</summary>
    Left,
    /// <summary>Right.</summary>
    Right
}

/// <summary>How big the distant N E S W letters are.</summary>
public enum LetterSize
{
    /// <summary>Small.</summary>
    Small,
    /// <summary>Medium.</summary>
    Medium,
    /// <summary>Large.</summary>
    Large,
    /// <summary>Extra large.</summary>
    XLarge
}

/// <summary>How the coordinates show on the front of the 3D view.</summary>
public enum CoordinatesLayout
{
    /// <summary>Each on its own along the top, the mount's state along the bottom.</summary>
    Individual,
    /// <summary>One panel on an edge, holding the coordinates and the state.</summary>
    Grid,
    /// <summary>No coordinates: the connection button, and the mount's state if chosen.</summary>
    ButtonOnly
}

/// <summary>The edge a coordinates panel is on.</summary>
public enum GridPosition
{
    /// <summary>Down the left.</summary>
    Left,
    /// <summary>Down the right.</summary>
    Right,
    /// <summary>Across the top.</summary>
    Top,
    /// <summary>Across the bottom.</summary>
    Bottom
}

/// <summary>A saved view: where the viewer's camera orbits.</summary>
public sealed record Model3DCamera(
    double Alpha, double Beta, double Radius, double TargetX, double TargetY, double TargetZ);

/// <summary>How a mount's 3D view looks, as in GS Point3D Web.</summary>
public sealed record Model3DSettings
{
    /// <summary>The telescope sizes offered, in percent of the mount's own.</summary>
    public static IReadOnlyList<int> OtaSizes { get; } = [50, 75, 100, 125, 150, 200];

    /// <summary>The backgrounds offered, by key.</summary>
    public static IReadOnlyList<string> Backgrounds { get; } =
        ["NorthAmerica", "Heart", "Rosette", "M51", "M33", "Stars", "None"];

    /// <summary>The largest adjustment of an axis, in degrees either way.</summary>
    public const int LargestAdjustment = 90;

    /// <summary>The usual height of the pier drawn under a model that is not assembled, in millimetres.</summary>
    public const int UsualPierHeight = 500;

    /// <summary>The usual length of the pivot arm of a German equatorial's pier, in millimetres.</summary>
    public const int UsualPierPivot = 130;

    /// <summary>The shortest and tallest pier, in millimetres.</summary>
    public const int ShortestPier = 100, TallestPier = 1000;

    /// <summary>The longest pivot arm, in millimetres.</summary>
    public const int LongestPivot = 500;

    /// <summary>The mount.</summary>
    public Model3DMount Mount { get; init; } = Model3DMount.Eq6rPro;
    /// <summary>The height of the pier drawn under a model that is not assembled from parts, in millimetres.</summary>
    public int PierHeight { get; init; } = UsualPierHeight;

    /// <summary>The length of the pivot arm of a German equatorial's pier, in millimetres.</summary>
    public int PierPivot { get; init; } = UsualPierPivot;

    /// <summary>The telescope.</summary>
    public Model3DOta Ota { get; init; } = Model3DOta.Refractor;
    /// <summary>The tripod or pier.</summary>
    public Model3DSupport Support { get; init; } = Model3DSupport.MediumTripod;
    /// <summary>The telescope's size, in percent of the mount's own.</summary>
    public int OtaSize { get; init; } = 100;
    /// <summary>The side of a fork mount it is on.</summary>
    public ForkSide ForkSide { get; init; }

    /// <summary>The telescope's colour, as #rrggbb.</summary>
    public string Color { get; init; } = "#52b788";

    /// <summary>The scene behind, by key.</summary>
    public string Background { get; init; } = "NorthAmerica";
    /// <summary>Show a grid on the ground.</summary>
    public bool Grid { get; init; } = true;

    /// <summary>Show which way the camera faces.</summary>
    public bool Heading { get; init; }

    /// <summary>Show large N E S W letters far out.</summary>
    public bool Cardinals { get; init; }

    /// <summary>Draw the true pole and the mount's polar axis as two lines, once the pointing model has determined the polar error.</summary>
    public bool ShowPolarError { get; init; } = true;

    /// <summary>The size of those letters.</summary>
    public LetterSize LetterSize { get; init; } = LetterSize.Large;

    /// <summary>Degrees added to the RA axis as drawn.</summary>
    public int RaAdjust { get; init; }

    /// <summary>Degrees added to the declination axis as drawn.</summary>
    public int DecAdjust { get; init; }

    /// <summary>How the coordinates show on the front.</summary>
    public CoordinatesLayout Coordinates { get; init; } = CoordinatesLayout.ButtonOnly;

    /// <summary>The edge of the panel, when they are in one.</summary>
    public GridPosition GridSide { get; init; }

    /// <summary>Show the right ascension.</summary>
    public bool ShowRa { get; init; } = true;

    /// <summary>Show the declination.</summary>
    public bool ShowDec { get; init; } = true;

    /// <summary>Show the azimuth.</summary>
    public bool ShowAz { get; init; } = true;

    /// <summary>Show the altitude.</summary>
    public bool ShowAlt { get; init; } = true;

    /// <summary>Show the local hour angle.</summary>
    public bool ShowLha { get; init; } = true;

    /// <summary>Show the local sidereal time.</summary>
    public bool ShowLst { get; init; } = true;

    /// <summary>Show whether the mount is tracking, slewing, parked and so on.</summary>
    public bool ShowMountState { get; init; }

    /// <summary>With the mount's state: whether it is tracking.</summary>
    public bool ShowTracking { get; init; } = true;

    /// <summary>With the mount's state: whether it is slewing.</summary>
    public bool ShowSlewing { get; init; } = true;

    /// <summary>With the mount's state: whether it is parked.</summary>
    public bool ShowParked { get; init; } = true;

    /// <summary>With the mount's state: whether it is at home.</summary>
    public bool ShowAtHome { get; init; } = true;

    /// <summary>With the mount's state: whether it is guiding.</summary>
    public bool ShowGuiding { get; init; } = true;

    /// <summary>With the mount's state: the side of the pier.</summary>
    public bool ShowPierSide { get; init; } = true;

    /// <summary>With the mount's state: the time of the position, UTC.</summary>
    public bool ShowUtc { get; init; } = true;

    /// <summary>Show the right ascension in degrees, not hours.</summary>
    public bool RaInDegrees { get; init; }

    /// <summary>The saved view, or null for the usual one.</summary>
    public Model3DCamera? Camera { get; init; }
}
