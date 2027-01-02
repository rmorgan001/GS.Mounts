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
using System.Text.Json.Nodes;
using GS.Mounts.Abstractions;
using GS.Mounts.Abstractions.Drivers;
using GS.Mounts.Abstractions.Link;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Sites;
using GS.Mounts.Abstractions.State;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Actuators;
using GS.Mounts.Core.Astronomy;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Gym;
using GS.Mounts.Core.Pointing;
using GS.Mounts.LocalServer.Sessions;

namespace GS.Mounts.LocalServer.Web;

/// <summary>One slot's dashboard. All browsers share one place among the slot's clients.</summary>
public sealed class MountPanel(
    MountSession session, ISettingsService settings, PulseHistory pulses, ISiteManager? sites = null,
    IMonitor? monitor = null, long client = MountPanel.Client, string caller = Caller.Page) : IMountPanel
{
    /// <summary>The desktop interface's client id; COM instance ids count up from one.</summary>
    public const long Client = -1;

    /// <summary>The phone hand control's client id: its own connection, apart from the desktop's.</summary>
    public const long PhoneClient = -2;

    /// <summary>Whether a client id is one of the user interface's two.</summary>
    public static bool IsUi(long id) => id is Client or PhoneClient;

    private const int LongestParkName = 64;

    public MountPanelState Read()
    {
        var slot = settings.GetSlot(session.Slot);
        // The phone sees the mount only once it has connected itself: the desktop's connection is not the phone's.
        // The same the other way: a mount that only the phone has open is not the desktop's to show.
        var hidden = client == PhoneClient
            ? !session.IsConnected(client)
            : !session.IsConnected(client) && session.IsConnected(PhoneClient) && session.ClientCount == 1;
        var mount = hidden ? null : session.ActiveOrNull;
        MountSnapshot? snapshot = null;
        var stale = false;
        if (mount is not null)
        {
            try
            {
                snapshot = mount.State.Read();
            }
            catch (PositionStaleException)
            {
                stale = true;
                // The flags still hold; before the first poll there is nothing at all.
                try
                {
                    snapshot = mount.State.Current;
                }
                catch (PositionStaleException)
                {
                }
            }
        }
        var latitude = mount?.Options.Geometry.LatitudeDegrees
                       ?? sites?.Resolve(slot.Site)?.LatitudeDegrees ?? slot.Site?.Custom?.LatitudeDeg;
        return new MountPanelState(
            session.Slot, slot.DisplayName, mount is not null, session.IsConnected(client), session.ClientCount,
            slot.ControlMode, snapshot, stale, mount?.Layer.LastError?.Message, mount?.Options.Capabilities,
            mount?.Options.Geometry.Mode, mount?.Link.Statistics, pulses.Of(session.Slot),
            session.SitePushes.View(),
            slot.MoveRates, slot.GuidePulses, slot.Park, latitude,
            mount?.Snap?.Read(), mount is null ? null : Scales(mount),
            mount?.Driver is IHomeSensor { HasHomeSensor: true }, mount?.Layer.AutoHomeProgress,
            slot.AutoHomeSensor, mount?.Layer.AutoHomeOutcome,
            mount?.Driver.Capabilities.NorthernDeclinationMirrored == true,
            // From the position the snapshot already has: drawing a page asks the mount nothing.
            mount is not null && !stale && snapshot is not null
            && mount.Layer.CanFlipSideOfPier(new AxisPosition(snapshot.Axis1.Degrees, snapshot.Axis2.Degrees)),
            mount?.Options.EquatorialSystem, mount?.PPec?.Read(), slot.Optics,
            new PanelChoices(slot.ConfirmPark, slot.ConfirmFindHome, slot.HomeWarning, slot.DisableKeysOnGoTo,
                slot.ShowChartsTab, slot.ShowSnapTab, slot.ShowModelTab, slot.ShowStatsTab,
                slot.Park.AtPark && !session.StartsAtHome, slot.ShowPecTab, slot.ShowPolarTab,
                slot.ShowPointsTab, mount?.PointingModel?.Result is not null, slot.Watchdog.On, slot.ShowGymTab && client != PhoneClient),
            slot.Spiral, mount?.Layer.HomePosition,
            // A connected mount knows its own type; otherwise it is the saved one's.
            mount is null ? DefaultPark.PositionOf(slot, latitude) : mount.Layer.UsualParkPosition,
            stale ? null : mount?.Speeds.Latest.Axis1, stale ? null : mount?.Speeds.Latest.Axis2,
            mount is null || snapshot is null
                ? null
                : mount.Layer.Meridian(new AxisPosition(snapshot.Axis1.Degrees, snapshot.Axis2.Degrees)),
            // No figure is shown that has not been read: that the supply was low when last read still is.
            mount?.Supply is { } last && (stale || mount.SupplyUnread)
                ? last with { Volts = null, ReportedLow = last.Low }
                : mount?.Supply,
            // Held long enough that a short pulse is seen by a page that draws five times a second.
            mount?.Layer.Guiding(TimeSpan.FromMilliseconds(600)),
            mount is null || snapshot is null || stale
                ? null
                : mount.Layer.Headroom(new AxisPosition(snapshot.Axis1.Degrees, snapshot.Axis2.Degrees)),
            Health(mount, snapshot, stale), Watching(session.Watchdog?.Status(), mount is not null),
            MayTestMeridian(slot, mount),
            mount is null || snapshot is null || stale
                ? default
                : PastLimit(mount, new AxisPosition(snapshot.Axis1.Degrees, snapshot.Axis2.Degrees)),
            mount is null || snapshot is null ? default : Sky(mount, snapshot.SideOfPier));
    }

    // By the signs of MoveAxis here, as below. W and N are the pad's positive buttons. An altazimuth mount's axes go
    // round and up, not west and north, so its buttons stay as they are.
    private static SkyTurns Sky(ActiveMount mount, PierSide side)
    {
        if (mount.Options.Geometry.Mode == AlignmentMode.AltAz) return default;
        var second = mount.Layer.DeclinationMirrored ? -1 : 1;
        return new(mount.Layer.SignOnTheSky(Axis.Axis1, false, side) < 0,
            mount.Layer.SignOnTheSky(Axis.Axis2, true, side) * second < 0);
    }

    // By the signs of MoveAxis here, which counts axis 2 as the model and the sky have it.
    private static PastLimitMoves PastLimit(ActiveMount mount, AxisPosition at)
    {
        var second = mount.Layer.DeclinationMirrored ? -1 : 1;
        bool Refused(Axis axis, int sign) => mount.Layer.FurtherPast(axis, sign, at) is not null;
        return new(Refused(Axis.Axis1, 1), Refused(Axis.Axis1, -1), Refused(Axis.Axis2, second),
            Refused(Axis.Axis2, -second));
    }

    // By the driver saved for the slot, which cannot be changed while the mount is connected, and by the one that is
    // connected: never by a name, which a user may give any mount.
    private static bool MayTestMeridian(SlotSettings slot, ActiveMount? mount) =>
        slot.DriverId == ExampleSite.SimulatorDriver
        && mount?.Driver.Metadata.DriverId == ExampleSite.SimulatorDriver
        && mount.Options.Geometry.Mode == AlignmentMode.GermanPolar;

    internal static WatchdogLine? Watching(WatchdogStatus? status, bool connected) =>
        status is null || !connected || status.State == WatchdogState.Off
            ? null
            : new WatchdogLine(status.Clients,
                status.ActingIn is { } left ? (int)Math.Ceiling(left.TotalSeconds) : null, status.Action,
                status.State, status.Hold, status.Minutes,
                status.DueIn is { } due ? DateTime.Now + due : null);

    /// <summary>Someone is here: the client watchdog starts its wait again.</summary>
    public void KeepGoing()
    {
        session.Watchdog?.KeepGoing();
        Ui("KeepGoing");
    }

    private static LinkHealth? Health(ActiveMount? mount, MountSnapshot? snapshot, bool stale)
    {
        if (mount is null || snapshot is null) return null;
        var window = mount.Link.Window;
        return new LinkHealth(
            window?.AverageRoundTrip?.TotalMilliseconds, window?.Percentile95RoundTrip?.TotalMilliseconds,
            snapshot.SampleUncertaintyMs, snapshot.Quality,
            mount.Speeds.DroppedAt is { } at
                ? (int)Math.Max(0, (snapshot.SampleUtc - at).TotalSeconds)
                : null,
            stale || mount.Link.State != LinkState.Connected);
    }

    private static ChartScales Scales(ActiveMount mount)
    {
        var axes = (IAxisActuator)mount.Driver;
        return new ChartScales(
            axes.StepsPerRevolution(Axis.Axis1), axes.StepsPerRevolution(Axis.Axis2),
            mount.Layer.GuideRateRightAscension, mount.Layer.GuideRateDeclination, mount.Options.BaseRates);
    }

    public void StartSnap(int port)
    {
        Ui("StartSnap", $"{port}");
        var mount = session.Mount;
        session.RequireNotHeld();
        session.RequireNoGym();
        var snap = mount.Snap ?? throw new NotSupportedException("This mount has no snap ports");
        snap.Start(port, settings.GetSlot(session.Slot).Snap);
        // Sleep or shutdown may have begun while the start was on its way, after the sequences were ended.
        if (!session.IsSuspended) return;
        snap.Stop(port);
        session.RequireNotHeld();
    }

    public void PauseSnap(int port)
    {
        Ui("PauseSnap", $"{port}");
        session.ActiveOrNull?.Snap?.Pause(port);
    }

    public void StopSnap(int port)
    {
        Ui("StopSnap", $"{port}");
        session.ActiveOrNull?.Snap?.Stop(port);
    }

    public void SetWatchdog(bool on)
    {
        Ui("SetWatchdog", $"{on}");
        settings.UpdateSlot(session.Slot, slot => slot with { Watchdog = slot.Watchdog with { On = on } });
    }

    public void SetPPec(bool on)
    {
        Ui("SetPPec", $"{on}");
        if (on) session.RequireNoSoftwarePec();
        Correction().SetOn(on);
        settings.UpdateSlot(session.Slot, slot =>
        {
            var driver = (JsonObject)slot.DriverSettings.DeepClone();
            driver["pPec"] = on;
            return slot with { DriverSettings = driver };
        });
    }

    public void SetPPecTraining(bool on)
    {
        Ui("SetPPecTraining", $"{on}");
        if (on) session.RequireNoGym();
        if (on) session.RequireNoSoftwarePec();
        var correction = Correction();
        if (on && session.Mount.Layer.Tracking != true) throw new InvalidOperationException("Tracking must be on first");
        correction.SetTraining(on);
        Announce(on ? MountAnnouncement.PPecTrainingOn : MountAnnouncement.PPecTrainingOff);
    }

    private PPecControl Correction()
    {
        var mount = session.Mount;
        session.RequireNotHeld();
        return mount.PPec ?? throw new NotSupportedException("This mount has no pPEC");
    }

    public PhdState ReadPhd() => session.Phd.Read();

    public PecPanelState ReadPec() => session.Pec.Read();

    public PoleClockState ReadPoleClock()
    {
        var slot = settings.GetSlot(session.Slot);
        var mount = session.ActiveOrNull;
        if (mount?.Options.Geometry.Mode == AlignmentMode.AltAz) return PoleClockState.None;
        var site = mount?.Options.Site ?? sites?.Resolve(slot.Site);
        if (site is not { } place) return PoleClockState.None;
        var clock = slot.Polar.PoleClock;
        var utc = DateTime.UtcNow;
        var reading = PoleStarClock.Read(session.Celestial, place, utc,
            new PoleClockOptions(clock.TargetStar, clock.Convention, clock.Orientation, clock.CustomRotationDegrees, clock.Refraction));
        var name = slot.Site switch
        {
            { Mode: SiteMode.Linked, SiteId: { } id } => sites?.Get(id)?.Name,
            { Custom: { } custom } => custom.Name,
            _ => null
        };
        double? offset = null;
        var tracking = false;
        var busy = false;
        if (mount is not null)
        {
            offset = mount.Layer.RaOffsetFromHomeDegrees;
            tracking = mount.Layer.Tracking;
            busy = mount.Layer.Slewing;
        }
        return new PoleClockState(
            true, reading, name ?? "", place.LatitudeDegrees, place.LongitudeDegrees, utc, offset,
            offset is { } away && Math.Abs(away) > clock.RaHomeToleranceDegrees, tracking, busy, clock, session.DriftRunning);
    }

    public DriftState ReadDrift() => session.Drift.Read();

    public GymState ReadGym() => session.Gym.Read();

    public IReadOnlyList<GymReason> WhyNotGym(GymRequest request) => session.Gym.WhyNot(request);

    public IReadOnlyList<GymReason> StartGym(GymRequest request)
    {
        var tests = (request.ToOriginFirst ? "ToStart," : "") + string.Join(",", request.Tests.Select(t => $"{t.Test} {t.Way}"));
        Ui("StartGym", Invariant($"{tests}|{request.Loops}"));
        RequireNotPhone();
        var refusals = session.Gym.Start(request);
        if (refusals.Count == 0) SetGoing();
        return refusals;
    }

    public void StopGym()
    {
        Ui("StopGym");
        session.Gym.Stop();
    }

    public void AnswerGym(bool yes)
    {
        Ui("AnswerGym", yes ? "Yes" : "No");
        RequireNotPhone();
        session.Gym.Answer(yes);
    }

    public void SaveGymRange(GymRange range)
    {
        Ui("SaveGymRange", Invariant($"{range.Axis1Minus}|{range.Axis1Plus}|{range.Axis2Minus}|{range.Axis2Plus}"));
        RequireNotPhone();
        session.Gym.SaveRange(range);
    }

    public void GymHere(Guid page, bool visible) => session.Gym.Here(page, visible);

    public void GymLeft(Guid page)
    {
        Ui("GymLeft");
        session.Gym.Left(page);
    }

    public IReadOnlyList<GymMark> MarkGymSpot()
    {
        Ui("MarkGymSpot");
        return session.Gym.MarkSpot();
    }

    public GymMapView ReadGymMap() => session.Gym.ReadMap();

    public IReadOnlyList<GymSpot> ReadGymSpots() => session.Gym.Spots();

    public void RemoveGymSpot(GymSpot spot)
    {
        Ui("RemoveGymSpot");
        RequireNotPhone();
        session.Gym.Remove(spot);
    }

    public IReadOnlyList<GymSample> ReadGymTrace() => session.Gym.Trace();

    public IReadOnlyList<GymPastRun> ReadGymRuns() => session.Gym.Runs();

    public void GymClutchReleased()
    {
        Ui("GymClutchReleased");
        RequireNotPhone();
        session.Gym.MapMayBeOff(GymMapDoubt.Clutch);
    }

    public IReadOnlyList<GymPlan> PreviewGym(GymRequest request) => session.Gym.Preview(request);

    public void StartNewGymMap()
    {
        Ui("StartNewGymMap");
        RequireNotPhone();
        session.Gym.NewMap();
    }

    // Whoever runs Gym stands by the mount with the page open: the phone may only stop it.
    private void RequireNotPhone()
    {
        if (client == PhoneClient) throw new NotSupportedException("Gym is run from the mount's page, not from the phone");
    }

    public void RestoreDriftGuiding()
    {
        Ui("RestoreDriftGuiding");
        _ = session.Drift.RestoreDecGuiding();
    }

    public void StartDrift(DriftStage stage)
    {
        Ui("StartDrift", stage.ToString());
        session.RequireNoGym();
        // Refused for a moment while PHD2 is put back, by the card's button or by the stage that has just ended; said,
        // as the button may look free.
        if (!session.Drift.Start(stage) && session.Drift.PuttingBack)
            throw new InvalidOperationException("PHD2's declination guide mode is being put back: start the stage again in a moment");
    }

    public void ConfirmDriftSlew()
    {
        Ui("ConfirmDriftSlew");
        session.Drift.Confirm();
    }

    public void MeasureDriftAgain()
    {
        Ui("MeasureDriftAgain");
        session.Drift.MeasureAgain();
    }

    public void StopDrift()
    {
        Ui("StopDrift");
        session.Drift.Stop();
    }

    public PolarErrorState? ReadPolarError()
    {
        var result = session.ActiveOrNull?.PointingModel?.Result;
        if (result?.Fit is not { } fit || fit.Status != PointingModel.Models.FitStatus.Fitted) return null;
        // Nothing is drawn as a measurement while the model is Suspect or its reference is in doubt (spec section 7.4).
        if (result.Suspect != PointingModel.Models.SuspectReason.None || result.Integrity != GS.Mounts.Infrastructure.PointingModel.FrameIntegrity.Valid) return null;
        // MA and ME, both determined with an error to quote (the card's rule for saying the polar error at all).
        if (!fit.Determined[4] || !fit.Determined[5] || !double.IsFinite(fit.StandardErrors[4]) || !double.IsFinite(fit.StandardErrors[5])) return null;
        var told = RaisedPoleTerms(fit.Terms, Southern(session.ActiveOrNull));
        return new PolarErrorState(told[4], told[5]);
    }

    // A site since deleted is no longer a model's: its number stays in the model's file and is never given out again.
    private int? StillSaved(int? siteId) => siteId is { } id && sites?.Get(id) is null ? null : siteId;

    private static PointingModelEntry Entry(
        GS.Mounts.Infrastructure.PointingModel.PointingModelInfo model, GS.Mounts.Infrastructure.PointingModel.ModelSummary? summary, string[] names,
        bool southern)
    {
        var fit = summary?.Fit;
        var told = fit is null ? [] : RaisedPoleTerms(fit.Terms, southern);
        return new PointingModelEntry(model.Id, model.Name, model.Telescope, model.Note, model.PermanentPier)
        {
            DefaultSiteId = model.DefaultSiteId,
            Score = summary?.Score is { } score
                ? new ModelScoreState(score.Score, score.Reason.ToString(), score.RmsArcsec, score.Coverage, summary.FromEarlierSeries,
                    score.Places, score.SetAside, summary.Unconfirmed)
                : new ModelScoreState(0, "TooFewSyncs", null, 0),
            Syncs = summary?.Syncs,
            Latest = fit is null ? null : new FrameState(1, false, summary!.FirstUtc!.Value, summary.Included, fit.RmsArcsec,
                [.. names.Select((name, i) => new PointingTermState(
                    name, told[i], double.IsFinite(fit.StandardErrors[i]) ? fit.StandardErrors[i] : null, fit.Determined[i]))]),
            HourAngleSpanHours = fit is null ? 0 : fit.HourAngleSpan * 12 / Math.PI,
            DeclinationSpanDegrees = summary?.DeclinationSpanDegrees ?? 0,
        };
    }

    /// <summary>
    /// The model's default site's name when the mount is set more than about ten kilometres from it, otherwise null; near enough
    /// is the same sky, and a satellite fix wanders.
    /// </summary>
    public static string? OtherSite(Site? model, ObservingSite? current)
    {
        const double near = 0.1;
        if (model is null || current is not { } here) return null;
        var east = Math.IEEERemainder(here.LongitudeDegrees - model.LongitudeDeg, 360);
        return Math.Abs(here.LatitudeDegrees - model.LatitudeDeg) > near || Math.Abs(east) > near ? model.Name : null;
    }

    private string SiteElsewhere(int? defaultSiteId) => defaultSiteId is { } id
        ? OtherSite(sites?.Get(id), session.ActiveOrNull?.Options.Site) ?? ""
        : "";

    private static bool Southern(Sessions.ActiveMount? mount) => mount?.Options.Geometry.LatitudeDegrees < 0;

    private static double[] RaisedPoleTerms(IReadOnlyList<double> fitted, bool southern) =>
        GS.Mounts.Infrastructure.PointingModel.RaisedPole.Terms(fitted, southern);

    public PointingModelState ReadPointingModel()
    {
        if (session.ActiveOrNull?.PointingModel?.Result is not { } result) return PointingModelState.Off;
        var fit = result.Fit;
        string[] names = ["IH", "ID", "CH", "NP", "MA", "ME"];
        var southern = Southern(session.ActiveOrNull);
        var shown = fit is null ? [] : RaisedPoleTerms(fit.Terms, southern);
        return new PointingModelState
        {
            Enabled = true,
            SyncsWanted = settings.GetSlot(session.Slot).Polar.PointingModel.MeasurementCount,
            SystematicFloorArcsec = settings.GetSlot(session.Slot).Polar.PointingModel.SystematicFloorArcsec,
            Coordinates = session.ActiveOrNull.Options.EquatorialSystem.ToString(),
            ModelId = result.ModelId,
            ModelUnsaved = result.Unsaved,
            Copying = result.Copying is { } copying
                ? new PointingCopyState(copying.FirstUtc, copying.Syncs, copying.Have, copying.Needed, copying.Disagrees) { Source = copying.Source }
                : null,
            ModelName = result.Models.FirstOrDefault(m => m.Id == result.ModelId)?.Name ?? "",
            ModelMeasurements = result.Measurements,
            // Another model is told as of the hemisphere it was last used in.
            Models = [.. result.Models.Select(m => Entry(m, result.Summaries.GetValueOrDefault(m.Id), names, m.Fingerprint?.Southern ?? southern)
                with { DefaultSiteId = StillSaved(m.DefaultSiteId) })],
            DeletedModels = [.. result.DeletedModels.Select(d => new DeletedModelState(d.Model.Id, d.Model.Name, d.DeletedUtc, d.Measurements))],
            CarriedTerms = result.Carried is { } carried ? [.. new[] { carried.Ch is null ? null : "CH", carried.Np is null ? null : "NP" }.OfType<string>()] : [],
            CarriedSetups = result.Carried?.Frames ?? 0,
            CarriedDisagree = result.Carried?.Disagree ?? false,
            Fitted = fit?.Status == PointingModel.Models.FitStatus.Fitted,
            Integrity = (PointingIntegrity)(int)result.Integrity,
            Included = result.Included,
            Provisional = result.Provisional,
            Sky = [.. result.Sky.Select(s => new SkyPointState(
                s.Id, s.Pinned ? "Kept" : s.Inclusion.ToString(), s.HourAngle * 12 / Math.PI, s.Declination * 180 / Math.PI,
                s.Residual?[0], s.Residual?[1]))],
            Predictions = [.. result.Checks.Select(c => new PredictionPointState(c.Id, c.Predicted, c.Actual, c.Miss, c.Inclusion == GS.Mounts.Infrastructure.PointingModel.Inclusion.Included))],
            PredictionLimitArcsec = result.PredictionLimit,
            PreFitRmsArcsec = result.PreFitRms,
            PostFitRmsArcsec = fit?.WeightedRmsArcsec,
            Pattern = result.Pattern is { } pattern ? new PatternState(pattern.Direction.ToString(), pattern.Against.ToString(), pattern.Correlation) : null,
            NextSync = result.Next is { } next ? new NextSyncState(next.HourAngleHours, next.DeclinationDegrees, next.Reason.ToString()) : null,
            Frames = [.. result.Frames.Select(f => new FrameState(
                f.Number, f.Current, f.First, f.Included, f.Fit?.RmsArcsec,
                f.Fit is null ? [] : [.. names.Select((name, i) => new PointingTermState(
                    name, RaisedPoleTerms(f.Fit.Terms, southern)[i], double.IsFinite(f.Fit.StandardErrors[i]) ? f.Fit.StandardErrors[i] : null, f.Fit.Determined[i]))])
            {
                Id = f.FrameId,
                Syncs = f.Syncs,
                CanCopy = f.CanCopy,
                UndoTo = f.UndoTo,
                UndoSyncs = f.UndoSyncs,
                Score = f.Score is { Reason: not (GS.Mounts.PointingModel.Models.ModelScoreReason.TooFewSyncs or GS.Mounts.PointingModel.Models.ModelScoreReason.Unchecked) } rated ? rated.Score : null,
                BeforeReset = f.BeforeReset,
            })],
            History = [.. result.Steps.Select(s => new TermStepState(
                s.Count, RaisedPoleTerms(s.Terms, southern), [.. s.Errors.Select(e => double.IsFinite(e) ? (double?)e : null)]))],
            MoveDetectionOn = result.Move.On,
            MovePrompt = result.Move.Prompt,
            Suspect = result.Suspect != PointingModel.Models.SuspectReason.None,
            SuspectReason = result.Suspect == PointingModel.Models.SuspectReason.None ? "" : result.Suspect.ToString(),
            DriftAgrees = result.Polar.DriftStatistic is { } statistic ? statistic <= result.Polar.DriftLimit : null,
            PolarTrusted = result.Polar.Reached,
            PolarMissing = [.. result.Polar.Missing.Select(m => m.ToString())],
            MeasurementTrusted = result.Measurement.Reached,
            MeasurementMissing = [.. result.Measurement.Missing.Select(m => m.ToString())],
            Outliers = [.. result.Outliers.Select(o => new OutlierState(
                o.Id, o.Pinned ? "Kept" : o.Inclusion.ToString(), o.HourAngle * 12 / Math.PI, o.Declination * 180 / Math.PI, o.ErrorArcsec, !o.Pinned))],
            RmsArcsec = fit?.RmsArcsec,
            MountDiffers = result.MountDiffers,
            OfferSwitch = result.OfferSwitch,
            CanUndoSetup = result.CanUndoSetup,
            RefractionMissing = result.RefractionMissing,
            SeriesReason = result.Series.Reason,
            SeriesUtc = result.Series.Utc,
            EarlierSyncs = result.EarlierSyncs,
            NewSetupUtc = result.Asked?.Utc,
            NewSetupForPole = result.Asked?.Reason == "poleAdjusted",
            Sites = [.. (sites?.GetAll() ?? []).Select(s => new PointingSiteChoice(s.Id, s.Name))],
            OtherSite = SiteElsewhere(result.Models.FirstOrDefault(m => m.Id == result.ModelId)?.DefaultSiteId),
            BelowAltitude = result.NotUsed.BelowAltitude,
            NearPole = result.NotUsed.NearPole,
            OverLimit = result.NotUsed.OverLimit,
            HourAngleSpanHours = fit is null ? null : fit.HourAngleSpan * 12 / Math.PI,
            Terms = fit is null ? [] : [.. names.Select((name, i) => new PointingTermState(
                name, shown[i], double.IsFinite(fit.StandardErrors[i]) ? fit.StandardErrors[i] : null, fit.Determined[i]))]
        };
    }

    public void PointingSelectModel(Guid id)
    {
        Ui("PointingSelectModel");
        session.ActiveOrNull?.PointingModel?.SelectModel(id).GetAwaiter().GetResult();
    }

    public void PointingNewModel(string name, string telescope)
    {
        Ui("PointingNewModel");
        session.ActiveOrNull?.PointingModel?.CreateModel(name, telescope).GetAwaiter().GetResult();
    }

    public void PointingChangeModel(Guid id, string name, string telescope, string note, bool permanentPier)
    {
        Ui("PointingChangeModel");
        session.ActiveOrNull?.PointingModel?.ChangeModel(id, name, telescope, note, permanentPier)
            .GetAwaiter().GetResult();
    }

    public void PointingCopyModel(Guid id, string name)
    {
        Ui("PointingCopyModel");
        session.ActiveOrNull?.PointingModel?.CopyModel(id, name).GetAwaiter().GetResult();
    }

    public void PointingDeleteModel(Guid id)
    {
        Ui("PointingDeleteModel");
        session.ActiveOrNull?.PointingModel?.DeleteModel(id).GetAwaiter().GetResult();
    }

    public void PointingResetModel()
    {
        Ui("PointingResetModel");
        session.ActiveOrNull?.PointingModel?.ResetModel().GetAwaiter().GetResult();
    }

    public (string Name, string Contents) PointingExportModel(Guid id)
    {
        // Found first: asking for a model that is not there is not someone at the pages.
        var exported = session.ActiveOrNull?.PointingModel?.Export(id).GetAwaiter().GetResult()
                       ?? throw new KeyNotFoundException("There is no such pointing model");
        Ui("PointingExportModel");
        return exported;
    }

    public void PointingCopyForward(Guid series)
    {
        Ui("PointingCopyForward");
        session.ActiveOrNull?.PointingModel?.CopyForward(series);
    }

    public void PointingCancelCopyForward()
    {
        Ui("PointingCancelCopyForward");
        session.ActiveOrNull?.PointingModel?.CancelCopyForward();
    }

    /// <inheritdoc />
    public void PointingUndoSeries()
    {
        Ui("PointingUndoSeries");
        session.ActiveOrNull?.PointingModel?.UndoSeries();
    }

    public void PointingImportModel(string contents)
    {
        Ui("PointingImportModel");
        if (session.ActiveOrNull?.PointingModel is not { } model) throw new NotSupportedException("The pointing model is not running");
        model.Import(contents).GetAwaiter().GetResult();
    }

    public void PointingUseWithThisMount()
    {
        Ui("PointingUseWithThisMount");
        session.ActiveOrNull?.PointingModel?.UseWithThisMount();
    }

    public void PointingKeepModel()
    {
        Ui("PointingKeepModel");
        session.ActiveOrNull?.PointingModel?.KeepModel();
    }

    public void PointingDeleteSeries(Guid series)
    {
        Ui("PointingDeleteSeries");
        session.ActiveOrNull?.PointingModel?.DeleteSeries(series);
    }

    public void PointingUndoSetup()
    {
        Ui("PointingUndoSetup");
        session.ActiveOrNull?.PointingModel?.UndoSetup();
    }

    public void PointingSetModelSite(Guid id, int? siteId)
    {
        Ui("PointingSetModelSite");
        session.ActiveOrNull?.PointingModel?.SetModelSite(id, siteId);
    }

    public void PointingUndoDelete(Guid id)
    {
        Ui("PointingUndoDelete");
        session.ActiveOrNull?.PointingModel?.UndoDelete(id).GetAwaiter().GetResult();
    }

    public void PointingMoveAnswer(bool telescopeChanged)
    {
        Ui("PointingMoveAnswer");
        session.ActiveOrNull?.PointingModel?.AnswerMove(telescopeChanged);
    }

    public void PointingSetIncluded(Guid id, bool include)
    {
        Ui("PointingSetIncluded");
        session.ActiveOrNull?.PointingModel?.SetIncluded(id, include);
    }

    public void PointingPoleAdjusted()
    {
        Ui("PointingPoleAdjusted");
        session.ActiveOrNull?.PointingModel?.PoleAdjusted();
    }

    public void NewPointingSetup()
    {
        Ui("NewPointingSetup");
        session.ActiveOrNull?.PointingModel?.NewSetup();
    }

    public void RotateRaToHome()
    {
        Ui("RotateRaToHome");
        if (session.DriftRunning)
            throw new InvalidOperationException("A drift alignment is running: the right ascension axis is not turned under it");
        Command(layer => _ = layer.RotateRaToHome());
    }

    public PecStatus ReadPecStatus() => session.Pec.Status();

    public void StartPecCapture(PecSource source, int cycles, bool tonight = false)
    {
        Ui("StartPecCapture", $"{source}|{cycles}{(tonight ? "|Tonight" : "")}");
        session.RequireNoGym();
        session.Pec.StartCapture(source, cycles, tonight);
    }

    public void StartPecResync(PecSource source, double turns)
    {
        Ui("StartPecResync", $"{source}|{turns.ToString(System.Globalization.CultureInfo.InvariantCulture)}");
        session.RequireNoGym();
        session.Pec.StartResync(source, turns);
    }

    public void StopPecCapture()
    {
        Ui("StopPecCapture");
        session.Pec.StopCapture();
    }

    public void SelectPecModel(string name)
    {
        Ui("SelectPecModel", name);
        session.Pec.Select(name);
    }

    public void RenamePecModel(string name, string newName)
    {
        Ui("RenamePecModel", $"{name}|{newName}");
        session.Pec.Rename(name, newName);
    }

    public void DeletePecModel(string name)
    {
        Ui("DeletePecModel", name);
        session.Pec.Delete(name);
    }

    public (string FileName, string Contents) ExportPecModel(string name, bool pemPro)
    {
        // Found first: asking for a model that is not there is not someone at the pages, to the log or to the watchdog.
        var exported = session.Pec.Export(name, pemPro);
        Ui("ExportPecModel", $"{name}|{(pemPro ? "PEMPro" : "Json")}");
        return exported;
    }

    public string ImportPecModel(string contents, string fileName)
    {
        Ui("ImportPecModel", fileName);
        return session.Pec.Import(contents, fileName);
    }

    public void SetPecPlayback(bool on, bool evenIfOutOfSync = false)
    {
        Ui("SetPecPlayback", $"{on}{(evenIfOutOfSync ? "|OutOfSyncAccepted" : "")}");
        session.Pec.SetPlayback(on, evenIfOutOfSync);
    }

    public void SetPecWatch(bool on)
    {
        Ui("SetPecWatch", on.ToString());
        session.Pec.SetWatch(on);
    }

    public void SetPecGain(double gain)
    {
        Ui("SetPecGain", gain.ToString(System.Globalization.CultureInfo.InvariantCulture));
        session.Pec.SetGain(gain);
    }

    public void SetPecPhaseShift(double degrees)
    {
        Ui("SetPecPhaseShift", degrees.ToString(System.Globalization.CultureInfo.InvariantCulture));
        session.Pec.SetPhaseShift(degrees);
    }

    public void ConnectPhd()
    {
        Ui("ConnectPhd");
        _ = session.Phd.Connect(settings.GetSlot(session.Slot).Phd);
    }

    public void DisconnectPhd()
    {
        Ui("DisconnectPhd");
        session.Phd.Disconnect();
    }

    public void LogChart(string chart, IReadOnlyList<string> points) => monitor?.Chart(session.Slot, chart, points);

    public void Announce(MountAnnouncement what, string? detail = null) => session.Announce(what, detail);

    // ---- The hand control, as GSServer's hand controller logs it ----------------------------------------------

    // The speed last logged, or 0. Pointer events of one page arrive one at a time, but pages are several.
    private int _handSpeed;

    private static string Slew(string button) => button switch
    {
        "Left" => "SlewLeft",
        "Right" => "SlewRight",
        "Up" => "SlewUp",
        "Down" => "SlewDown",
        "NE" => "SlewNorthEast",
        "NW" => "SlewNorthWest",
        "SE" => "SlewSouthEast",
        _ => "SlewSouthWest"
    };

    public void NoteHandMove(string button, int speed)
    {
        if (monitor is null) return;
        Attempt(() =>
        {
            if (Interlocked.Exchange(ref _handSpeed, speed) == 0) HandSpeedEntry(speed);
            // The button's click, by which the log tools know the move came from the pad.
            Ui($"HcMouseDown{button}Command");
            HandEntry($"{speed}|Moving|{Slew(button)}");
        });
    }

    public void NoteFailure(string command, Exception error)
    {
        if (monitor is null) return;
        Attempt(() => monitor.Log(
            MonitorDevice.Ui, MonitorCategory.Interface, MonitorType.Error, session.Slot,
            $"{error.GetType().Name}: {error.Message}", command));
    }

    public void NoteView(string what, string detail = "") => UiLog.Data(monitor, session.Slot, what, detail);

    public void NoteHandStop(Axis axis)
    {
        if (monitor is null) return;
        UiLog.Data(monitor, session.Slot, "HcMouseUp", axis == Axis.Axis1 ? "Ra" : "Dec");
        Attempt(() => HandEntry($"{Math.Max(1, Volatile.Read(ref _handSpeed))}|Moving|" +
                                (axis == Axis.Axis1 ? "SlewNoneRa" : "SlewNoneDec")));
    }

    public void NoteHandLost(Axis axis)
    {
        if (monitor is null) return;
        Attempt(() => Ui("HandControlHeartbeatLost", axis == Axis.Axis1 ? "RA" : "Dec"));
    }

    public void NoteHandEmergency(string who)
    {
        if (monitor is null) return;
        Attempt(() => Ui("HandControlEmergencyStop", who));
    }

    public void NoteHandSpeed(int speed, bool faster)
    {
        if (monitor is null) return;
        Attempt(() =>
        {
            Interlocked.Exchange(ref _handSpeed, speed);
            Ui(faster ? "HcSpeedupCommand" : "HcSpeedDownCommand");
            HandSpeedEntry(speed);
        });
    }

    // HcMoves|speed|state|direction|axis 1 degrees|axis 2 degrees
    private void HandEntry(string what)
    {
        var at = session.ActiveOrNull?.State.Current;
        monitor!.Log(MonitorDevice.Server, MonitorCategory.Server, MonitorType.Information, session.Slot,
            Invariant($"{what}|{at?.Axis1.Degrees}|{at?.Axis2.Degrees}"), "HcMoves");
    }

    private void HandSpeedEntry(int speed) => monitor!.Log(MonitorDevice.Server, MonitorCategory.Server,
        MonitorType.Information, session.Slot, $"{speed}", "set_HcSpeed");

    // A log entry that cannot be made must not fail the button.
    private static void Attempt(Action note)
    {
        try
        {
            note();
        }
        catch (Exception e)
        {
            System.Diagnostics.Trace.TraceWarning("Logging the hand control: {0}", e.Message);
        }
    }

    public void Connect()
    {
        Ui("ClickConnectCommand");
        session.Connect(client);
    }

    public void Disconnect()
    {
        Ui("ClickConnectCommand");
        session.Disconnect(client);
    }

    public void ChoosePark(string? name)
    {
        // A change takes effect between motions, so a park under way would still go to the old place.
        if (session.ActiveOrNull?.Layer.Slewing == true)
            throw new SettingsException("Choose the park position when the mount is not slewing");
        var stored = DefaultPark.Stored(name);
        Ui("ChoosePark", stored ?? DefaultPark.Name);
        Change(park =>
        {
            if (stored is not null) Existing(park, stored);
            return park with { Name = stored };
        });
        Announce(MountAnnouncement.ParkChosen, stored ?? DefaultPark.Name);
    }

    public void SaveParkPosition(string? previous, ParkPosition park)
    {
        Ui("SaveParkPosition", Invariant($"{previous}|{park.Name}|{park.Position.Axis1Degrees}|{park.Position.Axis2Degrees}"));
        // Refused before the settings see it: they would give it a number, and what parks at Default would follow it.
        if (DefaultPark.Is(previous))
            throw new SettingsException("Default is the built-in park position: it cannot be changed or renamed");
        if (DefaultPark.Is(park.Name))
            throw new SettingsException("Default is the name of the built-in park position: choose another name");
        var name = park.Name?.Trim() ?? "";
        if (name.Length is 0 or > LongestParkName)
            throw new SettingsException($"A park position needs a name of 1 to {LongestParkName} characters");
        var (one, two) = (park.Position.Axis1Degrees, park.Position.Axis2Degrees);
        if (!(Math.Abs(one) <= 360 && Math.Abs(two) <= 360))
            throw new SettingsException("The axis angles must be within 360 degrees");
        // A German mount's travel has no such bounds; a fork or altazimuth mount's does.
        if (session.ActiveOrNull is { } mount && mount.Options.Geometry.Mode != AlignmentMode.GermanPolar
            && !new AxisGeometry(mount.Options.Geometry).IsWithinAxisLimits(park.Position))
            throw new SettingsException("The position is outside the mount's axis travel");
        var saved = park with { Name = name };
        Change(settings =>
        {
            if (previous is not null) Existing(settings, previous);
            if (settings.Positions.Any(p => p.Name != previous && Same(p.Name, name)))
                throw new SettingsException($"There is already a park position called {name}");
            IReadOnlyList<ParkPosition> positions = previous is null
                ? [.. settings.Positions, saved]
                : [.. settings.Positions.Select(p => p.Name == previous ? saved : p)];
            return settings with
            {
                Positions = positions,
                Name = previous is not null && settings.Name == previous ? name : settings.Name
            };
        }, previous is null ? null : (previous, name));
        Announce(MountAnnouncement.ParkSaved, name);
    }

    public void DeleteParkPosition(string name)
    {
        Ui("DeleteParkPosition", name);
        if (DefaultPark.Is(name))
            throw new SettingsException("Default is the built-in park position: it cannot be deleted");
        Change(park =>
        {
            Existing(park, name);
            return park with
            {
                Positions = [.. park.Positions.Where(p => p.Name != name)],
                Name = park.Name == name ? null : park.Name
            };
        }, deleted: name);
        Announce(MountAnnouncement.ParkDeleted, name);
    }

    // The settings refuse a change to the position a parked mount stands at; one being parked at is refused here,
    // or the mount would arrive at the old place and be saved as parked at the new.
    private void Change(Func<ParkSettings, ParkSettings> change, (string From, string To)? renamed = null,
        string? deleted = null) =>
        settings.UpdateSlot(session.Slot, slot =>
        {
            var changed = change(slot.Park);
            ParkGuard.RequireStill(session, slot.Park, changed);
            // The limits that park at a position follow its new name.
            var actions = slot.LimitActions;
            if (renamed is var (from, to))
                actions = actions with
                {
                    MeridianPark = actions.MeridianPark == from ? to : actions.MeridianPark,
                    HorizonPark = actions.HorizonPark == from ? to : actions.HorizonPark
                };
            // So does the watchdog's: its position is checked against the saved ones, and would be refused.
            var watchdog = renamed is var (was, now) && slot.Watchdog.ParkName == was
                ? slot.Watchdog with { ParkName = now }
                : slot.Watchdog;
            if (deleted is not null) (actions, watchdog) = Without(deleted, actions, watchdog);
            return slot with { Park = changed, LimitActions = actions, Watchdog = watchdog };
        });

    // A position that something parks at is not deleted. What only remembers it, as it does something else now, forgets
    // it: a later position of the same name would be taken up unasked.
    private static (LimitActionSettings Actions, WatchdogSettings Watchdog) Without(
        string name, LimitActionSettings actions, WatchdogSettings watchdog)
    {
        void Refuse(string what) =>
            throw new SettingsException($"{what} parks at {name}: choose another position there first");
        if (actions.MeridianPark == name)
        {
            if (actions.Meridian == LimitAction.Park) Refuse("The meridian limit");
            actions = actions with { MeridianPark = null };
        }
        if (actions.HorizonPark == name)
        {
            if (actions.Horizon == LimitAction.Park) Refuse("The horizon limit");
            actions = actions with { HorizonPark = null };
        }
        if (watchdog.ParkName == name)
        {
            if (watchdog.GoneAction == GoneAction.Park) Refuse("The watchdog");
            watchdog = watchdog with { ParkName = null };
        }
        return (actions, watchdog);
    }

    private static void Existing(ParkSettings park, string name)
    {
        if (park.Positions.All(p => p.Name != name))
            throw new SettingsException($"There is no park position called {name}");
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    public SlewPreview? PreviewSlew(EquatorialCoordinates target)
    {
        if (session.ActiveOrNull is not { } mount) return null;
        return session.PreviewSlew(() =>
        {
            var at = mount.State.Read();
            return mount.Layer.PreviewSlew(target, measured: new AxisPosition(at.Axis1.Degrees, at.Axis2.Degrees));
        });
    }

    public bool WouldFlip(EquatorialCoordinates target) =>
        session.ActiveOrNull is { } mount && mount.Options.Geometry.Mode == AlignmentMode.GermanPolar
        && mount.Layer.DestinationSideOfPier(target, GotoSide.KeepCurrent) != mount.Layer.SideOfPier;

    public void SetTracking(bool on)
    {
        Ui("ClickTrackingCommand", $"{on}");
        Command(layer => layer.Tracking = on);
        if (on) SetGoing();
    }

    public void SetTrackingRate(TrackingRate rate)
    {
        Ui("SetTrackingRate", $"{rate}");
        Command(layer => layer.TrackingRate = rate);
    }

    public void Slew(EquatorialCoordinates target) =>
        GoTo(target, layer => layer.SlewToCoordinatesAsync(target));

    public void SlewKeepingSide(EquatorialCoordinates target) =>
        GoTo(target, layer => layer.SlewToCoordinatesAsync(target, GotoSide.KeepCurrent), Caller.Spiral);

    public void SlewToNormalSide()
    {
        var target = session.Mount.State.Read().RaDec;
        GoTo(target, layer => layer.SlewToCoordinatesAsync(target, GotoSide.Normal), Caller.Pec);
    }

    private void GoTo(EquatorialCoordinates target, Func<PointingLayer, Task> slew, string? asking = null)
    {
        // GSServer's goto dialog entry, whose "to" columns the log tools read the destination from.
        Ui("AcceptRaGoToDialog", Invariant($"to|{target.RightAscensionHours}|{target.DeclinationDegrees}"), direct: true);
        Command(layer => _ = slew(layer), asking);
        SetGoing();
    }

    public void Sync(EquatorialCoordinates position)
    {
        Ui("SyncCmd", Invariant($"{position.RightAscensionHours}|{position.DeclinationDegrees}"));
        Command(layer => layer.SyncToCoordinates(position, byHand: true));
    }

    public void MoveAxis(Axis axis, double degreesPerSecond)
    {
        // The direction buttons move the angle as the model and the sky have it, not as the mount counts it.
        Command(layer => layer.MoveAxis(axis,
            axis == Axis.Axis2 && layer.DeclinationMirrored ? -degreesPerSecond : degreesPerSecond));
        if (degreesPerSecond != 0) SetGoing();
    }

    public void Abort()
    {
        Ui("ClickStopCommand");
        session.NoteStop();
        Command(layer => layer.AbortSlew());
    }

    public void EmergencyStop()
    {
        Ui("EmergencyStop");
        session.EmergencyStop();
    }

    public long Stops => session.Stops;

    public void FlipSideOfPier()
    {
        Ui("AcceptFlipDialogCommand");
        Command(layer => layer.SideOfPier = layer.SideOfPier == PierSide.East ? PierSide.West : PierSide.East);
        SetGoing();
    }

    public MountInformation ReadMountInformation()
    {
        var mount = session.Mount;
        if (mount.Driver is IMountInformation driver) return driver.ReadMountInformation();
        // What any mount that moves by steps can say.
        var axes = (IAxisActuator)mount.Driver;
        return new MountInformation(
            mount.Driver.Metadata.DisplayName, null, axes.StepsPerRevolution(Axis.Axis1),
            axes.StepsPerRevolution(Axis.Axis2));
    }

    public void Park()
    {
        // GSServer's park click, which says whether the mount was parked.
        Ui("ClickPark", "False", direct: true);
        Command(layer => _ = layer.Park());
    }

    public void Unpark()
    {
        Ui("ClickPark", "True", direct: true);
        Command(layer => layer.Unpark());
        SetGoing();
    }

    public void SetPark()
    {
        if (session.ActiveOrNull?.Layer.AtPark == true)
            throw new SettingsException($"Unpark {SlotLabel.ChooserName(session.Slot)} to change its park position");
        Ui("SetPark");
        Command(layer => layer.SetPark());
    }

    public void ReSync(bool home, string? park = null)
    {
        if (home)
        {
            Ui("ReSyncCommand", "Home");
            Command(layer => layer.ReSyncToHome());
            return;
        }
        // Looked up here, where the saved positions are. Default's own is the layer's, which has it even for a fork
        // whose site is no longer in the settings: null asks for it.
        var stored = DefaultPark.Stored(park);
        var at = DefaultPark.Find(settings.GetSlot(session.Slot).Park, stored, null);
        if (stored is not null && at is null) throw new SettingsException($"There is no park position named {stored}");
        Ui("ReSyncCommand", $"Park|{stored ?? DefaultPark.Name}");
        Command(layer => layer.ReSyncToPark(at));
    }

    public EquatorialCoordinates? MeridianTest(bool parkWest, int minutesEast)
    {
        var slot = settings.GetSlot(session.Slot);
        if (slot.DriverId != ExampleSite.SimulatorDriver) return null;
        var mount = session.Mount;
        if (!MayTestMeridian(slot, mount)) return null;
        Ui("MeridianTestCommand", Invariant($"{(parkWest ? "West" : "East")}|{minutesEast}"));
        EquatorialCoordinates? target = null;
        // The layer of the mount just looked at, and not whichever is connected by now: a closed one refuses.
        Command(_ => target = mount.Layer.SetUpMeridianTest(
            parkWest, minutesEast, MountRecords.SelectedPark(slot)), Caller.MeridianTest);
        SetGoing();
        return target;
    }

    public void FindHome()
    {
        Ui("AcceptHomeDialogCmd");
        Command(layer => _ = layer.FindHome());
        SetGoing();
    }

    public void AutoHome(int maximumDegrees = 100, int declinationOffsetDegrees = 0)
    {
        var sensor = settings.GetSlot(session.Slot).AutoHomeSensor ?? new AxisPosition(90, 90);
        // GSServer's entry for the dialog's Start, by which its log tools know who asked.
        Ui("StartAutoHomeDialogCommand");
        Command(layer => _ = layer.AutoHome(maximumDegrees, declinationOffsetDegrees, sensor));
        Announce(MountAnnouncement.AutoHome);
    }

    public void SaveSpiral(SpiralSettings spiral)
    {
        Ui("SaveSpiral", Invariant($"{spiral.WidthArcseconds}|{spiral.HeightArcseconds}|{spiral.Limits}"));
        settings.UpdateSlot(session.Slot, slot => slot with { Spiral = spiral });
    }

    public void SaveAutoHomeSensor(AxisPosition? sensor)
    {
        Ui("SaveAutoHomeSensor", sensor is { } s ? Invariant($"{s.Axis1Degrees}|{s.Axis2Degrees}") : "");
        settings.UpdateSlot(session.Slot, slot => slot with { AutoHomeSensor = sensor });
    }

    public void GoBackToSavedSite()
    {
        Ui("GoBackToSavedSite");
        session.SitePushes.GoBack();
    }

    public void PulseGuide(GuideDirection direction, int milliseconds, double? degreesPerSecond)
    {
        var received = session.Clock.GetTimestamp();
        Ui("PulseGuide", Invariant($"{direction}|{milliseconds}|{degreesPerSecond}"), direct: true);
        Command(layer => layer.PulseGuide(direction, milliseconds, degreesPerSecond, received));
    }

    // The log is told that the panel's own caller asks, unless another is named.
    private void Command(Action<PointingLayer> command, string? asking = null)
    {
        using var _ = Caller.Named(asking ?? caller);
        session.Command(command);
    }

    // The command just given set the mount going: tracking turned on, a slew, a move, an unpark. To the watchdog
    // that is more than a use of the pages: after it has acted it is armed again, whether or not the pages count.
    private void SetGoing() => session.Watchdog?.SetGoing();

    /// <summary>
    /// What the user did on the dashboard, as GSServer's window writes it: device Ui, category Interface. A command
    /// is Execute with its name first; the clicks and dialog entries GSServer's log tools look for are the method.
    /// </summary>
    private void Ui(string command, string detail = "", bool direct = false)
    {
        // Someone is at the pages: the watchdog counts a command as that, and an open page alone it does not.
        session.Watchdog?.UiTouched();
        if (monitor is null) return;
        if (direct)
            monitor.Log(MonitorDevice.Ui, MonitorCategory.Interface, MonitorType.Information, session.Slot, detail, command);
        else
            UiLog.Write(monitor, session.Slot, command, detail);
    }

    private static string Invariant(FormattableString text) => FormattableString.Invariant(text);
}
