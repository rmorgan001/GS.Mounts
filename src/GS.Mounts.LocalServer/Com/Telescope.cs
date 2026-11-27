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
using System.Collections;
using System.Diagnostics;
using System.Runtime.InteropServices;
using ASCOM;
using ASCOM.DeviceInterface;
using NotImplemented = ASCOM.MethodNotImplementedException;
using NoProperty = ASCOM.PropertyNotImplementedException;

namespace GS.Mounts.LocalServer.Com;

[ComVisible(true), Guid(ComIds.Telescope1), ProgId("ASCOM.GS.Mounts.Telescope1")]
[ClassInterface(ClassInterfaceType.None), ComDefaultInterface(typeof(ITelescopeV4))]
public sealed class Telescope1() : TelescopeComBase(1), ITelescopeV4;

[ComVisible(true), Guid(ComIds.Telescope2), ProgId("ASCOM.GS.Mounts.Telescope2")]
[ClassInterface(ClassInterfaceType.None), ComDefaultInterface(typeof(ITelescopeV4))]
public sealed class Telescope2() : TelescopeComBase(2), ITelescopeV4;

/// <summary>Spike telescope: fixed values, every optional capability off.</summary>
[ComVisible(true), ClassInterface(ClassInterfaceType.None)]
public abstract class TelescopeComBase : ITelescopeV4, IDisposable
{
    private readonly int _slot;
    private bool _connected;

    protected TelescopeComBase(int slot)
    {
        _slot = slot;
        ServerLifetime.ObjectCreated();
    }

    ~TelescopeComBase() => ServerLifetime.ObjectFinalized();

    public bool Connected
    {
        get => _connected;
        set { Log.Write($"slot {_slot} Connected={value}"); _connected = value; }
    }
    public void Connect() => Connected = true;
    public void Disconnect() => Connected = false;
    public bool Connecting => false;
    public void Dispose() => _connected = false;

    public string Name => $"GreenSwamp Mounts {_slot} (spike)";
    public string Description => "GreenSwampMounts COM spike";
    public string DriverInfo => "COM spike returning fixed values";
    public string DriverVersion => "0.1";
    public short InterfaceVersion => 4;
    public ArrayList SupportedActions => new DispatchArrayList("ServerInfo", "Block");

    public string Action(string ActionName, string ActionParameters)
    {
        Log.Write($"slot {_slot} Action {ActionName} {ActionParameters}");
        switch (ActionName)
        {
            case "ServerInfo":
                return $"pid={Environment.ProcessId} apartment={Thread.CurrentThread.GetApartmentState()} x64={Environment.Is64BitProcess}";
            case "Block":
                var watch = Stopwatch.StartNew();
                Thread.Sleep(int.Parse(ActionParameters, System.Globalization.CultureInfo.InvariantCulture));
                return $"slot {_slot} blocked {watch.ElapsedMilliseconds} ms on {Thread.CurrentThread.GetApartmentState()}";
            default:
                throw new ActionNotImplementedException(ActionName);
        }
    }

    public IStateValueCollection DeviceState => new StateValueCollection(new List<IStateValue>
    {
        new StateValue(nameof(RightAscension), RightAscension),
        new StateValue(nameof(Declination), Declination),
        new StateValue("TimeStamp", DateTime.Now)
    });

    // Fixed telemetry
    public double RightAscension => 5.5;
    public double Declination => 22.0;
    public double Altitude => 45.0;
    public double Azimuth => 180.0;
    public double SiderealTime => 5.5;
    public DateTime UTCDate { get => DateTime.UtcNow; set => throw new NoProperty(nameof(UTCDate), true); }
    public bool AtHome => false;
    public bool AtPark => false;
    public bool Slewing => false;
    public bool Tracking { get => false; set => throw new NoProperty(nameof(Tracking), true); }
    public bool IsPulseGuiding => throw new NoProperty(nameof(IsPulseGuiding), false);
    public AlignmentModes AlignmentMode => AlignmentModes.algGermanPolar;
    public EquatorialCoordinateType EquatorialSystem => EquatorialCoordinateType.equTopocentric;
    public double SiteLatitude { get => 51.0; set => throw new NoProperty(nameof(SiteLatitude), true); }
    public double SiteLongitude { get => 0.0; set => throw new NoProperty(nameof(SiteLongitude), true); }
    public double SiteElevation { get => 0.0; set => throw new NoProperty(nameof(SiteElevation), true); }

