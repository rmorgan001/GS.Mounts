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
using GS.Mounts.Abstractions;
using System.Collections;
using System.Runtime.InteropServices;
using ASCOM;
using ASCOM.DeviceInterface;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Setup;
using GS.Mounts.Abstractions.State;
using GS.Mounts.Core.Astronomy;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Pointing;
using GS.Mounts.LocalServer.Sessions;
using PierSide = ASCOM.DeviceInterface.PierSide;

namespace GS.Mounts.LocalServer.Com;

/// <summary>
/// ITelescopeV4 for one slot (spec section 11.7). It holds no state of the mount: reads come from the latest
/// snapshot and commands go through the session to the pointing layer.
/// </summary>
[ComVisible(true), ClassInterface(ClassInterfaceType.None)]
public abstract class TelescopeComBase : ComObjectBase, ITelescopeV4, IDisposable
{
    private static readonly TimeSpan SetupTimeout = TimeSpan.FromMinutes(15);
    // DriverVersion's, which ASCOM asks to be the major and minor numbers only.
    private static readonly string Version =
        typeof(TelescopeComBase).Assembly.GetName().Version?.ToString(2) ?? "0.1";
    // The release in full, for DriverInfo, which is free text.
    private static readonly string Release =
        typeof(TelescopeComBase).Assembly.GetName().Version?.ToString(3) ?? Version;

    // The last Connect or Disconnect, so that its failure can be reported by Connecting.
    private Task? _transition;

    private DriverRecords? _records;

    private protected TelescopeComBase(ComContext context, int slot) : base(context, slot, "Ascom")
    {
        Records.Write(MonitorType.Information, ".ctor",
            $"Instance ID|{InstanceId}|Driver ID|{ComRegistration.Description(slot)}");
    }

    private DriverRecords Records => _records ??= new DriverRecords(Context.Monitor, Slot, InstanceId);

    private protected override void LogStarted(MemberKind kind, string member, string arguments)
    {
        // As GSServer, a pulse that is about to be refused is not logged as a command; its refusal is. The log
        // tools would otherwise wait for a pulse that never ran.
        if (member == nameof(PulseGuide) && !CanTakePulse()) return;
        Records.Started(kind, member, arguments);
    }

    // GSServer's checks ahead of its entry: connected, not parked, not slewing, tracking.
    private bool CanTakePulse() =>
        Session.IsConnected(InstanceId) && Session.ActiveOrNull is { } mount
        && !mount.Layer.AtPark && !mount.Layer.Slewing && mount.Layer.Tracking
        && Context.Settings.GetSlot(Slot).ControlMode != ControlMode.ApiExclusive;

    private protected override void LogFinished(
        MemberKind kind, string member, string arguments, object? result, long start)
    {
        Records.Finished(kind, member, result);
        if (kind == MemberKind.Get && member is nameof(RightAscension) or nameof(Declination)) LogInternal(member);
    }

    // GSServer's second entry: the coordinate as the mount holds it, before any change of equinox.
    private void LogInternal(string member)
    {
        if (!Records.Wants(MonitorType.Data)) return;
        // Making an entry must never fail the reading it follows.
        if (Session.ActiveOrNull is not { } mount) return;
        try
        {
            var now = mount.State.Current;
            var own = mount.Layer.Topocentric(
                new AxisPosition(now.Axis1.Degrees, now.Axis2.Degrees), now.SiderealTimeHours);
            Records.Internal(member,
                member == nameof(RightAscension) ? own.RightAscensionHours : own.DeclinationDegrees);
        }
        catch (Exception e)
        {
            System.Diagnostics.Trace.TraceWarning("Logging {0}: {1}", member, e.Message);
        }
    }

    private protected override void LogFailed(
        MemberKind kind, string member, string arguments, Exception translated, Exception cause, long start) =>
        Records.Failed(kind, member, translated, cause);

    // GSServer's two sky columns: hours and degrees written as the ASCOM utilities do.
    private static string Equatorial(double hours, double degrees) =>
        $"{Sexagesimal.Hours(hours)}|{Sexagesimal.Degrees(degrees)}";

