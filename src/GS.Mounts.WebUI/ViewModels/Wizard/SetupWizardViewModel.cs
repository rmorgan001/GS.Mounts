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
using System.Text.Json.Nodes;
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

    // How long the home tick of a draft still holds.
    private static readonly TimeSpan StillAtHome = TimeSpan.FromMinutes(10);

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
        // A site moved across the equator since the mount last connected has left a turn owed, which is made here.
        Draft = Moved(Draft);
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
        // Some time on, or parked, the mount may no longer be at home. A refresh straight after keeps the tick.
        var moved = _utcNow() - _kept.SavedUtc > StillAtHome || _setup.Get(_kept.Slot).Park.AtPark;
        (Draft, _kept) = (Moved(moved ? _kept with { HomeConfirmed = false } : _kept), null);
        Step = Math.Clamp(Draft.Step, 1, Draft.HomeConfirmed ? Steps : 3);
        Connection.Show(Draft.Settings.Transport);
        Changed();
    }

    /// <summary>Changes the slot being drafted.</summary>
    public void Change(Func<SlotSettings, SlotSettings> change) =>
        Answer(d => d with { Settings = change(d.Settings) });

    /// <summary>Changes the draft, the wizard's own answers included.</summary>
    public void Answer(Func<WizardDraft, WizardDraft> change)
    {
        var confirmed = Draft.HomeConfirmed;
        Draft = Moved(change(Draft));
        if (Draft.HomeConfirmed && !confirmed) _parkedWhenConfirmed = _setup.Get(Draft.Slot).Park.AtPark;
        ErrorMessage = null;
        Changed();
    }

    private bool _parkedWhenConfirmed;

    private bool Mirrored(string? driver) =>
        _setup.Drivers.FirstOrDefault(d => d.DriverId == driver)?.NorthernDeclinationMirrored ?? false;

    // Park positions follow the site as it is chosen, so that what the steps show is what is saved.
    private WizardDraft Moved(WizardDraft draft)
    {
        if (_sites.Resolve(draft.Settings.Site)?.LatitudeDegrees is not { } latitude) return draft;
        var south = latitude < 0;
        if (draft.ParkLatitude == latitude && draft.Settings.Park.South == south) return draft;
        // Until the draft has followed a site, the slot's own note of the hemisphere, and a fork's of its latitude,
        // says what its positions are for.
        var was = draft.ParkLatitude ?? WizardRules.MadeFor(draft.Settings, latitude);
        return draft with
        {
            ParkLatitude = latitude, Settings = There(draft.Settings, was, latitude),
            Left = draft.Left.ToDictionary(kind => kind.Key, kind => There(kind.Value, was, latitude))
        };
    }

    // A slot's positions moved from one latitude to another, and noted as made for it.
    private SlotSettings There(SlotSettings slot, double was, double latitude)
    {
        var moved = WizardRules.Move(slot, was, latitude, Mirrored(slot.DriverId));
        return moved with { Park = moved.Park with { South = latitude < 0 } };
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
        try
        {
            _drafts.Save(Draft);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            ErrorMessage = $"Your work so far could not be kept: {e.Message}";
        }
        Changed();
        return true;
    }

    /// <summary>Goes back a step.</summary>
    public void Back() => GoTo(Step - 1);

    /// <summary>Goes to a step already reached.</summary>
    public void GoTo(int step)
    {
        // Nothing past step 3 is shown until the mount is said to be at home.
        Step = Math.Clamp(step, 1, Draft.HomeConfirmed ? Draft.Step : Math.Min(Draft.Step, 3));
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
            if (_setup.Get(Draft.Slot).Park.AtPark && !_parkedWhenConfirmed)
            {
                Answer(d => d with { HomeConfirmed = false });
                Step = Math.Min(Step, 3);
                throw new InvalidOperationException(
                    $"{name} has been parked since you said it was at home: check where it stands and tick that again");
            }
            for (var step = 1; step < Steps; step++)
            {
                if (Complete(step) && ProblemsOf(step).Count == 0) continue;
                throw new InvalidOperationException(ProblemsOf(step).FirstOrDefault() ?? $"Step {step} is not complete");
            }
            // The browser's Back can pass step 2 by without its new site being saved.
            if (!KeepSite()) return false;
            // A saved site edited elsewhere since the last answer has moved the mount too.
            Draft = Moved(Draft);
            _setup.Save(Draft.Slot, latest => WizardRules.ApplyTo(Draft, latest, Latitude));
            Done = true;
            NotKept = !_setup.SavesAreKept;
            Forget();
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
    public void Cancel() => Forget();

    // A draft left behind is only offered again, so one that cannot be deleted stops nothing.
    private void Forget()
    {
        try
        {
            _drafts.Delete(Draft.Slot);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The slot has changed by now if it was saved, which alone stops the draft being offered.
        }
    }

    /// <summary>The slot's settings are held in memory only and lost when the server closes.</summary>
    public bool NotKept { get; private set; }

    /// <summary>What Finish will do that the steps do not show.</summary>
    public IReadOnlyList<string> Notes
    {
        get
        {
            var latest = _setup.Get(Draft.Slot);
            if (!latest.IsConfigured) return [];
            List<string> notes = [];
            var next = WizardRules.ApplyTo(Draft, latest, Latitude);
            if ((latest.Park.South ?? _sites.Resolve(latest.Site)?.LatitudeDegrees < 0) is { } was && was != Latitude < 0
                && WizardRules.ModeOf(next) != AlignmentMode.AltAz && latest.Park.Positions.Count > 0)
                notes.Add("The park positions are turned for the other hemisphere: check each one before leaving " +
                          "the mount to park there");
            if (latest.Watchdog.ParkName is { } watched && next.Watchdog.ParkName != watched)
                notes.Add($"The watchdog parked at {watched}, which this mount no longer has: it will use the chosen " +
                          "park position");
            return notes;
        }
    }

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
            4 => !LimitsNeedAccepting || Draft.LimitsOffAccepted,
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
        if (step == 2 && _siteError is not null && Draft.Settings.Site?.Mode != SiteMode.Linked) problems.Add(_siteError);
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
        // A saved site typed out again is that site.
        if (_sites.GetAll().FirstOrDefault(s =>
                s.Name.Equals(own.Name?.Trim(), StringComparison.OrdinalIgnoreCase) && SamePlace(s, own)) is { } known)
        {
            Change(s => s with { Site = SlotSite.LinkedTo(known.Id) });
            return true;
        }
        try
        {
            var made = _sites.Create(new SiteInput(
                own.Name!.Trim(), own.LatitudeDeg, own.LongitudeDeg, own.ElevationM, own.TemperatureC, own.Horizon));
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

    private static bool SamePlace(Site saved, CustomSite place) =>
        Math.Abs(saved.LatitudeDeg - place.LatitudeDeg) <= 0.000001
        && Math.Abs(saved.LongitudeDeg - place.LongitudeDeg) <= 0.000001
        && Math.Abs(saved.ElevationM - place.ElevationM) <= 1;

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
    public void SetDriver(string driver) =>
        Retype(driver.Length == 0 ? null : driver, WizardRules.ModeOf(Draft.Settings));

    /// <summary>Chooses the alignment.</summary>
    public void SetAlignment(AlignmentMode mode)
    {
        Retype(Draft.Settings.DriverId, mode);
        var drawn = Draft.Settings.Model3D.Mount;
        SetMount(mode == AlignmentMode.Polar ? Model3DMount.Fork
            : drawn == Model3DMount.Fork ? Model3DMount.Eq6rPro
            : drawn);
        // A name from the list goes with the alignments the mount can have.
        if (mode == AlignmentMode.Polar || mode != AlignmentMode.GermanPolar && !ModelGoesEitherWay)
            Answer(d => d with { ModelName = null });
    }

    /// <summary>Chooses the mount by name, which tells its alignment unless it is used either way.</summary>
    public void SetModel(string name)
    {
        var found = WizardRules.Models.FirstOrDefault(m => m.Name == name);
        if (found.Name is null)
        {
            Answer(d => d with { ModelName = null });
            return;
        }
        if (!found.EitherWay) SetAlignment(AlignmentMode.GermanPolar);
        SetMount(found.Mount);
        Answer(d => d with { ModelName = name });
    }

    /// <summary>The mount chosen is used equatorial or alt-azimuth, so the alignment has to be checked.</summary>
    public bool ModelGoesEitherWay => WizardRules.Models.Any(m => m.Name == Draft.ModelName && m.EitherWay);

    // Another driver or alignment: what was set for it before comes back, and the home tick goes.
    private void Retype(string? driver, AlignmentMode mode)
    {
        var was = Draft.Settings;
        if (driver == was.DriverId && mode == WizardRules.ModeOf(was)) return;
        var left = new Dictionary<string, SlotSettings>(Draft.Left)
        {
            [$"{was.DriverId}|{WizardRules.ModeOf(was)}"] = was
        };
        var next = WizardRules.Retype(was, _setup.Get(Draft.Slot), driver, mode);
        if (left.TryGetValue($"{driver}|{mode}", out var before))
            next = next with
            {
                DriverSettings = (JsonObject)before.DriverSettings.DeepClone(), Park = before.Park,
                HomePosition = before.HomePosition, AxisTravel = before.AxisTravel,
                AutoHomeSensor = before.AutoHomeSensor,
                LimitActions = next.LimitActions with
                {
                    Meridian = before.LimitActions.Meridian, MeridianPark = before.LimitActions.MeridianPark,
                    Horizon = before.LimitActions.Horizon, HorizonPark = before.LimitActions.HorizonPark
                }
            };
        // The example site goes when a real mount takes the simulator's place, and comes back with the simulator.
        var saved = _setup.Get(Draft.Slot);
        if (ExampleSite.IsStillOn(saved, _sites))
        {
            if (ExampleSite.IsReal(driver) && next.Site == saved.Site) next = next with { Site = null };
            else if (driver == ExampleSite.SimulatorDriver && next.Site is null) next = next with { Site = saved.Site };
        }
        Answer(d => d with { Settings = next, Left = left, HomeConfirmed = false });
    }

    /// <summary>The example site was taken away from a real mount, and none has been chosen in its place.</summary>
    public bool ExampleSiteRemoved =>
        Draft.Settings.Site is null && ExampleSite.IsReal(Draft.Settings.DriverId)
        && ExampleSite.IsStillOn(_setup.Get(Draft.Slot), _sites);

    /// <summary>The steps a revolution saved in place of the mount's own, or null.</summary>
    public (long Axis1, long Axis2)? CustomGearing
    {
        get
        {
            long Steps(string key) => long.TryParse(Draft.Settings.DriverSettings[key]?.ToString(),
                NumberStyles.Integer, CultureInfo.InvariantCulture, out var steps)
                ? steps
                : 0;
            var (one, two) = (Steps("customStepsAxis1"), Steps("customStepsAxis2"));
            return one > 0 || two > 0 ? (one, two) : null;
        }
    }

    /// <summary>Goes back to the gearing the mount reports.</summary>
    public void ClearCustomGearing() => Change(s =>
    {
        var settings = (JsonObject)s.DriverSettings.DeepClone();
        settings.Remove("customStepsAxis1");
        settings.Remove("customStepsAxis2");
        return s with { DriverSettings = settings };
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
            var before = Draft.Settings;
            var (filled, groups, report) = _import!.Fill(before, source);
            filled = filled with { Park = WizardRules.Chosen(filled.Park) };
            if (groups.Contains(ImportGroup.Site) && _sites.Resolve(filled.Site) is { } place
                && _sites.GetAll().FirstOrDefault(s => SamePlace(s, CustomSite.From(place))) is { } known)
                filled = filled with { Site = SlotSite.LinkedTo(known.Id) };
            var latitude = _sites.Resolve(filled.Site)?.LatitudeDegrees;
            // The latitude the draft's positions were for until now.
            var from = latitude is { } to ? Draft.ParkLatitude ?? WizardRules.MadeFor(before, to) : (double?)null;
            // What was imported is already for its own site; the positions that were here before move to it, unless
            // the import turned them itself, which its note of the hemisphere shows.
            if (latitude is { } now && filled.Park.South == before.Park.South && from is { } was && now != was)
            {
                var there = WizardRules.Move(before, was, now, Mirrored(before.DriverId));
                var moved = there.Park.Positions;
                filled = filled with
                {
                    HomePosition = filled.HomePosition == before.HomePosition ? there.HomePosition : filled.HomePosition,
                    Park = filled.Park with
                    {
                        Positions =
                        [
                            .. filled.Park.Positions.Select(p => before.Park.Positions.Contains(p)
                                ? moved.First(m => m.Name == p.Name)
                                : p)
                        ]
                    }
                };
            }
            Typed = default;
            _siteError = null;
            // What an earlier import put in the draft is still there, and still to be saved.
            Answer(d => d with
            {
                Settings = filled, ParkLatitude = latitude ?? d.ParkLatitude,
                // The import knows nothing of a kind of mount left behind, whose positions move to the site too.
                Left = latitude is { } stands && from is { } made
                    ? d.Left.ToDictionary(kind => kind.Key, kind => There(kind.Value, made, stands))
                    : d.Left,
                Imported = [.. d.Imported.Union(groups).Order()],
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
    public void ChooseSite(int id)
    {
        _siteError = null;
        Answer(d => d with
        {
            ThisMountOnly = false, Settings = d.Settings with { Site = SlotSite.LinkedTo(id) }
        });
    }

    // Why a typed box cannot be read.
    private string? _siteError;
    private double? _temperature;

    /// <summary>Takes a typed site; without a latitude and longitude there is none yet.</summary>
    public void TypeSite(string name, string latitude, string longitude, string elevation)
    {
        Typed = (name, latitude, longitude, elevation);
        var culture = CultureInfo.CurrentCulture;
        var readLatitude = CoordinateText.TryParse(latitude, CoordinateAxis.Latitude, culture, out var north);
        var readLongitude = CoordinateText.TryParse(longitude, CoordinateAxis.Longitude, culture, out var east);
        var metres = elevation.Trim();
        if (metres.EndsWith('m') || metres.EndsWith('M')) metres = metres[..^1].Trim();
        var height = 0d;
        var readHeight = metres.Length == 0
                         || double.TryParse(metres, NumberStyles.Float, culture, out height)
                         || double.TryParse(metres, NumberStyles.Float, CultureInfo.InvariantCulture, out height);
        _siteError = !readLatitude && latitude.Trim().Length > 0 ? "The latitude cannot be read"
            : !readLongitude && longitude.Trim().Length > 0 ? "The longitude cannot be read"
            : !readHeight ? "The elevation is not a number of metres"
            : null;
        _temperature = Draft.Settings.Site?.Custom?.TemperatureC ?? _temperature;
        CustomSite? own = null;
        if (readLatitude && readLongitude)
        {
            own = new CustomSite
            {
                Name = name.Trim().Length == 0 ? null : name.Trim(),
                LatitudeDeg = north, LongitudeDeg = east, ElevationM = height,
                TemperatureC = _temperature ?? ObservingSite.UsualTemperatureC
            }.WithHorizonOf(_sites.OwnCopy(_setup.Get(Draft.Slot).Site));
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

    /// <summary>As set, the mount can carry on past a limit, so that it has to be agreed to.</summary>
    public bool LimitsNeedAccepting =>
        !Draft.Settings.LimitActions.On
        || Draft.Settings.LimitActions.Meridian == LimitAction.Nothing
        || Draft.Settings.LimitActions.Horizon == LimitAction.Nothing
        || Draft.Settings.Limits is { MinimumAltitudeDegrees: <= -90 };

    /// <summary>The names of the saved park positions, or of the Home that Finish makes while there is none.</summary>
    public IReadOnlyList<string> ParkNames => Draft.Settings.Park.Positions is { Count: > 0 } positions
        ? [.. positions.Select(p => p.Name)]
        : [WizardRules.Home];

    /// <summary>
    /// The park positions to choose from: Default first, where it is for the alignment and the site chosen, then those
    /// of <see cref="ParkNames"/>. A Home still to be made has no angles yet.
    /// </summary>
    public IReadOnlyList<ParkChoice> ParkChoices
    {
        get
        {
            var usual = DefaultPark.Position(WizardRules.ModeOf(Draft.Settings), Place?.LatitudeDegrees);
            var choices = DefaultPark.Choices(Draft.Settings.Park.Positions, usual);
            return HomeToBeMade ? [.. choices, new ParkChoice(WizardRules.Home, null)] : choices;
        }
    }

    /// <summary>The name of the position chosen, one of <see cref="ParkChoices"/>.</summary>
    public string ParkName => Draft.Settings.Park.Name is not { } name ? DefaultPark.Name
        : HomeToBeMade ? WizardRules.Home
        : name;

    /// <summary>No park position is saved: Finish makes one, called Home, where the mount is at home.</summary>
    public bool HomeToBeMade => Draft.Settings.Park.Positions.Count == 0;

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
