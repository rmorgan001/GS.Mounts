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
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GS.Mounts.Abstractions.Ui;

namespace GS.Mounts.WebUI.ViewModels;

/// <summary>Every slot at a glance, and STOP ALL.</summary>
public sealed partial class OverviewViewModel(ISlotDirectory directory) : ObservableObject
{
    private IReadOnlyList<SlotOverview> _slots = [];

    public IReadOnlyList<SlotOverview> Slots
    {
        get => _slots;
        private set => SetProperty(ref _slots, value);
    }

    /// <summary>What is wrong with the settings file, or null.</summary>
    public string? Warning => directory.Warning;

    public void Refresh() => Slots = directory.Overview();

    /// <summary>The slot whose Amber and Red runs are being listed, or null.</summary>
    public int? EpisodesSlot { get; private set; }

    /// <summary>Lists each Amber or Red run of a slot.</summary>
    public void ShowEpisodes(int slot) => EpisodesSlot = slot;

    /// <summary>Puts the list away.</summary>
    public void CloseEpisodes() => EpisodesSlot = null;

    /// <summary>Clears one slot's record of what its health did, for every viewer, and reads again.</summary>
    public void ClearEpisodes(int slot)
    {
        directory.ClearEpisodes(slot);
        if (EpisodesSlot == slot) EpisodesSlot = null;
        Refresh();
    }

    /// <summary>The slot whose health is being shown, or null.</summary>
    public int? HealthSlot { get; private set; }

    /// <summary>Shows how a slot's health was found.</summary>
    public void ShowHealth(int slot) => HealthSlot = slot;

    /// <summary>Puts it away.</summary>
    public void CloseHealth() => HealthSlot = null;

    [RelayCommand]
    private void StopAll()
    {
        directory.StopAll();
        Refresh();
    }
}
