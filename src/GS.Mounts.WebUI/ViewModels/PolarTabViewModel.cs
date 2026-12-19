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

namespace GS.Mounts.WebUI.ViewModels;

/// <summary>
/// A slot's Polar tab: what is saved for each of its two cards, and the copy that is being changed while a card is
/// turned over. Save writes the copy; Cancel drops it.
/// </summary>
public sealed class PolarTabViewModel(ISlotSetup setup, int slot)
{
    /// <summary>The saved settings of the pole-star clock.</summary>
    public PoleClockSettings PoleClock => setup.Get(slot).Polar.PoleClock;

    /// <summary>The saved settings of the drift alignment.</summary>
    public DriftSettings Drift => setup.Get(slot).Polar.Drift;

    /// <summary>The pole-star clock's settings as they are being changed; null when its back is not showing.</summary>
    public PoleClockSettings? PoleClockDraft { get; set; }

    /// <summary>The drift alignment's settings as they are being changed; null when its back is not showing.</summary>
    public DriftSettings? DriftDraft { get; set; }

    /// <summary>Why the pole-star clock's last save was refused, fit to show; null when it was not.</summary>
    public string? PoleClockError { get; private set; }

    /// <summary>Why the drift alignment's last save was refused, fit to show; null when it was not.</summary>
    public string? DriftError { get; private set; }

    /// <summary>The back of the pole-star clock is being shown: take a copy of what is saved.</summary>
    public void OpenPoleClock() => PoleClockDraft = PoleClock;

    /// <summary>The back of the drift alignment is being shown: take a copy of what is saved.</summary>
    public void OpenDrift() => DriftDraft = Drift;

    /// <summary>Saves the pole-star clock's copy, if it is being changed.</summary>
    public bool SavePoleClock() =>
        PoleClockDraft is { } draft
        && Write(s => s with { Polar = s.Polar with { PoleClock = draft } }, e => PoleClockError = e, () => PoleClockDraft = null);

    /// <summary>Saves the drift alignment's copy, if it is being changed.</summary>
    public bool SaveDrift() =>
        DriftDraft is { } draft
        && Write(s => s with { Polar = s.Polar with { Drift = draft } }, e => DriftError = e, () => DriftDraft = null);

    /// <summary>Drops the pole-star clock's copy.</summary>
    public void CancelPoleClock() => (PoleClockDraft, PoleClockError) = (null, null);

    /// <summary>Drops the drift alignment's copy.</summary>
    public void CancelDrift() => (DriftDraft, DriftError) = (null, null);

    // Each card writes only its own part, made to the settings as they are then, so that the other card's saved
    // settings, and anything changed in another window, are not lost.
    private bool Write(Func<SlotSettings, SlotSettings> change, Action<string?> error, Action done)
    {
        try
        {
            setup.Save(slot, change);
        }
        catch (Exception e)
        {
            error(e.Message);
            return false;
        }
        error(null);
        done();
        return true;
    }
}
