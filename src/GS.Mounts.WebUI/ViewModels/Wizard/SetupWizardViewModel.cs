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
using CommunityToolkit.Mvvm.ComponentModel;
using GS.Mounts.Abstractions;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Sites;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Pointing;

namespace GS.Mounts.WebUI.ViewModels.Wizard;

/// <summary>The setup wizard: five steps over a draft, saved to the slot only at <see cref="Finish"/>.</summary>
public sealed class SetupWizardViewModel : ObservableObject
{
    /// <summary>The last step, the summary.</summary>
    public const int Steps = 5;

    private readonly ISlotSetup _setup;
    private readonly IWizardDrafts _drafts;
    private readonly ISiteManager _sites;
    private readonly IGsServerImport? _import;
    private readonly Func<DateTime> _utcNow;
    private WizardDraft? _kept;

    /// <summary>A wizard for a slot, on a fresh draft until <see cref="ContinueDraft"/>.</summary>
    public SetupWizardViewModel(
        ISlotSetup setup, IWizardDrafts drafts, ISiteManager sites, int slot, Func<DateTime> utcNow,
        IGsServerImport? import = null)
    {
        _import = import;
        (_setup, _drafts, _sites, _utcNow) = (setup, drafts, sites, utcNow);
        // A draft begun before the slot was changed elsewhere would put the old settings back.
        _kept = drafts.Get(slot) is { } kept && kept.Basis == WizardRules.Fingerprint(setup.Get(slot)) ? kept : null;
        Draft = WizardRules.Start(slot, setup.Get(slot), utcNow());
        Connection = new ConnectionEntry(setup.SerialPorts, () => Draft.Settings.Transport);
        Connection.Show(Draft.Settings.Transport);
    }

    /// <summary>The work so far; its step is the furthest reached.</summary>
    public WizardDraft Draft { get; private set; }

    /// <summary>The step shown, from 1.</summary>
    public int Step { get; private set; } = 1;

    /// <summary>There is unfinished work to take up.</summary>
    public bool CanContinueDraft => _kept is not null;

    /// <summary>Why the last Finish did not save.</summary>
    public string? ErrorMessage { get; private set; }

    /// <summary>Takes up the unfinished work where it was left.</summary>
    public void ContinueDraft()
    {
        if (_kept is null) return;
        (Draft, _kept) = (_kept, null);
        Step = Math.Clamp(Draft.Step, 1, Steps);
        Connection.Show(Draft.Settings.Transport);
        Changed();
    }

    /// <summary>Changes the slot being drafted.</summary>
    public void Change(Func<SlotSettings, SlotSettings> change) =>
        Answer(d => d with { Settings = change(d.Settings) });

    /// <summary>Changes the draft, the wizard's own answers included.</summary>
    public void Answer(Func<WizardDraft, WizardDraft> change)
    {
        Draft = change(Draft);
        ErrorMessage = null;
        Changed();
    }

    /// <summary>What is wrong with the step shown.</summary>
    public IReadOnlyList<string> Problems => ProblemsOf(Step);

    /// <summary>The step shown is complete and can be left.</summary>
    public bool CanGoNext => Step < Steps && Complete(Step) && Problems.Count == 0;

    /// <summary>Goes on to the next step and keeps the draft.</summary>
    public bool Next()
    {
        if (!CanGoNext) return false;
        if (Step == 2 && !KeepSite()) return false;
        Step++;
        Draft = Draft with { Step = Math.Max(Draft.Step, Step), SavedUtc = _utcNow() };
        _kept = null;
        _drafts.Save(Draft);
        Changed();
        return true;
    }

    /// <summary>Goes back a step.</summary>
    public void Back() => GoTo(Step - 1);

    /// <summary>Goes to a step already reached.</summary>
    public void GoTo(int step)
    {
        Step = Math.Clamp(step, 1, Draft.Step);
        Changed();
    }