    private static string Horizontal(double azimuth, double altitude) =>
        $"{Sexagesimal.Degrees(azimuth)}|{Sexagesimal.Degrees(altitude)}";

    // The target as GSServer logs it with SlewToTarget and SyncToTarget; empty columns if none is set.
    private string Target(bool written)
    {
        try
        {
            var (ra, dec) = (Layer.TargetRightAscension, Layer.TargetDeclination);
            return written ? Equatorial(ra, dec) : Text($"{ra}|{dec}");
        }
        catch (Exception e) when (e is TargetNotSetException or MountNotConnectedException)
        {
            // The call that follows refuses, and says why.
            return "|";
        }
    }

    private MountSession Session => Context.Slots[Slot];

    private ActiveMount Mount => Session.IsConnected(InstanceId)
        ? Session.Mount
        : throw new MountNotConnectedException($"{SlotLabel.ChooserName(Slot)} is not connected");

    private MountCapabilities Can => Mount.Options.Capabilities;

    private PointingLayer Layer => Mount.Layer;

    // Flags, which stay true to the mount however old the position is.
    private MountSnapshot Flags => Mount.State.Current;

    // The position, which is refused once stale.
    private MountSnapshot Position => Mount.State.Read();

    // ---- Connection --------------------------------------------------------------------------------------

    public bool Connected
    {
        get => Get(nameof(Connected), () => Session.IsConnected(InstanceId));
        set => Set(nameof(Connected), value, () =>
        {
            if (value) Session.Connect(InstanceId);
            else Session.Disconnect(InstanceId);
        });
    }

    public bool Connecting => Get(nameof(Connecting), () =>
    {
        var transition = Volatile.Read(ref _transition);
        if (transition is null) return false;
        if (!transition.IsCompleted) return true;
        // A failure is reported to one reader, once.
        if (Interlocked.CompareExchange(ref _transition, null, transition) == transition && transition.IsFaulted)
            transition.GetAwaiter().GetResult();
        return false;
    });

    public void Connect() => Invoke(nameof(Connect), "true",
        () => Volatile.Write(ref _transition, Session.ConnectAsync(InstanceId)));

    public void Disconnect() => Invoke(nameof(Disconnect), "false",
        () => Volatile.Write(ref _transition, Session.DisconnectAsync(InstanceId)));

    public void Dispose() => Invoke(nameof(Dispose), "", () =>
    {
        try
        {
            if (Session.IsConnected(InstanceId)) Session.Disconnect(InstanceId);
        }
        catch (ObjectDisposedException)
        {
            // The server is closing, which disconnects everyone.
        }
    });

    // ---- Identity ----------------------------------------------------------------------------------------

    public string Name => Get(nameof(Name), () => Named(Context.Settings.GetSlot(Slot).InstrumentName) ?? ComRegistration.Description(Slot));

    public string Description => Get(nameof(Description), () =>
        Named(Context.Settings.GetSlot(Slot).InstrumentDescription) ?? $"GreenSwamp Mounts telescope driver, {SlotLabel.ChooserName(Slot)}");

    private static string? Named(string? chosen) => string.IsNullOrWhiteSpace(chosen) ? null : chosen.Trim();

    public string DriverInfo => Get(nameof(DriverInfo), () => $"GreenSwamp Mounts {Release}, GPL v3");

    public string DriverVersion => Get(nameof(DriverVersion), () => Version);

    public short InterfaceVersion => Get(nameof(InterfaceVersion), () => (short)4);

    public ArrayList SupportedActions => Get(nameof(SupportedActions),
        () => (ArrayList)new DispatchArrayList([.. PerformanceFigures.ActionNamesFor(Context.Settings.Server.PointingModel)]));

    // The gs.* actions read figures kept in memory: nothing is sent to the mount.
    public string Action(string ActionName, string ActionParameters) => Call(MemberKind.Method, nameof(Action),
        $"ActionName:{ActionName}, ActionParameters:'{ActionParameters}'", () =>
            PerformanceFigures.IsAction(ActionName, Context.Settings.Server.PointingModel)
                ? Session.Performance.Run(ActionName, Mount)
                : throw new ActionNotImplementedException(ActionName));

