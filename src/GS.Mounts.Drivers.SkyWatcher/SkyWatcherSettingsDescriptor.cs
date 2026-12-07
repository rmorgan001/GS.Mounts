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
using System.Text.Json;
using GS.Mounts.Abstractions.Drivers;
using GS.Mounts.Core.Domain;

namespace GS.Mounts.Drivers.SkyWatcher;

/// <summary>The Sky-Watcher driver's setup fields. A dot in a key names a field inside an object.</summary>
public sealed class SkyWatcherSettingsDescriptor : IDriverSettingsDescriptor
{
    /// <inheritdoc />
    public string DriverId => "SkyWatcher";

    /// <inheritdoc />
    public IReadOnlyList<DriverSettingField> Fields { get; } = Described(
    [
        new("mountType", SettingFieldType.Choice, "SkyWatcherMountType", Choices: Enum.GetNames<AlignmentMode>(),
            OnPage: true),
        new("advancedCommandSet", SettingFieldType.Boolean, "CommandSet", CommandSet: true),
        new("alternatePPec", SettingFieldType.Boolean, "SkyWatcherAlternatePPec", Advanced: true),
        new("encoders", SettingFieldType.Boolean, "SkyWatcherEncoders", OnPage: true),
        new("fullCurrent", SettingFieldType.Boolean, "SkyWatcherFullCurrent", Advanced: true),
        new("goToDecPulse", SettingFieldType.Boolean, "SkyWatcherGoToDecPulse", Advanced: true),
        new("st4GuideRate", SettingFieldType.Choice, "SkyWatcherSt4GuideRate", Choices: SkyWatcherSettings.St4Rates,
            Advanced: true),
        new("replyTimeoutMilliseconds", SettingFieldType.Integer, "SkyWatcherReplyTimeout", 50, 5000, Advanced: true),
        new("adaptiveReplyTimeout", SettingFieldType.Boolean, "SkyWatcherAdaptiveTimeout", Advanced: true),
        new("breakSteps", SettingFieldType.Integer, "SkyWatcherBreakSteps", 0, 100000, Advanced: true),
        new("customStepsAxis1", SettingFieldType.Integer, "SkyWatcherCustomStepsAxis1", 0, 100_000_000, Advanced: true),
        new("customStepsAxis2", SettingFieldType.Integer, "SkyWatcherCustomStepsAxis2", 0, 100_000_000, Advanced: true),
        new("customRaTrackingOffset", SettingFieldType.Integer, "SkyWatcherCustomRaTrackingOffset", -100_000, 100_000,
            Advanced: true)
    ]);

    // Every field shows what is in use when nothing is saved.
    private static IReadOnlyList<DriverSettingField> Described(DriverSettingField[] fields) =>
    [
        .. fields.Select(f => f with { Default = Default(f.Key) })
    ];

    /// <summary>The value a field has when a slot saves none.</summary>
    public static string Default(string key)
    {
        var element = JsonSerializer.SerializeToElement(new SkyWatcherSettings(), JsonSerializerOptions.Web);
        foreach (var part in key.Split('.')) element = element.GetProperty(part);
        return element.ToString();
    }
}
