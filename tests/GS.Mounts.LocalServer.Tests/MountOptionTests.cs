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
using System.Net;
using System.Text.RegularExpressions;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Sites;
using GS.Mounts.Core.Astronomy;
using GS.Mounts.Core.Domain;
using GS.Mounts.LocalServer.Com;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>Refraction, the base tracking rates, the site's temperature and the sync limit switch.</summary>
public sealed class MountOptionTests : IDisposable
{
    private readonly SessionHarness _h = new();

    public void Dispose() => _h.Dispose();

    private SlotSetupViewModel Setup() =>
        new(new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers), 1, _h.Sites);

    private static string Number(double value) => value.ToString(CultureInfo.CurrentCulture);

    // ---- Refraction ------------------------------------------------------------------------------------

    [Fact]
    public void Refraction_is_on_unless_turned_off_as_in_GSServer()
    {
        new SlotSettings { Slot = 1 }.Refraction.ShouldBeTrue();

        var view = Setup();
        view.Refraction.ShouldBeTrue();
        view.Refraction = false;
        view.Save().ShouldBeTrue(view.ErrorMessage);

        _h.Settings.GetSlot(1).Refraction.ShouldBeFalse();
    }

    [Fact]
    public void A_connected_mount_takes_up_a_change_of_refraction()
    {
        _h.Configure(1);
        _h.Slots[1].Connect(1);
        _h.Slots[1].Mount.Options.Refraction.ShouldBeTrue();

        _h.Configure(1, s => s with { Refraction = false });

        SessionHarness.Until(() => !_h.Slots[1].Mount.Layer.Options.Refraction, "refraction to go off");
    }

    // ---- Base tracking rates ---------------------------------------------------------------------------

    [Fact]
    public void The_rates_start_as_GSServers()
    {
        var rates = new SlotSettings { Slot = 1 }.BaseRates;

        (rates.Sidereal, rates.Solar, rates.Lunar, rates.King)
            .ShouldBe((15.0410671787, 15.0, 14.685, 15.0369));
    }

    [Theory]
    [InlineData(9.9)]
    [InlineData(20.1)]
    [InlineData(double.NaN)]
    public void A_rate_far_from_the_sky_is_refused(double bad) =>
        Should.Throw<SettingsException>(() => _h.Configure(1, s => s with { BaseRates = new(Lunar: bad) }))
            .Message.ShouldBe("Tracking rates must be 10 to 20 arc seconds a second");

    [Fact]
    public void Setup_shows_the_four_rates_saves_them_and_can_reset_them()
    {
        var view = Setup();
        view.SiderealRate.ShouldBe(Number(15.0410671787));
        view.LunarRate = Number(14.5);
        view.KingRate = Number(15.1);

        view.Save().ShouldBeTrue(view.ErrorMessage);
        _h.Settings.GetSlot(1).BaseRates.ShouldBe(new BaseTrackingRates(Lunar: 14.5, King: 15.1));

        view.ResetRates();
        view.LunarRate.ShouldBe(Number(14.685));
        view.Save().ShouldBeTrue();
        _h.Settings.GetSlot(1).BaseRates.ShouldBe(new BaseTrackingRates());
    }

    [Fact]
    public void A_connected_mount_tracks_at_a_changed_rate()
    {
        _h.Configure(1);
        _h.Slots[1].Connect(1);
        _h.Slots[1].Command(layer => layer.Tracking = true);
        var layer = _h.Slots[1].Mount.Layer;
        var before = Math.Abs(layer.DesiredRate(Axis.Axis1));

        _h.Configure(1, s => s with { BaseRates = new(Sidereal: 16) });

        before.ShouldBe(15.0410671787 / 3600, 1e-9);
        SessionHarness.Until(() => Math.Abs(Math.Abs(layer.DesiredRate(Axis.Axis1)) - 16.0 / 3600) < 1e-9,
            "the new rate");
    }

    // ---- Temperature -----------------------------------------------------------------------------------

    [Fact]
    public void A_site_is_at_20_degrees_until_told_otherwise()
    {
        new CustomSite().TemperatureC.ShouldBe(20);
        var view = Setup();
        view.Fahrenheit.ShouldBeFalse();
    }

    [Fact]
    public void The_temperature_shows_and_is_typed_in_either_unit_and_kept_in_Celsius()
    {
        _h.Configure(1);
        var view = Setup();
        view.Temperature.ShouldBe("20");

        view.Fahrenheit = true;
        view.Temperature.ShouldBe("68");
        view.Temperature = "50";
        view.Save().ShouldBeTrue(view.ErrorMessage);

        _h.Settings.GetSlot(1).Site!.Custom!.TemperatureC.ShouldBe(10, 1e-9);
        view.Temperature.ShouldBe("50");
        view.Fahrenheit = false;
        view.Temperature.ShouldBe("10");
    }

    // Looking at the other unit is not an edit.
    [Fact]
    public void Changing_the_unit_alone_changes_nothing_saved()
    {
        _h.Configure(1, s => s with { Site = SlotSite.Of(s.Site!.Custom! with { TemperatureC = 12.3 }) });
        var view = Setup();

        view.Fahrenheit = true;
        view.Fahrenheit = false;
        view.Save().ShouldBeTrue(view.ErrorMessage);

        _h.Settings.GetSlot(1).Site!.Custom!.TemperatureC.ShouldBe(12.3);
    }

    [Theory]
    [InlineData("-51")]
    [InlineData("61")]
    [InlineData("warm")]
    public void An_impossible_temperature_is_refused(string typed)
    {
        _h.Configure(1);
        var view = Setup();
        view.Temperature = typed;

        view.Save().ShouldBeFalse();

        view.ErrorMessage.ShouldNotBeNull().ShouldContain("emperature");
    }

    [Fact]
    public void A_saved_site_keeps_its_temperature_and_a_linked_mount_has_it()
    {
        var id = _h.Sites.Create(new SiteInput("Cold", 48, 11, 500, -5)).Id;
        _h.Configure(1, s => s with { Site = SlotSite.LinkedTo(id) });
        _h.Slots[1].Connect(1);

        _h.Slots[1].Mount.Options.Site.TemperatureC.ShouldBe(-5);

        var sites = new SitesViewModel(_h.Sites);
        sites.Edit(id);
        sites.Temperature.ShouldBe("-5");
        sites.Fahrenheit = true;
        sites.Temperature.ShouldBe("23");
        sites.Temperature = "32";
        sites.Save().ShouldBeTrue();
        _h.Sites.Get(id)!.TemperatureC.ShouldBe(0, 1e-9);
    }

    // A client writing the latitude must not lose the temperature.
    [Fact]
    public void An_ASCOM_change_of_place_keeps_the_temperature()
    {
        _h.Configure(1, s => s with { Site = SlotSite.Of(s.Site!.Custom! with { TemperatureC = 3 }) });
        using var lifetime = new GS.Mounts.LocalServer.Hosting.ServerLifetime(
            _h.Clock, false, () => false, () => null, () => { });
        var telescope = new Telescope1(new ComContext(lifetime, _h.Slots, _h.Monitor, _h.Settings, _h.Clock)
        {
            Sites = _h.Sites
        })
        { Connected = true };

        telescope.SiteLatitude = 10;

        _h.Settings.GetSlot(1).Site!.Custom!.TemperatureC.ShouldBe(3);
    }

    // ---- The sync limit --------------------------------------------------------------------------------

    [Fact]
    public void The_sync_limit_can_be_switched_off_and_on_again_with_its_figure()
    {
        var view = Setup();
        view.SyncLimitOn.ShouldBeTrue();
        view.SyncLimit = "45";

        view.SyncLimitOn = false;
        view.Save().ShouldBeTrue(view.ErrorMessage);
        _h.Settings.GetSlot(1).SyncLimitDegrees.ShouldBeNull();

        view.SyncLimitOn = true;
        view.SyncLimit.ShouldBe("30"); // the usual figure, once the old one has been saved away
        view.SyncLimit = "45";
        view.SyncLimitOn = false;
        view.SyncLimitOn = true;
        view.SyncLimit.ShouldBe("45");
    }

    // ---- The page --------------------------------------------------------------------------------------

    [Fact]
    public async Task The_setup_page_has_them()
    {
        _h.Configure(1);
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(
            port, new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock),
            setup: new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers), sites: _h.Sites);
        using var client = new HttpClient { BaseAddress = host.Address };

        var page = WebUtility.HtmlDecode(await client.GetStringAsync("/mount/1/setup"));

        foreach (var words in new[] { "Refraction", "Temperature", "Tracking rates (″/s)", "Reset", "Sync limit on" })
            page.ShouldContain(words);
        // Each rate by its box: a name alone may be part of another word, as "King" is of "Tracking".
        foreach (var rate in new[] { "Sidereal", "Solar", "Lunar", "King" })
            Regex.IsMatch(page, $"<label>{rate} <input ").ShouldBeTrue(rate);
        Regex.IsMatch(page, "<select[^>]*class=\"temperature-unit\"").ShouldBeTrue();
    }
}
