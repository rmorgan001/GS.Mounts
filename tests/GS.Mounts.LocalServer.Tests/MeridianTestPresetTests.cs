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
using System.Text.Json;
using System.Text.RegularExpressions;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Astronomy;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Pointing;
using GS.Mounts.Drivers.Simulator;
using GS.Mounts.LocalServer.Hosting;
using GS.Mounts.LocalServer.Sessions;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.Pages;
using GS.Mounts.WebUI.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

#pragma warning disable BL0006 // The test renderer is a renderer.

namespace GS.Mounts.LocalServer.Tests;

/// <summary>
/// The Simulator's meridian test: it puts a simulated German mount at a test park, tracking, and fills the GoTo dialog.
/// On any other mount it is not offered and does nothing.
/// </summary>
public sealed class MeridianTestPresetTests : IDisposable
{
    private readonly SessionHarness _h = new(new KeptParkFactory(new SimulatorDriverFactory()));
    private readonly CultureInfo _culture = CultureInfo.CurrentCulture;
    private readonly SlotManager _slots;

    // The right ascension of J2000 is a tenth of an hour behind here, so that a mix-up of the two shows.
    private sealed class ATenthBehind : ICelestialTransform
    {
        public const double Hours = 0.1;

        public EquatorialCoordinates J2000ToTopocentric(
            EquatorialCoordinates j2000, ObservingSite site, DateTime utc, bool refraction = false) =>
            j2000 with { RightAscensionHours = Angles.Normalize24(j2000.RightAscensionHours + Hours) };

        public EquatorialCoordinates TopocentricToJ2000(
            EquatorialCoordinates topocentric, ObservingSite site, DateTime utc, bool refraction = false) =>
            topocentric with { RightAscensionHours = Angles.Normalize24(topocentric.RightAscensionHours - Hours) };
    }

    public MeridianTestPresetTests()
    {
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
        _slots = new SlotManager(_h.Services with { Celestial = new ATenthBehind() });
    }

    public void Dispose()
    {
        CultureInfo.CurrentCulture = _culture;
        _slots.Dispose();
        _h.Dispose();
    }

    private PointingLayer Layer => _slots[1].Mount.Layer;

    private AxisPosition StandsAt
    {
        get
        {
            var at = _slots[1].Mount.State.ReadFreshPosition();
            return new AxisPosition(at.Axis1Degrees, at.Axis2Degrees);
        }
    }

    private IMountPanel Panel => new SlotDirectory(_slots, _h.Settings, monitor: _h.Monitor).Panel(1);

    private MountDashboardViewModel Connected(Func<SlotSettings, SlotSettings>? change = null)
    {
        _slots[1].Disconnect(MountPanel.Client);
        _h.Configure(1, change);
        var view = new MountDashboardViewModel(Panel);
        view.ConnectCommand.Execute(null);
        view.ErrorMessage.ShouldBeNull();
        return view;
    }

    // All that is saved for the mount but where the worm's count begins, which moves with every ReSync.
    private string Saved() => JsonSerializer.Serialize(_h.Settings.GetSlot(1) with { Pec = new PecSettings() });

    // The lines of the test and of the settings, in the order they were written.
    private (string Method, string Message)[] Lines() =>
        [.. _h.Monitor.Records.Where(r => r.Method is "MeridianTest" or "GotoSideSettings")
            .Select(r => (r.Method, r.Message))];

    // The card as it is drawn, with the developer options on the settings page ticked or not.
    private static async Task<bool> ButtonOf(MountDashboardViewModel view, bool developer = true)
    {
        var choices = Directory.CreateTempSubdirectory("gs-mounts-developer").FullName;
        var support = new SupportTools(null, "", null, false, _ => { }, new SupportChoices(choices))
        {
            ShowDeveloperOptions = developer
        };
        await using var services = new ServiceCollection().AddLogging().AddLocalization()
            .AddSingleton<ISupport>(support).BuildServiceProvider();
        using var page = new TestRenderer(services);
        await page.Show(builder =>
        {
            builder.OpenComponent<ActionsCard>(0);
            builder.AddComponentParameter(1, nameof(ActionsCard.View), view);
            builder.AddComponentParameter(2, nameof(ActionsCard.Slot), 1);
            builder.AddComponentParameter(3, nameof(ActionsCard.Can), view.State.Capabilities);
            builder.CloseComponent();
        });
        var elements = (await page.Read()).Elements;
        page.Failures.ShouldBeEmpty();
        elements.ShouldContain(element => element.Is("re-sync"));
        Directory.Delete(choices, true);
        return elements.Any(element => element.Is("meridian-test"));
    }

