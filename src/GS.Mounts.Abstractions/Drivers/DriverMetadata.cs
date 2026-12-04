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

namespace GS.Mounts.Abstractions.Drivers;

/// <summary>How a driver controls its mount.</summary>
public enum DriverTier
{
    /// <summary>Speaks in axis steps and rates; the pointing layer does the astronomy.</summary>
    Axis,
    /// <summary>Accepts equatorial coordinates.</summary>
    Smart
}

/// <summary>Identity of a driver.</summary>
/// <param name="DriverId">Stable identifier stored in settings.</param>
/// <param name="DisplayName">Name shown to users.</param>
/// <param name="Manufacturer">Mount manufacturer.</param>
/// <param name="ModelAssetPath">Web path of the 3D model, if any.</param>
/// <param name="KinematicsNodeNames">Names of the model nodes that move.</param>
public sealed record MountMetadata(
    string DriverId,
    string DisplayName,
    string Manufacturer,
    string? ModelAssetPath,
    IReadOnlyList<string> KinematicsNodeNames);

/// <summary>What a driver's mount can do.</summary>
/// <param name="Tier">Control style.</param>
/// <param name="Mount">The features ITelescopeV4 reports.</param>
public sealed record DriverCapabilities(DriverTier Tier, MountCapabilities Mount)
{
    /// <summary>How fast the mount slews, or null for the usual figures.</summary>
    public AxisSpeed? Speed { get; init; }

    /// <summary>
    /// In the northern hemisphere a German mount's declination axis counts the other way from the simulator's, as
    /// a Sky-Watcher mount's does.
    /// </summary>
    public bool NorthernDeclinationMirrored { get; init; }
}

/// <summary>How fast an axis can be driven.</summary>
/// <param name="MaximumDegreesPerSecond">Its fastest rate.</param>
/// <param name="AccelerationDegreesPerSecondSquared">How quickly it reaches it.</param>
public sealed record AxisSpeed(double MaximumDegreesPerSecond, double AccelerationDegreesPerSecondSquared);
