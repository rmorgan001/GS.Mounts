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
namespace GS.Mounts.Abstractions.Drivers;

/// <summary>What a mount says of itself: the contents of GSServer's Mount Info dialog.</summary>
/// <param name="Name">The mount's name.</param>
/// <param name="Version">Its firmware version.</param>
/// <param name="StepsAxis1">Motor steps for one turn of axis 1.</param>
/// <param name="StepsAxis2">Motor steps for one turn of axis 2.</param>
/// <param name="WormStepsAxis1">Steps for one turn of axis 1's worm, if known.</param>
/// <param name="WormStepsAxis2">Steps for one turn of axis 2's worm, if known.</param>
/// <param name="FrequencyAxis1">Axis 1's step timer frequency, if known.</param>
/// <param name="FrequencyAxis2">Axis 2's step timer frequency, if known.</param>
/// <param name="CustomOffsetAxis1">The owner's tracking offset for axis 1, if the mount takes one.</param>
/// <param name="CustomOffsetAxis2">The same for axis 2.</param>
/// <param name="Capabilities">The mount's own account of its features, if it gives one.</param>
/// <param name="CanPPec">Permanent periodic error correction.</param>
/// <param name="CanPolarLed">A polar scope light that can be set.</param>
/// <param name="CanHomeSensor">Home sensors.</param>
/// <param name="CanAdvancedCommandSet">The advanced command set.</param>
/// <param name="LowVoltageError">The controller has reported low voltage, if it reports it.</param>
/// <param name="ControllerVoltage">The controller's voltage, if it reports it.</param>
/// <param name="Axis1Version">Axis 1's firmware version, if it has its own.</param>
/// <param name="Axis2Version">The same for axis 2.</param>
public sealed record MountInformation(
    string Name, string? Version, long StepsAxis1, long StepsAxis2, double? WormStepsAxis1 = null,
    double? WormStepsAxis2 = null, long? FrequencyAxis1 = null, long? FrequencyAxis2 = null,
    double? CustomOffsetAxis1 = null, double? CustomOffsetAxis2 = null, string? Capabilities = null,
    bool? CanPPec = null, bool? CanPolarLed = null, bool? CanHomeSensor = null, bool? CanAdvancedCommandSet = null,
    bool? LowVoltageError = null, double? ControllerVoltage = null, string? Axis1Version = null,
    string? Axis2Version = null);

/// <summary>A driver that can describe its mount.</summary>
public interface IMountInformation
{
    /// <summary>Asks the mount about itself. Reads through the link, so not for frequent use.</summary>
    MountInformation ReadMountInformation();
}