    /// <summary>Saves the slot. False, with a message, when it cannot be.</summary>
    public bool Finish()
    {
        ErrorMessage = null;
        try
        {
            var name = SlotLabel.ChooserName(Draft.Slot);
        if (Draft.Basis != WizardRules.Fingerprint(_setup.Get(Draft.Slot)))
        {
            ErrorMessage = "The slot's settings have changed since the wizard began; cancel and start again";
            Changed();
            return false;
        }
            if (_setup.IsConnected(Draft.Slot))
                throw new InvalidOperationException($"{name} is connected: disconnect it, then finish");
            for (var step = 1; step < Steps; step++)
            {
                if (Complete(step) && ProblemsOf(step).Count == 0) continue;
                throw new InvalidOperationException(ProblemsOf(step).FirstOrDefault() ?? $"Step {step} is not complete");
            }
            _setup.Save(Draft.Slot, latest => WizardRules.ApplyTo(Draft, latest, Latitude));
            _drafts.Delete(Draft.Slot);
            Done = true;
            _setup.Announce(Draft.Slot, MountAnnouncement.SettingsSaved);
            return true;
        }
        catch (Exception e)
        {
            // Whatever refused the settings, the message is for the person setting up.
            ErrorMessage = e.Message;
            return false;
        }
        finally
        {
            Changed();
        }
    }

    /// <summary>Drops the draft; the slot is as it was.</summary>
    public void Cancel() => _drafts.Delete(Draft.Slot);

    private double Latitude => _sites.Resolve(Draft.Settings.Site)?.LatitudeDegrees ?? 0;

    private bool Complete(int step)
    {
        var slot = Draft.Settings;
        return step switch
        {
            1 => _setup.Drivers.FirstOrDefault(d => d.DriverId == slot.DriverId) is { } driver
                 && (!driver.UsesPort || slot.Transport is { } t && (t.Kind == TransportKind.Udp
                     ? !string.IsNullOrWhiteSpace(t.Udp?.Address)
                     : t.Usb is not null || !string.IsNullOrWhiteSpace(t.FallbackPort))),
            2 => _sites.Resolve(slot.Site) is { } site && (site.LatitudeDegrees, site.LongitudeDegrees) != (0, 0),
            3 => Draft.HomeConfirmed,
            4 => slot.LimitActions.On || Draft.LimitsOffAccepted,
            _ => true
        };
    }

    private IReadOnlyList<string> ProblemsOf(int step)
    {
        var next = WizardRules.ApplyTo(Draft, _setup.Get(Draft.Slot), Latitude);
        List<string> problems =
        [
            .. SettingsValidator.Check(next).Where(p => WizardRules.StepOf(p.Path) == step).Select(p => p.Message)
        ];
        if (step == 2 && !Draft.ThisMountOnly && Draft.Settings.Site is { Mode: SiteMode.Custom, Custom: var own }
            && string.IsNullOrWhiteSpace(own?.Name))
            problems.Add("Give the site a name, or tick Use for this mount only");
        if (step == 1 && ConnectionError is not null) problems.Add(ConnectionError);
        return problems;
    }

    /// <summary>What to know of the step that does not stop it: another mount is set up on this port.</summary>
    public IReadOnlyList<string> Warnings
    {
        get
        {
            if (Step != 1) return [];
            var next = WizardRules.ApplyTo(Draft, _setup.Get(Draft.Slot), Latitude);
            bool UsesPort(SlotSettings of) => _setup.Drivers.FirstOrDefault(d => d.DriverId == of.DriverId)?.UsesPort ?? true;
            if (!UsesPort(next)) return [];
            var others = Enumerable.Range(1, SlotSettings.SlotCount).Select(_setup.Get)
                .Where(s => s.IsConfigured && UsesPort(s));
            return SettingsValidator.SharedConnection(next, others) is { } shared ? [shared] : [];
        }
    }

    private void Changed() => OnPropertyChanged(string.Empty);

    // A typed site that is not for this mount alone joins the site list, once: the slot is then linked to it.
    private bool KeepSite()
    {
        if (Draft.ThisMountOnly || Draft.Settings.Site is not { Mode: SiteMode.Custom, Custom: { } own }) return true;
        try
        {
            var made = _sites.Create(new SiteInput(
                own.Name!.Trim(), own.LatitudeDeg, own.LongitudeDeg, own.ElevationM, own.TemperatureC));
            Change(s => s with { Site = SlotSite.LinkedTo(made.Id) });
            return true;
        }
        catch (Exception e)
        {
            ErrorMessage = e.Message;
            Changed();
            return false;
        }
    }