    // A testing aid, not something for every user of the Simulator.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_button_shows_only_with_the_developer_options_on(bool developer) =>
        (await ButtonOf(Connected(), developer)).ShouldBe(developer);

    [Fact]
    public async Task The_button_is_offered_on_a_Simulator_slot_and_on_no_other()
    {
        (await ButtonOf(Connected())).ShouldBeTrue();

        Func<SlotSettings, SlotSettings>[] others =
        [
            // Another driver, whatever the mount is called.
            s => s with { DriverId = "Kept", DisplayName = "Simulator" },
            s => s with { DriverSettings = new() { ["mountType"] = nameof(AlignmentMode.Polar) } },
            s => s with { DriverSettings = new() { ["mountType"] = nameof(AlignmentMode.AltAz) } }
        ];
        foreach (var other in others)
        {
            var view = Connected(other);
            var (stood, written) = (StandsAt, Lines().Length);

            (await ButtonOf(view)).ShouldBeFalse();
            // Nor does it do anything for a page that asks all the same.
            Panel.MeridianTest(true, 10).ShouldBeNull();

            Layer.ReSyncCount.ShouldBe(0);
            Layer.Tracking.ShouldBeFalse();
            StandsAt.ShouldBe(stood);
            Lines().Length.ShouldBe(written);
        }
    }

    [Theory]
    [InlineData(true, 10)]
    [InlineData(false, 10)]
    [InlineData(true, 2)]
    public void It_puts_the_mount_at_the_park_and_fills_the_GoTo_dialog(bool parkWest, int minutesEast)
    {
        foreach (var latitude in new[] { 51.5, -48 })
        {
            var view = Connected(s => s with
            {
                Site = new ObservingSite(latitude, 0, 0), EquatorialSystem = EquatorialSystem.J2000
            });
            var saved = Saved();
            var hemisphere = Math.Sign(latitude);
            var park = new AxisGeometry(Layer.Options.Geometry)
                .PrimaryFromHourAngle((parkWest ? -1 : 1) * (12 - 23.0 / 60), hemisphere * 50);
            view.OpenMeridianTest();
            (view.MeridianTestWest, view.MeridianTestMinutes) = (parkWest, minutesEast);

            var before = Layer.SiderealTimeHours;
            view.ConfirmMeridianTest();
            var after = Layer.SiderealTimeHours;

            view.ErrorMessage.ShouldBeNull();
            // It tracks from there, so the hour axis has gone on, by no more than the sky has turned meanwhile. South
            // of the equator it turns the other way.
            var stands = StandsAt;
            var turned = 15 * Angles.Normalize12(Layer.SiderealTimeHours - before);
            (hemisphere * (stands.Axis1Degrees - park.Axis1Degrees)).ShouldBeInRange(-0.01, turned + 0.01);
            stands.Axis2Degrees.ShouldBe(park.Axis2Degrees, 0.01);
            Layer.SideOfPier.ShouldBe(parkWest ? PierSide.West : PierSide.East);
            Layer.Tracking.ShouldBeTrue();
            // Nothing slews until the user says so, and nothing is saved.
            Layer.Slewing.ShouldBeFalse();
            Saved().ShouldBe(saved);

            (view.MeridianTestOpen, view.GoToOpen).ShouldBe((false, true));
            // In the client's coordinates, and in this computer's own way of writing numbers.
            var rightAscension = double.Parse(view.TargetRightAscension, CultureInfo.CurrentCulture);
            var east = Angles.Normalize12(
                rightAscension + ATenthBehind.Hours - minutesEast / 60.0 - before);
            east.ShouldBeInRange(-1e-5, Angles.Normalize12(after - before) + 1e-5);
            double.Parse(view.TargetDeclination, CultureInfo.CurrentCulture).ShouldBe(hemisphere * 20, 1e-6);

            // The dialog tells of it as of any target: by the default setting it keeps the side it starts on.
            var preview = view.PreviewGoTo(view.TargetRightAscension, view.TargetDeclination).ShouldNotBeNull();
            preview.Problem.ShouldBeNull();
            preview.Side.ShouldBe(parkWest ? PierSide.West : PierSide.East);
            preview.CounterweightUp.ShouldBe(!parkWest);
        }
    }

