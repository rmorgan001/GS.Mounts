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

/// <summary>Kind of editor a driver setting needs.</summary>
public enum SettingFieldType
{
    /// <summary>On or off.</summary>
    Boolean,
    /// <summary>Whole number.</summary>
    Integer,
    /// <summary>Decimal number.</summary>
    Number,
    /// <summary>Free text.</summary>
    Text,
    /// <summary>One of a fixed list.</summary>
    Choice
}

/// <summary>One driver-specific setup field.</summary>
/// <param name="Key">Property name in the driver's settings object.</param>
/// <param name="Type">Editor kind.</param>
/// <param name="LabelResourceKey">Localisation key of the label.</param>
/// <param name="Minimum">Lowest numeric value, if limited.</param>
/// <param name="Maximum">Highest numeric value, if limited.</param>
/// <param name="Choices">Values of a choice field.</param>
/// <param name="LockedWhileConnected">It cannot change while the slot's mount is connected.</param>
/// <param name="Default">What the driver uses when the slot saves nothing, as the editor shows it.</param>
/// <param name="Advanced">Seldom needed, so the editor folds it away.</param>
/// <param name="CommandSet">
/// A true or false field choosing the advanced command set (true) or the basic one (false). It is offered with the
/// connection, and shows basic while the connected mount's firmware lacks the advanced set.
/// </param>
/// <param name="OnPage">Chosen often enough to be on the setup page's mount card, not in the driver's dialog.</param>
public sealed record DriverSettingField(
    string Key,
    SettingFieldType Type,
    string LabelResourceKey,
    double? Minimum = null,
    double? Maximum = null,
    IReadOnlyList<string>? Choices = null,
    bool LockedWhileConnected = true,
    string? Default = null,
    bool Advanced = false,
    bool CommandSet = false,
    bool OnPage = false);

/// <summary>Describes a driver's setup fields so that one generic editor can render them.</summary>
public interface IDriverSettingsDescriptor
{
    /// <summary>Driver the fields belong to.</summary>
    string DriverId { get; }

    /// <summary>Fields in display order.</summary>
    IReadOnlyList<DriverSettingField> Fields { get; }
}