    // ---- Step 1 ------------------------------------------------------------------------------------------

    /// <summary>The port and network boxes.</summary>
    public ConnectionEntry Connection { get; }

    /// <summary>Why the connection as typed cannot be used, or null.</summary>
    public string? ConnectionError { get; private set; }

    /// <summary>The drivers to choose from.</summary>
    public IReadOnlyList<DriverChoice> Drivers => _setup.Drivers;

    /// <summary>The chosen driver reaches its mount through a port or the network.</summary>
    public bool NeedsConnection =>
        _setup.Drivers.FirstOrDefault(d => d.DriverId == Draft.Settings.DriverId)?.UsesPort ?? false;

    /// <summary>The ports to choose from, those of adapters this kind of mount has used before first.</summary>
    public IReadOnlyList<PortOption> Ports
    {
        get
        {
            var seen = Enumerable.Range(1, SlotSettings.SlotCount).Select(_setup.Get)
                .Where(s => s.DriverId == Draft.Settings.DriverId).Select(s => s.Transport?.Usb)
                .OfType<UsbAdapter>().ToHashSet();
            return [.. Connection.PortOptions.OrderByDescending(p => Adapter(p.Port) is { } a && seen.Contains(a))];
        }
    }

    /// <summary>The USB adapter on a port, if it has one.</summary>
    public UsbAdapter? Adapter(string port) => Connection.Present.FirstOrDefault(p => p.Port == port)?.Adapter;

    /// <summary>Chooses the kind of mount.</summary>
    public void SetDriver(string driver) => Change(s => WizardRules.Retype(
        s, _setup.Get(Draft.Slot), driver.Length == 0 ? null : driver, WizardRules.ModeOf(s)));

    /// <summary>Chooses the alignment.</summary>
    public void SetAlignment(AlignmentMode mode) => Change(s =>
    {
        var next = WizardRules.Retype(s, _setup.Get(Draft.Slot), s.DriverId, mode);
        var mount = mode == AlignmentMode.Polar ? Model3DMount.Fork
            : next.Model3D.Mount == Model3DMount.Fork ? Model3DMount.Eq6rPro
            : next.Model3D.Mount;
        return next with { Model3D = next.Model3D with { Mount = mount } };
    });

    /// <summary>Chooses the mount drawn in 3D.</summary>
    public void SetMount(Model3DMount mount) => Change(s => s with { Model3D = s.Model3D with { Mount = mount } });

    /// <summary>Takes up the connection boxes.</summary>
    public void ApplyConnection()
    {
        try
        {
            ConnectionError = null;
            // Boxes as they were leave the draft as it is; it, not the slot, is what they were filled from.
            if (!Connection.Changed)
            {
                Changed();
                return;
            }
            var typed = Connection.Typed(Draft.Settings.Transport);
            if (typed is not null) Connection.Keep();
            Change(s => s with { Transport = typed });
        }
        catch (FormatException e)
        {
            ConnectionError = e.Message;
            Changed();
        }
    }

    /// <summary>Lists the serial ports again.</summary>
    public void RefreshPorts()
    {
        try
        {
            Connection.RefreshPorts();
        }
        catch (Exception e)
        {
            ErrorMessage = e.Message;
        }
        Changed();
    }

    /// <summary>What can be imported: GSServer's settings, and the other mounts set up.</summary>
    public IReadOnlyList<ImportSource> ImportSources =>
        _import is null ? [] : [.. _import.Find(), .. _import.Mounts(Draft.Slot)];