    // ASCOM's SetupDialog does not return until the user has finished.
    public void SetupDialog() => Invoke(nameof(SetupDialog), "", () =>
    {
        if (Context.Setup is not { } setup) throw new MethodNotImplementedException(nameof(SetupDialog));
        var result = setup.RequestSetup(Slot, SetupTimeout);
        // GSServer's columns. A wait that timed out leaves the page open.
        var open = result == SetupResult.TimedOut;
        Records.Write(MonitorType.Information, nameof(SetupDialog), $"Open:{open}, Finished:{!open}");
    });

    public void CommandBlind(string Command, bool Raw) => RawCommand(nameof(CommandBlind), Command, Raw);

    public bool CommandBool(string Command, bool Raw)
    {
        RawCommand(nameof(CommandBool), Command, Raw);
        return false;
    }

    public string CommandString(string Command, bool Raw)
    {
        RawCommand(nameof(CommandString), Command, Raw);
        return "";
    }

    private void RawCommand(string member, string command, bool raw) => Invoke(member, $"{command},{raw}", () =>
    {
        _ = Mount;
        throw new MethodNotImplementedException(member);
    });

    // ---- State -------------------------------------------------------------------------------------------

    public IStateValueCollection DeviceState => Get(nameof(DeviceState), () =>
    {
        var mount = Mount;
        var snapshot = mount.State.Current;
        MountSnapshot? position = null;
        try
        {
            position = snapshot = mount.State.Read();
        }
        catch (PositionStaleException)
        {
            // The values that depend on the position are left out, as their properties refuse them.
        }
        var values = new List<IStateValue>
        {
            new StateValue(nameof(AtPark), snapshot.AtPark),
            new StateValue(nameof(IsPulseGuiding), snapshot.IsPulseGuidingRa || snapshot.IsPulseGuidingDec),
            new StateValue(nameof(SiderealTime), mount.Layer.SiderealTimeHours),
            new StateValue(nameof(Tracking), snapshot.Tracking),
            new StateValue(nameof(UTCDate), Context.Clock.ToUtc(Context.Clock.GetTimestamp())),
            new StateValue("TimeStamp", DateTime.Now)
        };
        var slewing = snapshot.Slew != SlewState.None;
        if (slewing || mount.Layer.LastError is null) values.Add(new StateValue(nameof(Slewing), slewing));
        if (position is not null)
        {
            values.Add(new StateValue(nameof(Altitude), position.AltAz.AltitudeDegrees));
            values.Add(new StateValue(nameof(AtHome), position.AtHome));
            values.Add(new StateValue(nameof(Azimuth), position.AltAz.AzimuthDegrees));
            values.Add(new StateValue(nameof(Declination), position.RaDec.DeclinationDegrees));
            values.Add(new StateValue(nameof(RightAscension), position.RaDec.RightAscensionHours));
            values.Add(new StateValue(nameof(SideOfPier), (PierSide)(int)position.SideOfPier));
        }
        return (IStateValueCollection)new StateValueCollection(values);
    });

    public double RightAscension => Get(nameof(RightAscension), () => Position.RaDec.RightAscensionHours);

    public double Declination => Get(nameof(Declination), () => Position.RaDec.DeclinationDegrees);

    public double Altitude => Get(nameof(Altitude), () => Position.AltAz.AltitudeDegrees);

    public double Azimuth => Get(nameof(Azimuth), () => Position.AltAz.AzimuthDegrees);

    public bool AtHome => Get(nameof(AtHome), () => Position.AtHome);

    public bool AtPark => Get(nameof(AtPark), () => Flags.AtPark);

    public bool Slewing => Get(nameof(Slewing), () =>
    {
        var mount = Mount;
        if (mount.State.Current.Slew != SlewState.None) return true;
        // An asynchronous motion that failed says so here.
        if (mount.Layer.LastError is { } failure) throw new DriverException(failure.Message, failure);
        return false;
    });

