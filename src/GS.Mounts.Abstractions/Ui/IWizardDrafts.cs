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

namespace GS.Mounts.Abstractions.Ui;

/// <summary>A slot as the setup wizard has it so far.</summary>
/// <param name="Slot">The slot being set up.</param>
/// <param name="Step">The step last reached, from 1.</param>
/// <param name="SavedUtc">When the draft was last kept.</param>
/// <param name="Settings">The whole slot as it would be, before <c>Finish</c>.</param>
public sealed record WizardDraft(int Slot, int Step, DateTime SavedUtc, SlotSettings Settings)
{
    /// <summary>The mount is said to stand at its home position.</summary>
    public bool HomeConfirmed { get; init; }

    /// <summary>The typed site is for this mount alone, and is not added to the site list.</summary>
    public bool ThisMountOnly { get; init; }

    /// <summary>The slot's settings as the draft was begun from them, to tell when they have changed.</summary>
    public string Basis { get; init; } = "";

    /// <summary>Something near the mount could be hit.</summary>
    public bool ObstacleNearby { get; init; }

    /// <summary>Running without limits was agreed to.</summary>
    public bool LimitsOffAccepted { get; init; }

    /// <summary>The sections imported from GSServer.</summary>
    public IReadOnlyList<ImportGroup> Imported { get; init; } = [];

    /// <summary>What an import left out or has to say, to be shown before Finish.</summary>
    public IReadOnlyList<string> ImportProblems { get; init; } = [];

    /// <summary>The mount chosen from the list of models, or null.</summary>
    public string? ModelName { get; init; }

    /// <summary>
    /// The drafts of the drivers and alignments chosen and then left, so that choosing one again brings back what was
    /// set or imported for it.
    /// </summary>
    public IReadOnlyDictionary<string, SlotSettings> Left { get; init; } = new Dictionary<string, SlotSettings>();

    /// <summary>The latitude the draft's park positions are for, or null before there is a site.</summary>
    public double? ParkLatitude { get; init; }
}

/// <summary>Keeps the wizard's unfinished work between visits.</summary>
public interface IWizardDrafts
{
    /// <summary>The slot's draft, or null if there is none that can be continued.</summary>
    WizardDraft? Get(int slot);

    /// <summary>Keeps a draft, in place of any the slot had.</summary>
    void Save(WizardDraft draft);

    /// <summary>Forgets a slot's draft.</summary>
    void Delete(int slot);
}
