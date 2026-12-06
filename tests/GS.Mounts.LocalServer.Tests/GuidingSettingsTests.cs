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
using System.Net;
using System.Text.RegularExpressions;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Core.Domain;
using GS.Mounts.Infrastructure.Pointing;
using GS.Mounts.LocalServer.Sessions;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>
/// GSServer's least pulse, goto precision and right ascension tracking offset, kept for each mount.
/// </summary>
public sealed class GuidingSettingsTests : IDisposable
{
    private readonly SessionHarness _h = new();

    public void Dispose() => _h.Dispose();

    private SlotSetupViewModel Setup() => new(new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers), 1);

    [Fact]
    public void The_usual_figures_are_GSServer_s()
    {
        var slot = new SlotSettings { Slot = 1 };

        (slot.MinPulseRaMs, slot.MinPulseDecMs, slot.GotoPrecisionDegrees, slot.RaTrackingOffset)
            .ShouldBe((20, 20, 0.001, 0));
    }

    [Fact]
    public void The_pointing_options_take_them()
    {
        var options = PointingOptionsFactory.From(
            SessionHarness.Simulated(1) with
            {
                MinPulseRaMs = 30, MinPulseDecMs = 40, GotoPrecisionDegrees = 0.01, RaTrackingOffset = 250
            },
            AlignmentMode.GermanPolar, new MountCapabilities());

        (options.MinPulseRaMilliseconds, options.MinPulseDecMilliseconds, options.Slew.PrecisionDegrees, options.RaTrackingOffset)
            .ShouldBe((30, 40, 0.01, 250));
    }

    [Theory]
    [InlineData("minPulseRaMs", -1, false)]
    [InlineData("minPulseRaMs", 0, true)]
    [InlineData("minPulseRaMs", 1000, true)]
    [InlineData("minPulseRaMs", 1001, false)]
    [InlineData("minPulseDecMs", 1001, false)]
    [InlineData("raTrackingOffset", -1, false)]
    [InlineData("raTrackingOffset", 10000, true)]
    [InlineData("raTrackingOffset", 10001, false)]
    public void The_whole_numbers_have_their_ranges(string field, int value, bool allowed)
    {
        var slot = field switch
        {
            "minPulseRaMs" => new SlotSettings { Slot = 1, MinPulseRaMs = value },
            "minPulseDecMs" => new SlotSettings { Slot = 1, MinPulseDecMs = value },
            _ => new SlotSettings { Slot = 1, RaTrackingOffset = value }
        };

        SettingsValidator.Check(slot).Any(p => p.Path == field).ShouldBe(!allowed);
    }

    [Theory]
    [InlineData(0.00009, false)]
    [InlineData(0.0001, true)]
    [InlineData(1, true)]
    [InlineData(1.1, false)]
    public void The_goto_precision_is_a_ten_thousandth_to_a_degree(double degrees, bool allowed)
    {
        SettingsValidator.Check(new SlotSettings { Slot = 1, GotoPrecisionDegrees = degrees })
            .Any(p => p.Path == "gotoPrecisionDegrees").ShouldBe(!allowed);
    }

    [Fact]
    public void The_setup_page_keeps_them()
    {
        var view = Setup();
        (view.MinPulseRa, view.MinPulseDec, view.GotoPrecision, view.RaTrackingOffset).ShouldBe(("20", "20", "0.001", "0"));

        (view.MinPulseRa, view.MinPulseDec, view.GotoPrecision, view.RaTrackingOffset) = ("30", "40", "0.01", "250");
        view.Save().ShouldBeTrue(view.ErrorMessage);

        var saved = _h.Settings.GetSlot(1);
        (saved.MinPulseRaMs, saved.MinPulseDecMs, saved.GotoPrecisionDegrees, saved.RaTrackingOffset)
            .ShouldBe((30, 40, 0.01, 250));
    }

    [Theory]
    [InlineData("MinPulseRa", "Least right ascension pulse")]
    [InlineData("MinPulseDec", "Least declination pulse")]
    [InlineData("GotoPrecision", "Go to precision")]
    [InlineData("RaTrackingOffset", "Right ascension tracking offset")]
    public void A_word_is_refused_naming_the_box(string box, string name)
    {
        var view = Setup();
        typeof(SlotSetupViewModel).GetProperty(box)!.SetValue(view, "soon");

        view.Save().ShouldBeFalse();
        view.ErrorMessage.ShouldNotBeNull().ShouldContain(name);
    }

    [Fact]
    public async Task The_rates_card_has_the_boxes()
    {
        _h.Configure(1);
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(
            port, new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock),
            setup: new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers));
        using var client = new HttpClient { BaseAddress = host.Address };

        var page = WebUtility.HtmlDecode(await client.GetStringAsync("/mount/1/setup"));

        var card = Regex.Match(page, "<section id=\"rates\"[^>]*>(.*?)</section>", RegexOptions.Singleline).Value;
        foreach (var name in new[] { "minPulseRa", "minPulseDec", "gotoPrecision", "raTrackingOffset" })
            card.ShouldContain($"name=\"{name}\"");
    }
}