    public bool IsPulseGuiding => Get(nameof(IsPulseGuiding), () =>
    {
        if (!Can.CanPulseGuide) throw new PropertyNotImplementedException(nameof(IsPulseGuiding), false);
        var flags = Flags;
        return flags.IsPulseGuidingRa || flags.IsPulseGuidingDec;
    });

    public double SiderealTime => Get(nameof(SiderealTime), () => Layer.SiderealTimeHours);

    public DateTime UTCDate
    {
        get => Get(nameof(UTCDate), () =>
        {
            _ = Mount;
            return Context.Clock.ToUtc(Context.Clock.GetTimestamp());
        });
        // The time comes from this computer's clock.
        set => Unsettable(nameof(UTCDate), value);
    }

    // ---- The mount and site ------------------------------------------------------------------------------

    public AlignmentModes AlignmentMode =>
        Get(nameof(AlignmentMode), () => (AlignmentModes)(int)Mount.Options.Geometry.Mode);

    public EquatorialCoordinateType EquatorialSystem =>
        Get(nameof(EquatorialSystem), () => (EquatorialCoordinateType)(int)Mount.Options.EquatorialSystem);

    public double SiteLatitude
    {
        get => Get(nameof(SiteLatitude), () => Mount.Options.Site.LatitudeDegrees);
        set => Set(nameof(SiteLatitude), value,
            () => ChangeSite(nameof(SiteLatitude), value, -90, 90, site => site with { LatitudeDeg = value }));
    }

    public double SiteLongitude
    {
        get => Get(nameof(SiteLongitude), () => Mount.Options.Site.LongitudeDegrees);
        set => Set(nameof(SiteLongitude), value,
            () => ChangeSite(nameof(SiteLongitude), value, -180, 180, site => site with { LongitudeDeg = value }));
    }

    public double SiteElevation
    {
        get => Get(nameof(SiteElevation), () => Mount.Options.Site.ElevationMetres);
        set => Set(nameof(SiteElevation), value,
            // ASCOM's range; a saved site may also be a little lower.
            () => ChangeSite(nameof(SiteElevation), value, -300, 10000,
                site => site with { ElevationM = value }));
    }

    // Saved in millimetres; ASCOM wants metres. A size not saved is not implemented.
    public double ApertureArea => Optic(nameof(ApertureArea), o => o.ApertureMm, mm => Math.PI * mm * mm / 4e6);

    public double ApertureDiameter => Optic(nameof(ApertureDiameter), o => o.ApertureMm, mm => mm / 1000);

    public double FocalLength => Optic(nameof(FocalLength), o => o.FocalLengthMm, mm => mm / 1000);

    public bool DoesRefraction
    {
        // Only conversions from and to J2000 are corrected, as in GSServer.
        get => Get(nameof(DoesRefraction), () =>
            Mount.Options is { Refraction: true, EquatorialSystem: GS.Mounts.Core.Domain.EquatorialSystem.J2000 });
        set => Unsettable(nameof(DoesRefraction), value);
    }

    // ---- Capabilities ------------------------------------------------------------------------------------

    public bool CanFindHome => Get(nameof(CanFindHome), () => Can.CanFindHome);
    public bool CanPark => Get(nameof(CanPark), () => Can.CanPark);
    public bool CanUnpark => Get(nameof(CanUnpark), () => Can.CanUnpark);
    public bool CanSetPark => Get(nameof(CanSetPark), () => Can.CanSetPark);
    public bool CanPulseGuide => Get(nameof(CanPulseGuide), () => Can.CanPulseGuide);
    public bool CanSetGuideRates => Get(nameof(CanSetGuideRates), () => Can.CanSetGuideRates);
    public bool CanSetTracking => Get(nameof(CanSetTracking), () => Can.CanSetTracking);
    public bool CanSetRightAscensionRate =>
        Get(nameof(CanSetRightAscensionRate), () => Can.CanSetRightAscensionRate);
    public bool CanSetDeclinationRate => Get(nameof(CanSetDeclinationRate), () => Can.CanSetDeclinationRate);
    public bool CanSetPierSide => Get(nameof(CanSetPierSide), () => Can.CanSetPierSide);
    public bool CanSlew => Get(nameof(CanSlew), () => Can.CanSlew);
    public bool CanSlewAsync => Get(nameof(CanSlewAsync), () => Can.CanSlewAsync);
    public bool CanSlewAltAz => Get(nameof(CanSlewAltAz), () => Can.CanSlewAltAz);
    public bool CanSlewAltAzAsync => Get(nameof(CanSlewAltAzAsync), () => Can.CanSlewAltAzAsync);
    public bool CanSync => Get(nameof(CanSync), () => Can.CanSync);
    public bool CanSyncAltAz => Get(nameof(CanSyncAltAz), () => Can.CanSyncAltAz);

