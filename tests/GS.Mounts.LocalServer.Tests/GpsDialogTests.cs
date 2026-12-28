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
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Domain;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using Shouldly;
using SitesPage = GS.Mounts.WebUI.Pages.Sites;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The observing site's GPS dialog.</summary>
public sealed class GpsDialogTests : IDisposable
{
    private readonly SessionHarness _h = new();

    public void Dispose() => _h.Dispose();

    private sealed class Receiver : IGpsReader
    {
        public GpsRequest? Asked { get; private set; }
        public TaskCompletionSource<GpsFix> Answer { get; } = new();
        public CancellationToken Token { get; private set; }

        public IReadOnlyList<string> Ports() => ["COM3", "COM7"];

        public Task<GpsFix> ReadAsync(GpsRequest request, CancellationToken cancellationToken)
        {
            Asked = request;
            Token = cancellationToken;
            return Answer.Task.WaitAsync(cancellationToken);
        }
    }

    private readonly Receiver _receiver = new();

    private static GpsFix Fix(double? elevation = 227) => new(
        "$GPGGA", 29.57074, -98.27017, elevation, new DateTime(2026, 11, 28, 1, 5, 37, DateTimeKind.Utc),
        new DateTime(2026, 11, 28, 1, 5, 40, DateTimeKind.Utc));

    private SlotSetupViewModel Setup() => new(new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers), 1, _h.Sites);

    private static string Number(double value) => value.ToString(CultureInfo.CurrentCulture);

    [Fact]
    public void It_offers_the_ports_and_starts_as_GSServer_does()
    {
        var gps = new GpsViewModel(_receiver);

        gps.Open();

        gps.IsOpen.ShouldBeTrue();
        gps.Ports.ShouldBe(["COM3", "COM7"]);
        (gps.Port, gps.Baud, gps.Gga, gps.Rmc, gps.TimeoutSeconds).ShouldBe(("COM3", 4800, true, true, 20));
        gps.Fix.ShouldBeNull();
    }

    [Fact]
    public async Task Retrieving_asks_with_the_choices_and_shows_the_fix()
    {
        var gps = new GpsViewModel(_receiver);
        gps.Open();
        (gps.Port, gps.Baud, gps.Rmc, gps.TimeoutSeconds) = ("COM7", 9600, false, 5);

        var reading = gps.RetrieveAsync();
        gps.Busy.ShouldBeTrue();
        _receiver.Answer.SetResult(Fix());
        await reading;

        _receiver.Asked.ShouldBe(new GpsRequest("COM7", 9600, 5, true, false));
        gps.Busy.ShouldBeFalse();
        gps.Fix.ShouldBe(Fix());
        gps.ErrorMessage.ShouldBeNull();
    }

    [Fact]
    public async Task A_failure_says_why_and_leaves_no_fix()
    {
        var gps = new GpsViewModel(_receiver);
        gps.Open();
        var reading = gps.RetrieveAsync();

        _receiver.Answer.SetException(new TimeoutException("No position within 10 seconds"));
        await reading;

        gps.ErrorMessage.ShouldNotBeNull().ShouldContain("No position");
        gps.Fix.ShouldBeNull();
        gps.Busy.ShouldBeFalse();
    }

    [Fact]
    public async Task Closing_while_reading_gives_up_quietly()
    {
        var gps = new GpsViewModel(_receiver);
        gps.Open();
        var reading = gps.RetrieveAsync();

        gps.Close();
        await reading;

        _receiver.Token.IsCancellationRequested.ShouldBeTrue();
        gps.IsOpen.ShouldBeFalse();
        gps.ErrorMessage.ShouldBeNull();
    }

    [Fact]
    public async Task Nothing_is_asked_without_a_port_or_a_sentence()
    {
        var gps = new GpsViewModel(_receiver);
        gps.Open();
        (gps.Gga, gps.Rmc) = (false, false);

        await gps.RetrieveAsync();

        _receiver.Asked.ShouldBeNull();
        gps.ErrorMessage.ShouldNotBeNullOrEmpty();
    }

    // ---- Taking the place ------------------------------------------------------------------------------

    [Fact]
    public void Accepting_puts_the_place_in_the_slots_own_site_to_be_saved()
    {
        var id = _h.Sites.Create(new SiteInput("Garden", 48, 11, 500, 3)).Id;
        _h.Configure(1, s => s with { Site = SlotSite.LinkedTo(id) });
        var view = Setup();

        view.UsePlace(Fix());

        view.SiteChoice.ShouldBe("");
        view.Latitude.ShouldBe(Number(29.57074));
        view.Longitude.ShouldBe(Number(-98.27017));
        view.Elevation.ShouldBe(Number(227));
        view.Temperature.ShouldBe("3"); // the receiver says nothing of the air
        _h.Settings.GetSlot(1).Site.ShouldBe(SlotSite.LinkedTo(id)); // not until saved
        view.Save().ShouldBeTrue(view.ErrorMessage);
        _h.Settings.GetSlot(1).Site!.Custom!.LatitudeDeg.ShouldBe(29.57074);
        _h.Sites.Get(id)!.LatitudeDeg.ShouldBe(48); // the saved site is untouched
    }

    [Fact]
    public void A_fix_without_height_leaves_the_elevation()
    {
        _h.Configure(1, s => s with { Site = new ObservingSite(1, 2, 345) });
        var view = Setup();

        view.UsePlace(Fix(elevation: null));

        view.Elevation.ShouldBe(Number(345));
    }

    // ---- The page --------------------------------------------------------------------------------------

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_mount_setup_page_has_no_GPS_button_the_sites_page_has_it(bool reader)
    {
        _h.Configure(1);
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(
            port, new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock),
            setup: new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers), gps: reader ? _receiver : null);
        using var client = new HttpClient { BaseAddress = host.Address };

        var page = WebUtility.HtmlDecode(await client.GetStringAsync("/mount/1/setup"));

        // The GPS is a lookup on the sites page, not on the mount's card.
        Regex.IsMatch(page, "<button[^>]*>GPS</button>").ShouldBeFalse();
        page.ShouldNotContain("gps-dialog");
        // There it is offered beside a site being typed in, when there is a receiver to ask.
        (await ButtonsForANewSite(reader)).Contains("GPS").ShouldBe(reader);
    }

    // The sites page as it stands once "Add site" is pressed: what its buttons say.
    private async Task<string[]> ButtonsForANewSite(bool reader)
    {
        var services = new ServiceCollection().AddLogging().AddLocalization()
            .AddSingleton<IJSRuntime>(new NoBrowser()).AddSingleton<ISiteManager>(_h.Sites);
        if (reader) services.AddSingleton<IGpsReader>(_receiver);
        using var renderer = new TestRenderer(services.BuildServiceProvider());
        await renderer.Show(builder =>
        {
            builder.OpenComponent<SitesPage>(0);
            builder.CloseComponent();
        });
        var (_, shown, _) = await renderer.Read();
        await renderer.Fire(shown.Single(e => e.Name == "button" && e.Inner.Trim() == "Add site"));
        var (_, form, _) = await renderer.Read();
        renderer.Failures.ShouldBeEmpty();
        return [.. form.Where(e => e.Name == "button").Select(e => e.Inner.Trim())];
    }

    private sealed class NoBrowser : IJSRuntime
    {
        public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args) => default;

        public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken token, object?[]? args) => default;
    }
}
