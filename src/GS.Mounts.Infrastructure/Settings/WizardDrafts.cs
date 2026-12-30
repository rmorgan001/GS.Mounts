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
using System.Text.Json;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Ui;

namespace GS.Mounts.Infrastructure.Settings;

/// <summary>The setup wizard's drafts, a file a slot beside the settings files.</summary>
/// <param name="folder">The settings' folder.</param>
/// <param name="utcNow">The time now.</param>
public sealed class WizardDrafts(string folder, Func<DateTime> utcNow) : IWizardDrafts
{
    private static readonly TimeSpan Kept = TimeSpan.FromDays(7);

    private string File(int slot) =>
        Path.Combine(folder, string.Create(CultureInfo.InvariantCulture, $"wizard-draft-{slot}.json"));

    /// <inheritdoc />
    public WizardDraft? Get(int slot)
    {
        try
        {
            var draft = JsonSerializer.Deserialize<WizardDraft>(
                System.IO.File.ReadAllText(File(slot)), SettingsJson.Options);
            return draft is { Settings: not null } && draft.Slot == slot && utcNow() - draft.SavedUtc <= Kept
                ? Settled(draft)
                : null;
        }
        // A draft is a convenience: one that cannot be read is started over.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException
                                      or NotSupportedException or ArgumentException)
        {
            return null;
        }
    }

    // The draft with no saved position under the built-in one's name, as reading the settings leaves none. A limit that
    // names none of them by its exact spelling would be taken to park at the built-in one, so that draft is started
    // over.
    private static WizardDraft? Settled(WizardDraft draft)
    {
        // A file may hold null for what was left, or for one of them.
        SlotSettings?[] all = [draft.Settings, .. draft.Left?.Values ?? []];
        if (all.OfType<SlotSettings>().Any(s => SettingsReader.NamingNoSavedDefault(s).Any())) return null;
        return draft with
        {
            Settings = DefaultPark.Settle(draft.Settings),
            Left = draft.Left?.ToDictionary(
                kind => kind.Key, kind => kind.Value is { } slot ? DefaultPark.Settle(slot) : null!)!
        };
    }

    /// <inheritdoc />
    public void Save(WizardDraft draft)
    {
        Directory.CreateDirectory(folder);
        System.IO.File.WriteAllText(File(draft.Slot), JsonSerializer.Serialize(draft, SettingsJson.Options));
    }

    /// <inheritdoc />
    public void Delete(int slot) => System.IO.File.Delete(File(slot));
}
