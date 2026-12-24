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
using GS.Mounts.Abstractions.Sites;
using GS.Mounts.Abstractions.Ui;

namespace GS.Mounts.WebUI.ViewModels;

/// <summary>
/// A slot's Polar tab: what is saved for each of its two cards, and the copy that is being changed while a card is
/// turned over. Save writes the copy; Cancel drops it.
/// </summary>
public sealed class PolarTabViewModel(ISlotSetup setup, int slot, ISiteManager? sites = null)
{
    /// <summary>The saved settings of the pole-star clock.</summary>
    public PoleClockSettings PoleClock => setup.Get(slot).Polar.PoleClock;

    /// <summary>The saved settings of the drift alignment.</summary>
    public DriftSettings Drift => setup.Get(slot).Polar.Drift;

    /// <summary>The saved settings of the pointing model.</summary>
    public PointingModelSettings PointingModel => setup.Get(slot).Polar.PointingModel;

    /// <summary>The pointing model's settings as they are being changed; null when its back is not showing.</summary>
    public PointingModelSettings? PointingDraft { get; set; }

    /// <summary>Why the pointing model's last save was refused, fit to show; null when it was not.</summary>
    public string? PointingError { get; private set; }

    /// <summary>The back of the pointing model is being shown: take a copy of what is saved.</summary>
    public void OpenPointing() => PointingDraft = PointingModel;

    /// <summary>Saves the pointing model's copy, if it is being changed.</summary>
    public bool SavePointing() =>
        PointingDraft is { } draft
        && Write(s => s with { Polar = s.Polar with { PointingModel = draft with { ActiveModel = s.Polar.PointingModel.ActiveModel } } }, e => PointingError = e, () => PointingDraft = null);

    /// <summary>Drops the pointing model's copy.</summary>
    public void CancelPointing() => (PointingDraft, PointingError) = (null, null);

    /// <summary>The pole-star clock's settings as they are being changed; null when its back is not showing.</summary>
    public PoleClockSettings? PoleClockDraft { get; set; }

    /// <summary>The saved site picked on the back of the pole-star clock; null to leave the mount's as it is.</summary>
    public int? SiteDraft { get; set; }

    /// <summary>The mount's site as it is saved.</summary>
    public SlotSite? Site => setup.Get(slot).Site;

    /// <summary>The drift alignment's settings as they are being changed; null when its back is not showing.</summary>
    public DriftSettings? DriftDraft { get; set; }

    /// <summary>Why the pole-star clock's last save was refused, fit to show; null when it was not.</summary>
    public string? PoleClockError { get; private set; }

    /// <summary>Why the drift alignment's last save was refused, fit to show; null when it was not.</summary>
    public string? DriftError { get; private set; }

    /// <summary>The back of the pole-star clock is being shown: take a copy of what is saved.</summary>
    public void OpenPoleClock() => (PoleClockDraft, SiteDraft) = (PoleClock, null);

    /// <summary>The back of the drift alignment is being shown: take a copy of what is saved.</summary>
    public void OpenDrift() => DriftDraft = Drift;

    /// <summary>Saves the pole-star clock's copy, if it is being changed.</summary>
    public bool SavePoleClock()
    {
        if (PoleClockDraft is not { } draft) return false;
        // Another window may have deleted it since it was picked: a mount linked to it could not connect.
        if (SiteDraft is { } picked && sites is not null && sites.Get(picked) is null)
        {
            (PoleClockError, SiteDraft) = ("That site has been deleted: pick another", null);
            return false;
        }
        return Write(s => s with
        {
            Polar = s.Polar with { PoleClock = draft },
            Site = SiteDraft is { } site ? SlotSite.LinkedTo(site) : s.Site
        }, e => PoleClockError = e, () => (PoleClockDraft, SiteDraft) = (null, null));
    }

    /// <summary>Saves the drift alignment's copy, if it is being changed.</summary>
    public bool SaveDrift() =>
        DriftDraft is { } draft
        && Write(s => s with { Polar = s.Polar with { Drift = draft } }, e => DriftError = e, () => DriftDraft = null);

    /// <summary>Drops the pole-star clock's copy.</summary>
    public void CancelPoleClock() => (PoleClockDraft, SiteDraft, PoleClockError) = (null, null, null);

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