    // Capabilities
    public bool CanFindHome => false;
    public bool CanPark => false;
    public bool CanPulseGuide => false;
    public bool CanSetDeclinationRate => false;
    public bool CanSetGuideRates => false;
    public bool CanSetPark => false;
    public bool CanSetPierSide => false;
    public bool CanSetRightAscensionRate => false;
    public bool CanSetTracking => false;
    public bool CanSlew => false;
    public bool CanSlewAltAz => false;
    public bool CanSlewAltAzAsync => false;
    public bool CanSlewAsync => false;
    public bool CanSync => false;
    public bool CanSyncAltAz => false;
    public bool CanUnpark => false;
    public bool CanMoveAxis(TelescopeAxes Axis) => false;
    public IAxisRates AxisRates(TelescopeAxes Axis) => new EmptyAxisRates();
    public ITrackingRates TrackingRates => new SiderealOnly();
    public DriveRates TrackingRate { get => DriveRates.driveSidereal; set => throw new NoProperty(nameof(TrackingRate), true); }

    // Not implemented in the spike
    public double ApertureArea => throw new NoProperty(nameof(ApertureArea), false);
    public double ApertureDiameter => throw new NoProperty(nameof(ApertureDiameter), false);
    public double FocalLength => throw new NoProperty(nameof(FocalLength), false);
    public bool DoesRefraction { get => throw new NoProperty(nameof(DoesRefraction), false); set => throw new NoProperty(nameof(DoesRefraction), true); }
    public double DeclinationRate { get => 0.0; set => throw new NoProperty(nameof(DeclinationRate), true); }
    public double RightAscensionRate { get => 0.0; set => throw new NoProperty(nameof(RightAscensionRate), true); }
    public double GuideRateDeclination { get => throw new NoProperty(nameof(GuideRateDeclination), false); set => throw new NoProperty(nameof(GuideRateDeclination), true); }
    public double GuideRateRightAscension { get => throw new NoProperty(nameof(GuideRateRightAscension), false); set => throw new NoProperty(nameof(GuideRateRightAscension), true); }
    public PierSide SideOfPier { get => throw new NoProperty(nameof(SideOfPier), false); set => throw new NoProperty(nameof(SideOfPier), true); }
    public short SlewSettleTime { get => throw new NoProperty(nameof(SlewSettleTime), false); set => throw new NoProperty(nameof(SlewSettleTime), true); }
    public double TargetDeclination { get => throw new NoProperty(nameof(TargetDeclination), false); set => throw new NoProperty(nameof(TargetDeclination), true); }
    public double TargetRightAscension { get => throw new NoProperty(nameof(TargetRightAscension), false); set => throw new NoProperty(nameof(TargetRightAscension), true); }
    public PierSide DestinationSideOfPier(double RightAscension, double Declination) => throw new NotImplemented(nameof(DestinationSideOfPier));
    public void SetupDialog() => throw new NotImplemented(nameof(SetupDialog));
    public void CommandBlind(string Command, bool Raw) => throw new NotImplemented(nameof(CommandBlind));
    public bool CommandBool(string Command, bool Raw) => throw new NotImplemented(nameof(CommandBool));
    public string CommandString(string Command, bool Raw) => throw new NotImplemented(nameof(CommandString));
    public void AbortSlew() => throw new NotImplemented(nameof(AbortSlew));
    public void FindHome() => throw new NotImplemented(nameof(FindHome));
    public void Park() => throw new NotImplemented(nameof(Park));
    public void Unpark() => throw new NotImplemented(nameof(Unpark));
    public void SetPark() => throw new NotImplemented(nameof(SetPark));
    public void MoveAxis(TelescopeAxes Axis, double Rate) => throw new NotImplemented(nameof(MoveAxis));
    public void PulseGuide(GuideDirections Direction, int Duration) => throw new NotImplemented(nameof(PulseGuide));
    public void SlewToAltAz(double Azimuth, double Altitude) => throw new NotImplemented(nameof(SlewToAltAz));
    public void SlewToAltAzAsync(double Azimuth, double Altitude) => throw new NotImplemented(nameof(SlewToAltAzAsync));
    public void SlewToCoordinates(double RightAscension, double Declination) => throw new NotImplemented(nameof(SlewToCoordinates));
    public void SlewToCoordinatesAsync(double RightAscension, double Declination) => throw new NotImplemented(nameof(SlewToCoordinatesAsync));
    public void SlewToTarget() => throw new NotImplemented(nameof(SlewToTarget));
    public void SlewToTargetAsync() => throw new NotImplemented(nameof(SlewToTargetAsync));
    public void SyncToAltAz(double Azimuth, double Altitude) => throw new NotImplemented(nameof(SyncToAltAz));
    public void SyncToCoordinates(double RightAscension, double Declination) => throw new NotImplemented(nameof(SyncToCoordinates));
    public void SyncToTarget() => throw new NotImplemented(nameof(SyncToTarget));
}