    public bool CanMoveAxis(TelescopeAxes Axis) =>
        Call(MemberKind.Method, nameof(CanMoveAxis), $"{Axis}", () => Movable(Axis));

    private bool Movable(TelescopeAxes axis)
    {
        var can = Can;
        return axis switch
        {
            TelescopeAxes.axisPrimary => can.CanMoveAxis1,
            TelescopeAxes.axisSecondary => can.CanMoveAxis2,
            TelescopeAxes.axisTertiary => false,
            _ => throw new InvalidValueException($"Unknown axis {axis}")
        };
    }

    public IAxisRates AxisRates(TelescopeAxes Axis) => Call(MemberKind.Method, nameof(AxisRates), $"{Axis}",
        () => (IAxisRates)(Movable(Axis)
            ? new AxisRates(new Rate(0, Mount.Options.MaximumAxisRate))
            : new AxisRates()));

    public ITrackingRates TrackingRates => Get(nameof(TrackingRates), () =>
    {
        _ = Mount;
        return (ITrackingRates)new TrackingRates();
    });

    // ---- Tracking and guiding ----------------------------------------------------------------------------

    public bool Tracking
    {
        get => Get(nameof(Tracking), () => Flags.Tracking);
        set => Set(nameof(Tracking), value, () => Move(layer => layer.Tracking = value));
    }

    public DriveRates TrackingRate
    {
        get => Get(nameof(TrackingRate), () => (DriveRates)(int)Flags.TrackingRate);
        set => Set(nameof(TrackingRate), value, () => Move(layer => layer.TrackingRate = (TrackingRate)(int)value));
    }

    public double RightAscensionRate
    {
        get => Get(nameof(RightAscensionRate), () => Flags.RaRateOffset);
        set => Set(nameof(RightAscensionRate), value, () => Move(layer => layer.RightAscensionRate = value));
    }

    public double DeclinationRate
    {
        get => Get(nameof(DeclinationRate), () => Flags.DecRateOffset);
        set => Set(nameof(DeclinationRate), value, () => Move(layer => layer.DeclinationRate = value));
    }

    public double GuideRateRightAscension
    {
        get => Get(nameof(GuideRateRightAscension), () => Layer.GuideRateRightAscension);
        set => Set(nameof(GuideRateRightAscension), value,
            () => Move(layer => layer.GuideRateRightAscension = value));
    }

    public double GuideRateDeclination
    {
        get => Get(nameof(GuideRateDeclination), () => Layer.GuideRateDeclination);
        set => Set(nameof(GuideRateDeclination), value, () => Move(layer => layer.GuideRateDeclination = value));
    }

    public void PulseGuide(GuideDirections Direction, int Duration)
    {
        // Before anything else: the time the request arrived, for the pulse timings.
        var received = Context.Clock.GetTimestamp();
        Motion(nameof(PulseGuide), Text($"{Direction},{Duration}"),
            layer => layer.PulseGuide((GuideDirection)(int)Direction, Duration, receivedTicks: received));
    }

    // ---- Pier side ---------------------------------------------------------------------------------------

