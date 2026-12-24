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
using GS.Mounts.Abstractions.Drivers;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Sites;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Domain;
using GS.Mounts.WebUI.ViewModels.Wizard;

namespace GS.Mounts.LocalServer.Tests;

internal sealed class WizardSetup : ISlotSetup
{
    public Dictionary<int, SlotSettings> Slots { get; } =
        Enumerable.Range(1, 6).ToDictionary(n => n, n => new SlotSettings { Slot = n });
    public HashSet<int> Connected { get; } = [];
    public List<SerialPortChoice> Ports { get; } = [];
    public string? Refusal { get; set; }
    public int Saves { get; private set; }

    /// <summary>The boxes both drivers have on their pages.</summary>
    public IReadOnlyList<DriverSettingField> Fields { get; set; } = [];

    public IReadOnlyList<DriverChoice> Drivers =>
        [new("Simulator", "Simulator", Fields, UsesPort: false),
         new("SkyWatcher", "SkyWatcher", Fields, NorthernDeclinationMirrored: true)];
    public bool SavesAreKept { get; set; } = true;
    public IReadOnlyList<SerialPortChoice> SerialPorts() => Ports;
    public SlotSettings Get(int slot) => Slots[slot];
    public bool IsConnected(int slot) => Connected.Contains(slot);

    public void Save(int slot, Func<SlotSettings, SlotSettings> change)
    {
        if (Refusal is not null) throw new InvalidOperationException(Refusal);
        Slots[slot] = change(Slots[slot]);
        Saves++;
    }
}

internal sealed class WizardSites : ISiteManager
{
    public List<Site> All { get; } = [];
    public IReadOnlyList<Site> GetAll() => All;
    public Site? Get(int id) => All.FirstOrDefault(s => s.Id == id);
    public Site Create(SiteInput input)
    {
        var site = new Site(All.Count + 1, input.Name, input.LatitudeDeg, input.LongitudeDeg, input.ElevationM,
            DateTime.UtcNow, DateTime.UtcNow, input.TemperatureC);
        All.Add(site);
        return site;
    }
    public Site Update(int id, SiteInput input) => throw new NotSupportedException();
    public void Delete(int id, SiteDeleteMode mode = SiteDeleteMode.RefuseIfInUse) => throw new NotSupportedException();
    public IReadOnlyList<int> SlotsUsing(int id) => [];
    public event EventHandler<SiteChange>? Changed { add { } remove { } }
    public string? Warning => null;
    public ObservingSite? Resolve(SlotSite? setting) => setting switch
    {
        { Mode: SiteMode.Linked, SiteId: { } id } when Get(id) is { } s =>
            new ObservingSite(s.LatitudeDeg, s.LongitudeDeg, s.ElevationM, s.TemperatureC),
        { Custom: { } own } => own.ToObservingSite(),
        _ => null
    };
}

internal sealed class WizardMemory : IWizardDrafts
{
    public Dictionary<int, WizardDraft> Kept { get; } = [];
    public WizardDraft? Get(int slot) => Kept.GetValueOrDefault(slot);
    public void Save(WizardDraft draft) => Kept[draft.Slot] = draft;
    public void Delete(int slot) => Kept.Remove(slot);
}

internal sealed class WizardImport : IGsServerImport
{
    public IReadOnlyList<ImportSource> Find() => [new ImportSource("user.config", "1.0", DateTime.UtcNow)];
    public IReadOnlyList<ImportSource> Mounts(int slot) => [];
    public (SlotSettings Settings, IReadOnlyList<ImportGroup> Groups, ImportReport Report) Fill(
        SlotSettings draft, ImportSource source) =>
        (draft with { Transport = new TransportSettings { Kind = TransportKind.Udp, Udp = new UdpEndpoint("10.0.0.7", 11880) } },
            [ImportGroup.Connection], new ImportReport([], ["a value not imported"], ["a note"]));
    public IImportPreview Preview(int slot, ImportSource source) => throw new NotSupportedException();
    public IImportPreview PreviewContent(int slot, string name, string content) => throw new NotSupportedException();
    public IImportPreview PreviewMount(int slot, ImportSource source) => throw new NotSupportedException();
    public IImportPreview PreviewFile(int slot, string name, string content) => throw new NotSupportedException();
    public void Apply(IImportPreview preview, IReadOnlyCollection<ImportGroup> groups) => throw new NotSupportedException();
}
