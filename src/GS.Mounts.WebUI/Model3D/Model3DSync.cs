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
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Pointing;

namespace GS.Mounts.WebUI.Model3D;

/// <summary>The viewer in the browser, as far as keeping it up to date needs.</summary>
public interface IModel3DViewer
{
    /// <summary>Calls one of the viewer's setters.</summary>
    Task Call(string function, object? argument);

    /// <summary>Loads a model; the answer begins "Error" if it could not, and is "Superseded" if overtaken.</summary>
    Task<string> Load(string url, object mount);

    Task Pose(double x, double y, double z, double yCentre);

    /// <summary>Keeps the model clear of a panel on one edge; null and "" for none.</summary>
    Task Inset(object? element, string side);
}

/// <summary>
/// Brings a viewer to the choices and the mount's position, sending only what it does not have. What it refuses is
/// remembered as not sent. One caller at a time.
/// </summary>
/// <param name="viewer">The viewer, already made with these choices.</param>
/// <param name="settings">The choices it was made with.</param>
/// <param name="mode">The arrangement it was made with.</param>
/// <param name="latitude">The latitude it was made with.</param>
/// <param name="now">The time.</param>
public sealed class Model3DSync(
    IModel3DViewer viewer, Model3DSettings settings, AlignmentMode mode, double latitude, Func<DateTime> now)
{
    private static readonly TimeSpan RetryAfter = TimeSpan.FromSeconds(10);

    private Model3DSettings _sent = settings;
    private bool _north = Model3DScene.NorthCompass(mode, latitude);
    private bool _compassSent;
    private string _inset = "";
    private double _latitude = latitude;
    private string? _loadedKey;
    private (double X, double Y, double Z, double YCentre)? _pose;
    private Model3DPolar? _polar;
    // What was last asked for and did not work, so that it is not asked again at once.
    private (Model3DSettings Settings, AlignmentMode Mode, double Latitude) _asked;
    private DateTime? _failedAt;

    /// <summary>The model shows as asked.</summary>
    public bool Loaded { get; private set; }

    /// <summary>Why it does not, or null.</summary>
    public string? Failure { get; private set; }

    /// <summary>The viewer already looks from here.</summary>
    public void ViewIs(Model3DCamera? camera) => _sent = _sent with { Camera = camera };

    /// <summary>A call to the viewer failed.</summary>
    public void Fail(string why) => (Failure, _failedAt, Loaded) = (why, now(), false);

    /// <param name="chosen">The choices.</param>
    /// <param name="arrangement">The mount's arrangement.</param>
    /// <param name="at">The latitude.</param>
    /// <param name="position">Where the axes are and the pointing state, or null when not connected.</param>
    /// <param name="home">The slot's home position, or null for the usual one.</param>
    /// <param name="heading">The compass element, as the viewer takes it.</param>
    /// <param name="panel">The coordinates panel's element, used when the choices put one there.</param>
    /// <param name="northernDeclinationMirrored">The mount counts its declination axis the other way.</param>
    /// <param name="polar">The polar error overlay to draw, or null for none.</param>
    public async Task Apply(
        Model3DSettings chosen, AlignmentMode arrangement, double at, (AxisPosition Axes, PierSide Side)? position,
        AxisPosition? home, object? heading, object? panel = null,
        bool northernDeclinationMirrored = false, Model3DPolar? polar = null)
    {
        var asking = (chosen, arrangement, at);
        if (_failedAt is { } failed && asking == _asked && now() - failed < RetryAfter) return;
        _asked = asking;

        var was = _sent;
        if (was.Color != chosen.Color) await viewer.Call("setModelColor", chosen.Color);
        if (was.Background != chosen.Background)
            await viewer.Call("setBackground", Model3DScene.Background(chosen.Background));
        if (was.Grid != chosen.Grid) await viewer.Call("setGrid", chosen.Grid);
        if (was.Cardinals != chosen.Cardinals) await viewer.Call("setCardinals", chosen.Cardinals);
        if (was.LetterSize != chosen.LetterSize)
            await viewer.Call("setCardinalSize", Model3DScene.LetterKey(chosen.LetterSize));
        if (!_compassSent || was.Heading != chosen.Heading)
        {
            await viewer.Call("setHeadingElement", chosen.Heading ? heading : null);
            _compassSent = true;
        }
        if (was.Camera != chosen.Camera) await viewer.Call("setCamera", chosen.Camera);
        _sent = chosen;

        var inset = chosen.Coordinates == CoordinatesLayout.Grid ? chosen.GridSide.ToString().ToLowerInvariant() : "";
        if (inset != _inset)
        {
            await viewer.Inset(inset.Length == 0 ? null : panel, inset);
            _inset = inset;
        }

        var north = Model3DScene.NorthCompass(arrangement, at);
        if (north != _north)
        {
            await viewer.Call("setHemisphere", north);
            _north = north;
        }

        var key = Model3DScene.ModelKey(chosen, arrangement, at);
        if (key != _loadedKey)
        {
            // The viewer drops the old model for the new, whether or not the new one arrives.
            (_loadedKey, Loaded) = (null, false);
            var result = await viewer.Load(
                Model3DScene.ModelUrl(chosen, arrangement), Model3DScene.MountInfo(chosen, arrangement, at));
            if (result == "Superseded") return;
            if (result.StartsWith("Error", StringComparison.OrdinalIgnoreCase))
            {
                Fail(result);
                return;
            }
            (_loadedKey, _latitude, _pose) = (key, at, null);
        }
        else if (at != _latitude)
        {
            await viewer.Call("recentre", Model3DScene.MountInfo(chosen, arrangement, at));
            _latitude = at;
        }

        var pose = Where(chosen, arrangement, at, position, home, northernDeclinationMirrored);
        if (pose != _pose)
        {
            await viewer.Pose(pose.X, pose.Y, pose.Z, pose.YCentre);
            _pose = pose;
        }
        // After the model is placed: the viewer works the lines out from where its polar axis is.
        if (polar != _polar)
        {
            await viewer.Call("setPolarError", polar);
            _polar = polar;
        }

        (Failure, _failedAt, Loaded) = (null, null, true);
    }

    // A mount that is not connected stands at home: the model would otherwise lie as its parts were made.
    private static (double X, double Y, double Z, double YCentre) Where(
        Model3DSettings chosen, AlignmentMode arrangement, double at, (AxisPosition Axes, PierSide Side)? position,
        AxisPosition? home, bool northernDeclinationMirrored)
    {
        if (position is { } known)
            return Model3DScene.Pose(arrangement, at, known.Axes, known.Side, chosen, northernDeclinationMirrored);
        var geometry = new AxisGeometry(new GeometryOptions(arrangement, at)
            { NorthernDeclinationMirrored = northernDeclinationMirrored });
        var axes = home ?? DefaultPositions.Home(geometry);
        return Model3DScene.Pose(arrangement, at, axes,
            Model3DScene.SideAt(arrangement, at, axes, northernDeclinationMirrored), chosen, northernDeclinationMirrored);
    }
}
