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

/// <summary>
/// The telescope's sizes in millimetres, as GSServer keeps them. Zero is not known: ASCOM then says the property is not
/// implemented, and the spiral search keeps its own figure.
/// </summary>
public sealed record OpticsSettings
{
    /// <summary>Diameter of the aperture.</summary>
    public double ApertureMm { get; init; }

    /// <summary>Focal length.</summary>
    public double FocalLengthMm { get; init; }

    /// <summary>The field stop of the eyepiece.</summary>
    public double EyepieceStopMm { get; init; }

    /// <summary>Width of the camera's sensor.</summary>
    public double CameraWidthMm { get; init; }

    /// <summary>Height of the camera's sensor.</summary>
    public double CameraHeightMm { get; init; }
}