    public PierSide SideOfPier
    {
        get => Get(nameof(SideOfPier), () => (PierSide)(int)Position.SideOfPier);
        set => Set(nameof(SideOfPier), value,
            () => Move(layer => layer.SideOfPier = (Core.Domain.PierSide)(int)value));
    }

    public PierSide DestinationSideOfPier(double RightAscension, double Declination) => Call(MemberKind.Method,
        nameof(DestinationSideOfPier), Text($"RA|{RightAscension}|Dec|{Declination}"),
        () => (PierSide)(int)Layer.DestinationSideOfPier(new(RightAscension, Declination)));

    // ---- Targets and slews -------------------------------------------------------------------------------

    public double TargetRightAscension
    {
        get => Get(nameof(TargetRightAscension), () => Layer.TargetRightAscension);
        set => Set(nameof(TargetRightAscension), value,
            () => Session.Command(Checked(layer => layer.TargetRightAscension = value)));
    }

    public double TargetDeclination
    {
        get => Get(nameof(TargetDeclination), () => Layer.TargetDeclination);
        set => Set(nameof(TargetDeclination), value,
            () => Session.Command(Checked(layer => layer.TargetDeclination = value)));
    }

    public short SlewSettleTime
    {
        get => Get(nameof(SlewSettleTime), () => (short)Layer.SlewSettleTime.TotalSeconds);
        set => Set(nameof(SlewSettleTime), value,
            () => Session.Command(Checked(layer => layer.SlewSettleTime = TimeSpan.FromSeconds(value))));
    }

    public void SlewToCoordinates(double RightAscension, double Declination) => Motion(nameof(SlewToCoordinates),
        Equatorial(RightAscension, Declination),
        layer => layer.SlewToCoordinates(new(RightAscension, Declination)));

    public void SlewToCoordinatesAsync(double RightAscension, double Declination) => Motion(
        nameof(SlewToCoordinatesAsync), Equatorial(RightAscension, Declination),
        layer => _ = layer.SlewToCoordinatesAsync(new(RightAscension, Declination)));

    public void SlewToTarget() =>
        Motion(nameof(SlewToTarget), Target(written: false), layer => layer.SlewToTarget());

    public void SlewToTargetAsync() => Motion(nameof(SlewToTargetAsync), Target(written: false),
        layer => _ = layer.SlewToTargetAsync());

    public void SlewToAltAz(double Azimuth, double Altitude) => Motion(nameof(SlewToAltAz),
        Horizontal(Azimuth, Altitude), layer => layer.SlewToAltAz(new(Azimuth, Altitude)));

    public void SlewToAltAzAsync(double Azimuth, double Altitude) => Motion(nameof(SlewToAltAzAsync),
        Horizontal(Azimuth, Altitude), layer => _ = layer.SlewToAltAzAsync(new(Azimuth, Altitude)));

    public void SyncToCoordinates(double RightAscension, double Declination) => Motion(nameof(SyncToCoordinates),
        Equatorial(RightAscension, Declination),
        layer => layer.SyncToCoordinates(new(RightAscension, Declination)));

    public void SyncToTarget() =>
        Motion(nameof(SyncToTarget), Target(written: true), layer => layer.SyncToTarget());

    public void SyncToAltAz(double Azimuth, double Altitude) => Motion(nameof(SyncToAltAz),
        Horizontal(Azimuth, Altitude), layer => layer.SyncToAltAz(new(Azimuth, Altitude)));

    // Allowed whoever has control: stopping is always welcome.
    public void AbortSlew() => Invoke(nameof(AbortSlew), "", () =>
    {
        Session.Command(Checked(layer => _ = layer.BeginAbortSlew()));
        // Nothing is left for the watchdog to watch.
        Session.Watchdog?.MoveEnded(Core.Domain.Axis.Axis1);
        Session.Watchdog?.MoveEnded(Core.Domain.Axis.Axis2);
    });

    public void MoveAxis(TelescopeAxes Axis, double Rate) => Invoke(nameof(MoveAxis), Text($"{Axis}, {Rate}"), () =>
    {
        if (!Movable(Axis)) throw new MethodNotImplementedException($"{nameof(MoveAxis)} {Axis}");
        Move(layer => layer.MoveAxis((Axis)(int)Axis, Rate));
        // The client has the axis now, and is watched until it ends the move.
        Session.Watchdog?.MoveStarted(InstanceId, (Axis)(int)Axis, Rate);
    });

