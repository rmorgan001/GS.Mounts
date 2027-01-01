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
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Pointing;

namespace GS.Mounts.WebUI.Model3D;

/// <summary>The polar error overlay as the viewer is told it (spec section 13, part 9).</summary>
/// <param name="East">How far east of the true pole the mount's pole is, arcseconds.</param>
/// <param name="High">How far above it, arcseconds.</param>
/// <param name="Scale">How many times larger the tilt is drawn than it is.</param>
/// <param name="PoleLabel">The true pole's label.</param>
/// <param name="AxisLabel">The mount's polar axis's label.</param>
public sealed record Model3DPolar(double East, double High, double Scale, string PoleLabel, string AxisLabel);

/// <summary>A background of the 3D view.</summary>
/// <param name="Key">Its saved key, one of <see cref="Model3DSettings.Backgrounds"/>.</param>
/// <param name="File">Its picture, or null for one the viewer draws or for none.</param>
public sealed record Model3DBackground(string Key, string? File);

/// <summary>
/// What the viewer (wwwroot/model3d/model3d.js) is told: which model, how it is posed and how the scene looks.
/// Ported from GS Point3D Web (Support/Model3D.cs, Shared/Axes.cs), which follows GSServer.
/// </summary>
public static class Model3DScene
{
    /// <summary>The most the polar error is magnified when drawn: one arcminute is drawn as one degree.</summary>
    public const double PolarMagnification = 60;

    /// <summary>The widest angle the tilt is drawn at, degrees, whatever the error.</summary>
    public const double PolarMaxDrawnDegrees = 25;

    /// <summary>How many times larger than it is the polar error is drawn: 60 times, less when that would be a wide angle.</summary>
    public static double PolarScale(PolarErrorState error) =>
        error.TotalArcsec <= 0 ? PolarMagnification : Math.Min(PolarMagnification, PolarMaxDrawnDegrees * 3600 / error.TotalArcsec);

    /// <summary>What the viewer is told of the polar error, or null when none is to be drawn (not asked for, not determined or an Alt-Az mount, which has no polar axis).</summary>
    /// <param name="error">The mount's polar error, or null when not determined.</param>
    /// <param name="settings">The choices.</param>
    /// <param name="mode">The mount's arrangement.</param>
    /// <param name="poleLabel">The true pole's label.</param>
    /// <param name="axisLabel">The label of the mount's axis, from the size of the error and how much larger it is drawn.</param>
    public static Model3DPolar? Polar(
        PolarErrorState? error, Model3DSettings settings, AlignmentMode mode, string poleLabel, Func<PolarErrorState, double, string> axisLabel)
    {
        if (error is null || !settings.ShowPolarError || mode == AlignmentMode.AltAz) return null;
        var scale = PolarScale(error);
        return new Model3DPolar(error.EastArcsec, error.HighArcsec, scale, poleLabel, axisLabel(error, scale));
    }

    /// <summary>Where the viewer's files are served from.</summary>
    public const string Folder = "/_content/GS.Mounts.WebUI/model3d/";

    private const string SecondaryColor = "#e8e6df";

    // The .obj files, the same set as GSServer's.
    private static readonly HashSet<string> ModelFiles = new(StringComparer.OrdinalIgnoreCase)
    {
        "Default.obj", "DefaultAltAz.obj",
        "Reflector.obj", "ReflectorAltAz.obj",
        "Refractor.obj", "RefractorAltAz.obj",
        "SchmidtCassegrain.obj", "SchmidtCassegrainAltAz.obj",
        "RitcheyChretien.obj", "RitcheyChretienAltAz.obj",
        "RitcheyChretienTruss.obj", "RitcheyChretienTrussAltAz.obj",
        "DualTelescopeAltAz.obj", "DualTelescopePolarLeft.obj", "DualTelescopePolarRight.obj"
    };

    public static IReadOnlyList<Model3DBackground> Backgrounds { get; } =
    [
        .. Model3DSettings.Backgrounds.Select(key =>
            new Model3DBackground(key, key is "Stars" or "None" ? null : key + ".jpg"))
    ];

    /// <summary>The colours offered beside the colour box, by name.</summary>
    public static IReadOnlyList<(string Name, string Value)> Colors { get; } =
    [
        ("Green", "#52b788"), ("Yellow", "#f2c84b"), ("Moon", "#e8e6df"), ("Red", "#ef6461"), ("Blue", "#5aa9e6"),
        ("Orange", "#f08a4b"), ("Slate", "#7d8c92")
    ];

