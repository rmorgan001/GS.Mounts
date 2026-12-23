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
using System.Text.Json;
using ASCOM.DeviceInterface;
using GS.Mounts.Core.Domain;
using GS.Mounts.Drivers.Simulator;
using GS.Mounts.Infrastructure.PointingModel;
using GS.Mounts.LocalServer.Com;
using GS.Mounts.LocalServer.Hosting;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>
/// The polar figures are told of the pole the mount's axis points at, the north one or the south (docs/specs/pointing-model.md, section 2):
/// east of it and above it are positive in either hemisphere, so the way to turn the adjusters is right in both.
/// </summary>
public sealed class PointingPoleDirectionTests : IDisposable
{
    private const double Deg = Math.PI / 180;

    private readonly SessionHarness _h = new();
    private readonly ServerLifetime _lifetime;
    private readonly ComContext _context;

    public PointingPoleDirectionTests()
    {
        _lifetime = new ServerLifetime(_h.Clock, false, () => false, () => null, () => { });
        _context = new ComContext(_lifetime, _h.Slots, _h.Monitor, _h.Settings, _h.Clock);
    }

    public void Dispose()
    {
        _lifetime.Dispose();
        _h.Dispose();
    }

    // Where the end of the mount's axis nearer the raised pole stands in the sky, by ordinary spherical astronomy: azimuth from north
    // through east, and altitude, degrees. Nothing of the model is used.
    private static (double Azimuth, double Altitude) AxisEnd(SimulatedPointingErrors errors, double latitude)
    {
        var (h, dec) = SimulatedPointing.TrueSky(errors, latitude * Deg, 0, Math.CopySign(90, latitude) * Deg);
        var phi = latitude * Deg;
        var altitude = Math.Asin(Math.Sin(phi) * Math.Sin(dec) + Math.Cos(phi) * Math.Cos(dec) * Math.Cos(h));
        var azimuth = Math.Atan2(-Math.Cos(dec) * Math.Sin(h), Math.Sin(dec) * Math.Cos(phi) - Math.Cos(dec) * Math.Cos(h) * Math.Sin(phi));
        return (azimuth / Deg, altitude / Deg);
    }

    [Theory]
    [InlineData(51.5)]
    [InlineData(-33.9)]
    public async Task A_pole_that_is_east_and_high_is_said_to_be_so_in_either_hemisphere(double latitude)
    {
        var south = latitude < 0;
        // A mount whose axis stands 10' east of the raised pole and 7' above it. The simulator states its errors of the north pole's end
        // of the axis, so in the south both are the other way about.
        var errors = new SimulatedPointingErrors
        {
            PolarAzimuthArcseconds = south ? -600 : 600,
            PolarElevationArcseconds = south ? -420 : 420,
        };
        var (azimuth, altitude) = AxisEnd(errors, latitude);
        var eastOfPole = south ? 180 - (azimuth + 360) % 360 : azimuth;
        (eastOfPole * Math.Cos(altitude * Deg) * 3600).ShouldBe(600, 5, "the mount really is east of the pole");
        ((altitude - Math.Abs(latitude)) * 3600).ShouldBe(420, 5, "and really is high");

        _h.Settings.UpdateServer(_h.Settings.Server with { PointingModel = true });
        _h.Configure(1, s => s with { Site = new ObservingSite(latitude, 0, 0) });
        ITelescopeV4 telescope = new Telescope1(_context);
        telescope.Connected = true;
        telescope.Tracking = true;
        var service = _h.Slots[1].Mount.PointingModel!;

        // West of the meridian throughout, one side of the pier. What each sync adds to the reported position stays in the counters, so
        // the mount's own reading is what it reports less the last sync's addition.
        var (addedHours, addedDeclination) = (0.0, 0.0);
        foreach (var (hour, dec) in new[] { (0.7, 15.0), (1.6, 30.0), (2.5, 55.0), (3.4, 40.0), (4.3, 20.0), (4.6, 5.0) })
        {
            telescope.SlewToCoordinates((telescope.SiderealTime - hour + 24) % 24, south ? -dec : dec);
            var rawRa = telescope.RightAscension - addedHours;
            var rawDec = telescope.Declination - addedDeclination;
            var sidereal = telescope.SiderealTime;
            var (skyHour, skyDec) = SimulatedPointing.TrueSky(errors, latitude * Deg, (sidereal - rawRa) * 15 * Deg, rawDec * Deg);
            var ra = (sidereal - skyHour / Deg / 15 + 48) % 24;
            (addedHours, addedDeclination) = (ra - rawRa, skyDec / Deg - rawDec);
            telescope.SyncToCoordinates(ra, skyDec / Deg);
        }

        await service.Drain().WaitAsync(TimeSpan.FromSeconds(10));
        var panel = new MountPanel(_h.Slots[1], _h.Settings, new PulseHistory());
        var state = panel.ReadPointingModel();

        const double East = 600, High = 420, Within = 60;
        state.Terms[4].ValueArcsec.ShouldBe(East, Within);
        state.Terms[5].ValueArcsec.ShouldBe(High, Within);
        PointingCardView.Turn(state).ShouldBe(("PmTurnWest", "PmTurnDown"));
        // The same everywhere the figures go: the 3D view, the history's table and graph, and the list of models.
        panel.ReadPolarError().ShouldNotBeNull().EastArcsec.ShouldBe(East, Within);
        panel.ReadPolarError().ShouldNotBeNull().HighArcsec.ShouldBe(High, Within);
        state.Frames.Single(f => f.Current).Terms[4].ValueArcsec.ShouldBe(East, Within);
        state.History[^1].Values[4].ShouldBe(East, Within);
        state.History[^1].Values[5].ShouldBe(High, Within);
        state.Models.Single().Latest.ShouldNotBeNull().Terms[5].ValueArcsec.ShouldBe(High, Within);
        // Six syncs are a fit with one prediction checked: not yet enough to score.
        state.Score.ShouldNotBeNull().Reason.ShouldBe("Unchecked");
        // And what an ASCOM application is told.
        var told = JsonDocument.Parse(telescope.Action("gs.pointingmodel", "")).RootElement.GetProperty("terms");
        told[4].GetProperty("valueArcsec").GetDouble().ShouldBe(East, Within);
        told[5].GetProperty("valueArcsec").GetDouble().ShouldBe(High, Within);

        // The controller loses power: the position is no longer known to be what the syncs were measured from, and no figure is given.
        _h.Simulator.Controller(1).SlipClutch(1, 0); // makes sure the controller is advanced to now
        _h.Simulator.Controller(1).LosePower();
        SessionHarness.Until(() => service.Result!.Integrity != FrameIntegrity.Valid, "the reference is doubted", 15);
        panel.ReadPolarError().ShouldBeNull();
        PointingCardView.Polar(panel.ReadPointingModel()).ShouldBeNull();
        GC.KeepAlive(telescope);
    }
}