    public void FindHome() => Motion(nameof(FindHome), "", layer => _ = layer.FindHome());

    public void Park() => Motion(nameof(Park), "", layer => _ = layer.Park());

    public void Unpark() => Motion(nameof(Unpark), "", layer => layer.Unpark());

    public void SetPark() => Motion(nameof(SetPark), "", layer => layer.SetPark());

    // ---- Calls -------------------------------------------------------------------------------------------

    // A command from this client, which must be connected.
    private Action<PointingLayer> Checked(Action<PointingLayer> command)
    {
        _ = Mount;
        return command;
    }

    // A command that moves the mount or changes how it moves, refused while the mount API has control.
    private void Move(Action<PointingLayer> command)
    {
        var checkedCommand = Checked(command);
        if (Context.Settings.GetSlot(Slot).ControlMode == ControlMode.ApiExclusive)
            throw new System.InvalidOperationException($"{SlotLabel.ChooserName(Slot)} is under API control");
        Session.Command(checkedCommand);
    }

    private void Motion(string method, string arguments, Action<PointingLayer> command) =>
        Invoke(method, arguments, () => Move(command));

    private double Optic(string property, Func<OpticsSettings, double> size, Func<double, double> metres) =>
        Get(property, () => size(Context.Settings.GetSlot(Slot).Optics) is > 0 and var mm
            ? metres(mm)
            : throw new PropertyNotImplementedException(property, false));

    private T Absent<T>(string property) =>
        Get<T>(property, () => throw new PropertyNotImplementedException(property, false));

    // A client changes the slot's own copy of its site, never a saved site that others share.
    private void ChangeSite(
        string property, double value, double minimum, double maximum, Func<CustomSite, CustomSite> change)
    {
        var mount = Mount;
        // Not a number is outside every range.
        if (!(value >= minimum && value <= maximum)) throw new RangeException(property, value, minimum, maximum);
        var slot = Context.Settings.GetSlot(Slot);
        if (!slot.AllowClientSiteChanges)
            throw new ASCOM.InvalidOperationException($"{SlotLabel.ChooserName(Slot)} does not let clients change its site");
        var before = Present(slot);
        // Applications often write the site as they connect; what is there already changes nothing. Nor, for a saved
        // site, does the same place with fewer figures: the link is worth more than the difference.
        var after = change(before);
        if (after == before || slot.Site?.Mode == SiteMode.Linked && after.IsRoundingOf(before)) return;
        if (slot.ControlMode == ControlMode.ApiExclusive)
            throw new System.InvalidOperationException($"{SlotLabel.ChooserName(Slot)} is under API control");
        // The drift alignment works its star out from the site: it is not changed under a stage, whoever asks. Refused
        // and not kept for later: the client would be told it was done, and read back the site as it was.
        if (Session.DriftRunning)
            throw new ASCOM.InvalidOperationException(
                $"The site of {SlotLabel.ChooserName(Slot)} cannot be changed while a drift alignment runs");
        Session.RequireNotHeld();
        // Laid over the site as it is when saved, so that another value written meanwhile stays.
        Context.Settings.UpdateSlot(Slot, s =>
        {
            var was = Present(s);
            // The horizon belongs to the spot: it stays unless the client has moved the mount.
            return s with { Site = SlotSite.Of(change(was).WithHorizonOf(was)) };
        });
        if (slot.Site?.Mode == SiteMode.Linked) Session.SiteChangedBy = $"ASCOM client {InstanceId}";

        CustomSite Present(SlotSettings of) =>
            Context.Sites?.OwnCopy(of.Site) ?? of.Site?.Custom ?? CustomSite.From(mount.Options.Site);
    }

    private void Unsettable<T>(string property, T value) =>
        Set(property, value, () => throw new PropertyNotImplementedException(property, true));
}