    /// <summary>The mounts' product names, which are not translated; null for the generic fork.</summary>
    public static string? ProductName(Model3DMount mount) => mount switch
    {
        Model3DMount.Eq6rPro => "Sky-Watcher EQ6-R Pro",
        Model3DMount.Heq5Pro => "Sky-Watcher HEQ5 Pro",
        Model3DMount.Eq8rPro => "Sky-Watcher EQ8-R Pro",
        Model3DMount.Am5 => "ZWO AM5",
        Model3DMount.Cem70 => "iOptron CEM70",
        Model3DMount.Cem40 => "iOptron CEM40",
        Model3DMount.Cq350Pro => "Sky-Watcher CQ350 Pro",
        Model3DMount.Eqm35Pro => "Sky-Watcher EQM-35 Pro",
        Model3DMount.Wave150iPro => "Sky-Watcher Wave 150i Pro",
        _ => null
    };

    /// <summary>The support and telescope that suit a mount.</summary>
    public static (Model3DSupport Support, Model3DOta Ota) SuggestedParts(Model3DMount mount) => mount switch
    {
        Model3DMount.Heq5Pro => (Model3DSupport.SmallTripod, Model3DOta.Newtonian),
        Model3DMount.Eq8rPro => (Model3DSupport.LargePier, Model3DOta.RitcheyChretienTruss),
        Model3DMount.Cq350Pro => (Model3DSupport.LargeTripod, Model3DOta.SchmidtCassegrain),
        Model3DMount.Eqm35Pro => (Model3DSupport.SmallTripod, Model3DOta.MaksutovCassegrain),
        Model3DMount.Wave150iPro => (Model3DSupport.MediumTripod, Model3DOta.Refractor),
        Model3DMount.Am5 => (Model3DSupport.SmallTripod, Model3DOta.RitcheyChretien),
        Model3DMount.Cem40 => (Model3DSupport.MediumTripod, Model3DOta.Newtonian),
        Model3DMount.Cem70 => (Model3DSupport.MediumPier, Model3DOta.SchmidtCassegrain),
        Model3DMount.Fork => (Model3DSupport.LargeTripod, Model3DOta.SchmidtCassegrain),
        _ => (Model3DSupport.MediumTripod, Model3DOta.Refractor)
    };

    /// <summary>
    /// Another mount, bringing its own support and telescope where those had been left as the last mount's.
    /// </summary>
    public static Model3DSettings WithMount(Model3DSettings settings, Model3DMount mount)
    {
        var (was, now) = (SuggestedParts(settings.Mount), SuggestedParts(mount));
        return settings with
        {
            Mount = mount,
            Support = settings.Support == was.Support ? now.Support : settings.Support,
            Ota = settings.Ota == was.Ota ? now.Ota : settings.Ota
        };
    }

    /// <summary>
    /// Whether the model assembled from parts shows: where the chosen mount works the way the real one does.
    /// Otherwise the usual model of the telescope does.
    /// </summary>
    public static bool ShowsAssembly(AlignmentMode mode, Model3DMount mount) => mode switch
    {
        AlignmentMode.AltAz => mount is Model3DMount.Am5 or Model3DMount.Wave150iPro or Model3DMount.Fork,
        AlignmentMode.Polar => mount is Model3DMount.Fork,
        _ => mount is not Model3DMount.Fork
    };

    /// <summary>The usual model's file for the telescope on a mount.</summary>
    public static string ModelUrl(Model3DSettings settings, AlignmentMode mode)
    {
        var type = settings.Ota switch
        {
            Model3DOta.Newtonian => "Reflector",
            Model3DOta.MaksutovCassegrain => "SchmidtCassegrain",
            var ota => ota.ToString()
        };
        var suffix = mode switch
        {
            AlignmentMode.AltAz => "AltAz",
            AlignmentMode.Polar => "Polar" + settings.ForkSide,
            _ => ""
        };
        // GSServer has only some combinations; polar mounts have only the dual telescope.
        var file = new[] { $"{type}{suffix}.obj", $"Default{suffix}.obj", $"DualTelescope{suffix}.obj" }
            .FirstOrDefault(ModelFiles.Contains) ?? "Default.obj";
        return Folder + "models/" + file;
    }

    /// <summary>The mount, for the viewer to build the pier and the parts.</summary>
    public static object MountInfo(Model3DSettings settings, AlignmentMode mode, double latitude) => new
    {
        mode = (int)mode,
        latitude,
        pierHeight = settings.PierHeight,
        pierPivot = settings.PierPivot,
        assembly = ShowsAssembly(mode, settings.Mount)
            ? new
            {
                support = settings.Support.ToString().ToLowerInvariant(),
                mount = settings.Mount.ToString().ToLowerInvariant(),
                ota = settings.Ota.ToString(),
                otaSize = settings.OtaSize
            }
            : null
    };