    [Fact]
    public void It_marks_the_log_with_the_settings_and_the_test()
    {
        var view = Connected(s => s with
        {
            Limits = s.Limits! with { GotoSideNearMeridian = GotoSide.Shortest },
            Park = s.Park with { Positions = [new ParkPosition("Roof", new AxisPosition(70, 60))], Name = "Roof" }
        });
        SessionHarness.Until(() => Lines().Length == 1, "the settings line of the connection");

        var before = Layer.SiderealTimeHours;
        view.OpenMeridianTest();
        view.ConfirmMeridianTest();
        var after = Layer.SiderealTimeHours;

        view.ErrorMessage.ShouldBeNull();
        SessionHarness.Until(() => Lines().Length >= 3, "the lines of the test");
        var lines = Lines();
        lines.Select(line => line.Method).ShouldBe(["GotoSideSettings", "GotoSideSettings", "MeridianTest"]);
        lines[1].Message.ShouldBe(lines[0].Message);
        lines[1].Message.ShouldContain("Option|Shortest|");
        lines[1].Message.ShouldContain("|Park|Roof|");
        // In the mount's own coordinates, as the line of the GoTo that follows has them.
        var marker = Regex.Match(
            lines[2].Message, @"^Park\|West\|MinutesEast\|10\|RA\|(\d+\.\d{4})\|Dec\|20\.0000$");
        marker.Success.ShouldBeTrue(lines[2].Message);
        var hours = double.Parse(marker.Groups[1].Value, CultureInfo.InvariantCulture);
        Angles.Normalize12(hours - 10.0 / 60 - before)
            .ShouldBeInRange(-1e-4, Angles.Normalize12(after - before) + 1e-4);
    }

    [Fact]
    public void It_is_refused_while_the_mount_is_parked_or_moving_with_the_layers_own_message()
    {
        var view = Connected();
        SessionHarness.Until(() => Lines().Length == 1, "the settings line of the connection");

        void Refused(Action asked)
        {
            var message = Should.Throw<Exception>(asked).Message;
            view.OpenMeridianTest();
            view.ConfirmMeridianTest();
            view.ErrorMessage.ShouldBe(message);
            // It asks again, and the GoTo dialog has not been opened or filled.
            (view.MeridianTestOpen, view.GoToOpen).ShouldBe((true, false));
            view.TargetRightAscension.ShouldBe("");
            Layer.ReSyncCount.ShouldBe(0);
            Layer.Tracking.ShouldBeFalse();
        }

        view.ParkCommand.Execute(null);
        SessionHarness.Until(() => Layer.AtPark, "the mount to park");
        Refused(() => Layer.ReSyncToPark(null));
        Layer.AtPark.ShouldBeTrue();

        Layer.Unpark();
        Layer.Tracking = false;
        // Too slow to get to any limit while the test runs.
        Layer.MoveAxis(Axis.Axis1, 0.01);
        Refused(() => Layer.ReSyncToPark(null));
        Layer.Slewing.ShouldBeTrue();

        // Had either left a line, it would stand before those of the one that is let through.
        Layer.AbortSlew();
        view.ConfirmMeridianTest();
        view.ErrorMessage.ShouldBeNull();
        SessionHarness.Until(() => Lines().Any(line => line.Method == "MeridianTest"), "the test's line");
        Lines().Select(line => line.Method).ShouldBe(["GotoSideSettings", "GotoSideSettings", "MeridianTest"]);

        // This far south the east park is below the horizon, and the limit there would stop the tracking.
        view = Connected(s => s with
        {
            Site = new ObservingSite(28.6, 0, 0), Limits = s.Limits! with { MinimumAltitudeDegrees = 0 }
        });
        view.MeridianTestWest = false;
        Refused(() => Layer.SetUpMeridianTest(false, 10, null));
        // The way out that it tells of.
        view.ErrorMessage.ShouldNotBeNull().ShouldContain("start at the west one");
        view.MeridianTestWest = true;
        view.ConfirmMeridianTest();
        view.ErrorMessage.ShouldBeNull();
        view.GoToOpen.ShouldBeTrue();
        Layer.ReSyncCount.ShouldBe(1);
    }
}
