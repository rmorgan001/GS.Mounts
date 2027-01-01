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
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Core.Domain;
using GS.Mounts.Infrastructure.Logging;

namespace GS.Mounts.LocalServer.Sessions;

/// <summary>What a change of a setting means to a run of Gym.</summary>
public enum GymSettingKind
{
    /// <summary>Where the mount may go could differ: the run ends at once.</summary>
    Safety,
    /// <summary>What a test measures could differ: that test ends, and the run waits.</summary>
    Results,
    /// <summary>Nothing.</summary>
    Neither
}

/// <summary>Every setting of a mount as it was at one moment, by name.</summary>
/// <param name="Values">Each as text. Nested settings are named Parent.Child.</param>
public sealed record GymPrint(IReadOnlyDictionary<string, string> Values);

/// <summary>Compares the settings of a mount with those a run began with.</summary>
public static class GymSettingKinds
{
    /// <summary>The name in a <see cref="GymPrint"/> of the site in use, whatever the slot says of where it is from.</summary>
    public const string SiteInUse = "Site.InUse";

    // Each by its whole name, and not by how names begin: a new setting must come to be of the Safety kind until
    // somebody has put it here.
    internal static readonly IReadOnlySet<string> Results = new HashSet<string>
    {
        "GuideRates", "GuidePulses", "BaseRates", "RaTrackingOffset", "GotoPrecisionDegrees", "MinPulseRaMs",
        "MinPulseDecMs", "DecBacklashSteps", "MoveRates", "Pec",
        // Off, no curve is played.
        "ShowPecTab"
    };

    internal static readonly IReadOnlySet<string> Neither = new HashSet<string>
    {
        "DisplayName", "Voice", "VoiceWhenPhoneOnly", "VoicePrefix", "VoiceMuted", "VoiceName", "VoiceVolume", "Model3D",
        "Charts", "Snap", "Phd", "Polar", "Spiral", "Optics", "PageNotices", "Health", "HandGuide", "HandCenter",
        "HandFind", "HandSlew", "ConfirmPark", "ConfirmFindHome", "HomeWarning", "DisableKeysOnGoTo", "InstrumentName",
        "InstrumentDescription", "ShowChartsTab", "ShowSnapTab", "ShowModelTab", "ShowStatsTab", "ShowPolarTab",
        "ShowPointsTab",
        // Turned off it ends a run by a way of its own.
        "ShowGymTab",
        "Gym.WatchMinutes", "Gym.RestSeconds"
    };

    /// <summary>The kind of a setting. One that nobody has listed is of the <see cref="GymSettingKind.Safety"/> kind.</summary>
    /// <param name="name">Its name in a <see cref="GymPrint"/>.</param>
    public static GymSettingKind Of(string name)
    {
        var group = name.Split('.')[0];
        return Results.Contains(name) || Results.Contains(group) ? GymSettingKind.Results
            : Neither.Contains(name) || Neither.Contains(group) ? GymSettingKind.Neither
            : GymSettingKind.Safety;
    }

    /// <summary>Takes down every setting of a mount.</summary>
    /// <param name="slot">The settings.</param>
    /// <param name="site">The site in use: one edited on the Sites page need not change the slot.</param>
    public static GymPrint Print(SlotSettings slot, ObservingSite? site)
    {
        // A page and a run may be in different languages, and a number must read the same from both.
        var culture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        try
        {
            var values = new Dictionary<string, string>();
            foreach (var line in SettingsLines.Of(slot)) values[line.Method["set_".Length..]] = line.Message;
            values[SiteInUse] = site?.ToString() ?? "";
            return new GymPrint(values);
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
    }

    /// <summary>The settings that differ, each with its kind.</summary>
    public static IReadOnlyList<(string Name, GymSettingKind Kind)> Changed(GymPrint before, GymPrint after) =>
        // A group that is set for the first time, or no longer, has other names than it had.
        [.. before.Values.Keys.Union(after.Values.Keys)
            .Where(name => before.Values.GetValueOrDefault(name) != after.Values.GetValueOrDefault(name))
            .Select(name => (name, Of(name)))];
}