    /// <summary>Puts an import's settings in the draft; nothing is saved until <see cref="Finish"/>.</summary>
    public void Import(ImportSource source)
    {
        try
        {
            var (filled, groups, report) = _import!.Fill(Draft.Settings, source);
            // What an earlier import put in the draft is still there, and still to be saved.
            Answer(d => d with
            {
                Settings = filled, Imported = [.. d.Imported.Union(groups).Order()],
                ImportProblems = [.. report.Rejected, .. report.Notes]
            });
            Connection.Show(filled.Transport);
            ConnectionError = null;
        }
        catch (Exception e)
        {
            ErrorMessage = e.Message;
        }
        Changed();
    }

    // ---- Step 2 ------------------------------------------------------------------------------------------

    /// <summary>The saved sites.</summary>
    public IReadOnlyList<Site> SavedSites => _sites.GetAll();

    /// <summary>The place chosen or typed, or null.</summary>
    public ObservingSite? Place => _sites.Resolve(Draft.Settings.Site);

    /// <summary>The name of the place chosen or typed.</summary>
    public string PlaceName => Draft.Settings.Site switch
    {
        { Mode: SiteMode.Linked, SiteId: { } id } => _sites.Get(id)?.Name ?? "",
        { Custom: { } own } => own.Name ?? "",
        _ => ""
    };

    /// <summary>What was typed for a site: name, latitude, longitude, elevation; null before anything is.</summary>
    public (string? Name, string? Latitude, string? Longitude, string? Elevation) Typed { get; private set; }

    /// <summary>The GPS clock and this computer's disagreed by more than two seconds.</summary>
    public bool GpsClockOff { get; private set; }

    /// <summary>Chooses a saved site.</summary>
    public void ChooseSite(int id) => Answer(d => d with
    {
        ThisMountOnly = false, Settings = d.Settings with { Site = SlotSite.LinkedTo(id) }
    });

    /// <summary>Takes a typed site; without a latitude and longitude there is none yet.</summary>
    public void TypeSite(string name, string latitude, string longitude, string elevation)
    {
        Typed = (name, latitude, longitude, elevation);
        var culture = CultureInfo.CurrentCulture;
        CustomSite? own = null;
        if (CoordinateText.TryParse(latitude, CoordinateAxis.Latitude, culture, out var north)
            && CoordinateText.TryParse(longitude, CoordinateAxis.Longitude, culture, out var east))
        {
            double.TryParse(elevation, NumberStyles.Float, culture, out var height);
            own = new CustomSite
            {
                Name = name.Trim().Length == 0 ? null : name.Trim(),
                LatitudeDeg = north, LongitudeDeg = east, ElevationM = height
            };
        }
        Change(s => s with { Site = own is null ? null : SlotSite.Of(own) });
    }

    /// <summary>Takes the place from a GPS fix, keeping the name typed.</summary>
    public void UseFix(GpsFix fix)
    {
        var culture = CultureInfo.CurrentCulture;
        GpsClockOff = (fix.Utc - fix.PcUtc).Duration() > TimeSpan.FromSeconds(2);
        TypeSite(Typed.Name ?? "", fix.LatitudeDeg.ToString("0.######", culture),
            fix.LongitudeDeg.ToString("0.######", culture),
            fix.ElevationM?.ToString("0.#", culture) ?? Typed.Elevation ?? "");
    }

    // ---- Steps 3 to 5 ------------------------------------------------------------------------------------

    /// <summary>The park positions to choose from.</summary>
    public IReadOnlyList<string> ParkNames => Draft.Settings.Park.Positions is { Count: > 0 } positions
        ? [.. positions.Select(p => p.Name)]
        : ["Home"];

    /// <summary>The axis travel in force: as written, or the alignment's own.</summary>
    public AxisTravelSettings Travel
    {
        get
        {
            if (Draft.Settings.AxisTravel is { } own) return own;
            var mode = WizardRules.ModeOf(Draft.Settings);
            if (mode == AlignmentMode.Polar) return new AxisTravelSettings(115, -90, 90);
            var usual = new GeometryOptions(mode, Latitude);
            return new AxisTravelSettings(usual.AxisLimitXDegrees, usual.LowerLimitYDegrees, usual.UpperLimitYDegrees);
        }
    }

    /// <summary>The slot has been saved.</summary>
    public bool Done { get; private set; }
}