    /// <summary>When this changes, the model loads again.</summary>
    public static string ModelKey(Model3DSettings settings, AlignmentMode mode, double latitude) =>
        ShowsAssembly(mode, settings.Mount)
            // An assembled model is only tilted by the latitude.
            ? $"{(int)mode}|{settings.Support}|{settings.Mount}|{settings.Ota}|{settings.OtaSize}"
            : $"{ModelUrl(settings, mode)}|{(int)mode}|{latitude}|{settings.PierHeight}|{settings.PierPivot}";

    /// <summary>The southern compass only for equatorial mounts in the south.</summary>
    public static bool NorthCompass(AlignmentMode mode, double latitude) =>
        latitude >= 0 || mode == AlignmentMode.AltAz;

    /// <summary>The background as the viewer takes it.</summary>
    public static object? Background(string key) => key switch
    {
        "Stars" => new { generated = "stars" },
        _ => Backgrounds.FirstOrDefault(b => b.Key == key)?.File is { } file ? Folder + "backgrounds/" + file : null
    };

    /// <summary>What the viewer starts with.</summary>
    public static object Options(Model3DSettings settings, AlignmentMode mode, double latitude, int slot) => new
    {
        primaryColor = settings.Color,
        background = Background(settings.Background),
        grid = settings.Grid,
        cardinals = settings.Cardinals,
        cardinalSize = LetterKey(settings.LetterSize),
        serverKey = $"gs-mount-{slot}",
        secondaryColor = SecondaryColor,
        northern = NorthCompass(mode, latitude),
        camera = settings.Camera
    };

    public static string LetterKey(LetterSize size) => size.ToString().ToLowerInvariant();

    /// <summary>
    /// GSServer's model transform for where the mount's axes are. As GS Point3D Web, the viewer's axes are worked
    /// out from the hour angle, declination and side of pier; the first two are taken here from the axis angles, so
    /// that the RA axis is still known with the telescope at the pole.
    /// </summary>
    /// <param name="mode">The mount's arrangement.</param>
    /// <param name="latitude">The site's latitude.</param>
    /// <param name="mount">The mount's axis angles.</param>
    /// <param name="side">The pointing state.</param>
    /// <param name="settings">The adjustments.</param>
    public static (double X, double Y, double Z, double YCentre) Pose(
        AlignmentMode mode, double latitude, AxisPosition mount, PierSide side, Model3DSettings settings,
        bool northernDeclinationMirrored = false)
    {
        var geometry = new AxisGeometry(new GeometryOptions(mode, latitude)
            { NorthernDeclinationMirrored = northernDeclinationMirrored });
        var app = geometry.MountToApp(mount);
        double primary, secondary;
        if (mode == AlignmentMode.AltAz) (primary, secondary) = (app.Axis1Degrees, app.Axis2Degrees);
        else
        {
            // With a sidereal time of nought the right ascension is the hour angle, negated.
            var sky = geometry.ToEquatorial(app, 0);
            primary = -sky.RightAscensionHours * 15;
            secondary = latitude < 0 ? -sky.DeclinationDegrees : sky.DeclinationDegrees;
            // The other way of reaching the same place, through the pole.
            if (mode == AlignmentMode.GermanPolar && side == PierSide.West)
            {
                var x = (primary % 360 + 360) % 360;
                (primary, secondary) = (x > 90 ? x - 180 : x + 180, 180 - secondary);
            }
        }
        return Transform(mode, latitude, primary, secondary, settings);
    }

    /// <summary>The pointing state the mount has with its axes at these angles.</summary>
    public static PierSide SideAt(
        AlignmentMode mode, double latitude, AxisPosition mount, bool northernDeclinationMirrored = false)
    {
        var geometry = new AxisGeometry(new GeometryOptions(mode, latitude)
            { NorthernDeclinationMirrored = northernDeclinationMirrored });
        return geometry.SideOfPier(geometry.MountToApp(mount));
    }

    private static (double X, double Y, double Z, double YCentre) Transform(
        AlignmentMode mode, double latitude, double ax, double ay, Model3DSettings settings)
    {
        var southernGerman = mode == AlignmentMode.GermanPolar && latitude < 0;
        var yAxis = Math.Round(ax, 3);
        var xAxis = southernGerman ? Math.Round(ay - 180, 3) : Math.Round(-ay, 3);
        var (offsetX, offsetY) = mode == AlignmentMode.AltAz ? (0.0, 90.0) : (90.0, -90.0);
        var tilt = mode == AlignmentMode.AltAz ? 90.0 : Math.Round(Math.Abs(latitude), 2);
        return (
            xAxis + offsetX + settings.DecAdjust,
            (southernGerman ? -(yAxis + offsetY) : yAxis + offsetY) + settings.RaAdjust,
            -tilt,
            mode == AlignmentMode.GermanPolar ? -102.0 : 0.0);
    }
}
