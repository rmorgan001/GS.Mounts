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
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Resources;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using GS.Mounts.LocalServer.Hosting;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.Localization;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The five languages (spec section 14.3).</summary>
public sealed class LanguageTests : IDisposable
{
    private readonly SessionHarness _h = new();

    public void Dispose() => _h.Dispose();

    private static readonly ResourceManager Resources = new(typeof(Strings));

    private static Dictionary<string, string> Of(CultureInfo culture) =>
        Resources.GetResourceSet(culture, createIfNotExists: true, tryParents: false) is { } set
            ? set.Cast<DictionaryEntry>().ToDictionary(e => (string)e.Key, e => (string)e.Value!)
            : [];

    // The owner's words: "do the translations later". Empty this when they are done.
    private static readonly HashSet<string> AwaitingTranslation =
    [
        "BaseRates", "Refraction", "RefractionNote", "Reset", "SyncLimitOn", "Temperature", "TemperatureUnit",
        "Baud", "GpsDifference", "GpsPcTime", "GpsReading", "GpsRetrieve", "GpsTime", "GpsTimeout",
        "SayAbort", "SayError", "SayHome", "SayKing", "SayLunar", "SayOfMount", "SayParkSet", "SayParked",
        "SayPierEast", "SayPierWest", "SaySidereal", "SaySlewComplete", "SaySlewCoordinates", "SaySlewHome",
        "SaySlewPark", "SaySolar", "SayStop", "SaySynced", "SayTrackingOff", "SayTrackingOn", "SayUnparked",
        "SayVoiceActive", "TestVoice", "Voice", "VoiceAnnouncements", "VoiceNote", "Volume",
        "MoreSettings", "AbortShort", "OpenHandWindow", "Add", "ConfirmDeletePark", "Delete", "Edit", "UseCurrent",
        "ClientsNote", "OnTop", "OnTopNote", "OnTopFailed", "Version", "Live", "Offline", "Slewing",
        "RaUnitsNote", "StateYes", "StateNo", "ConfirmStopAll", "ConfirmStopMount", "StopAllOfMount",
        "ConfirmStopMotion", "MoveRates", "MoveRateNumber", "Actions", "MountSetting", "PulseRates",
        "PulseRateNumber", "RateHeading", "DurationHeading", "IntervalHeading", "PulseTiming", "OneClick",
        "FlipEastWest", "FlipNorthSouth", "SpiralSearch", "SpiralOut", "SpiralIn", "SpiralNew", "SpiralClear",
        "Calculate", "WidthArcsec", "HeightArcsec", "LimitsOn", "SpiralDistance", "Accept", "FovHeader",
        "CameraWidthMm", "CameraHeightMm", "EyepieceStopMm", "FocalLengthMm", "Eyepiece", "Camera", "Close"
    ];

    [Theory]
    [InlineData("de-DE")]
    [InlineData("fr-FR")]
    [InlineData("it-IT")]
    [InlineData("zh-CN")]
    public void Every_text_is_translated_with_its_placeholders(string language)
    {
        var english = Of(CultureInfo.InvariantCulture);

        var translated = Of(CultureInfo.GetCultureInfo(language));

        translated.Keys.Order().ShouldBe(english.Keys.Order());
        foreach (var (key, text) in translated)
        {
            text.ShouldNotBeNullOrWhiteSpace(key);
            static string[] Holes(string s) => [.. Regex.Matches(s, @"\{\d\}").Select(m => m.Value).Order()];
            Holes(text).ShouldBe(Holes(english[key]), key);
        }
        // Not merely copied.
        var due = translated.Where(t => !AwaitingTranslation.Contains(t.Key)).ToArray();
        due.Count(t => t.Value == english[t.Key]).ShouldBeLessThan(due.Length / 5);
    }

    [Fact]
    public async Task Pages_follow_the_chosen_language_from_the_next_load()
    {
        var port = TestPort.Next();
        var language = "de-DE";
        await using var host = await WebUiHost.StartAsync(
            port, new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock),
            language: () => language);
        using var client = new HttpClient { BaseAddress = host.Address };

        var german = WebUtility.HtmlDecode(await client.GetStringAsync("/"));
        language = "fr-FR";
        var french = WebUtility.HtmlDecode(await client.GetStringAsync("/"));

        german.ShouldContain("lang=\"de-DE\"");
        german.ShouldContain(Of(CultureInfo.GetCultureInfo("de-DE"))["Overview"]);
        french.ShouldContain("lang=\"fr-FR\"");
        french.ShouldContain(Of(CultureInfo.GetCultureInfo("fr-FR"))["PollRate"]);
    }

    [Fact]
    public void The_tray_menu_speaks_the_chosen_language()
    {
        var before = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("de-DE");
            var german = Of(CultureInfo.CurrentUICulture);

            TrayText.Exit.ShouldBe(german["TrayExit"]);
            TrayText.Setup(3).ShouldContain("3");
            TrayText.Setup(3).ShouldNotContain("setup");
            TrayText.Clients(1, 2).ShouldBe(string.Format(german["TrayClients"], 1, 2));
        }
        finally
        {
            CultureInfo.CurrentUICulture = before;
        }
    }

    // A number saved as 3.5 must not come back as thirty-five where the comma is the decimal point.
    [Theory]
    [InlineData("de-DE", "3,5")]
    [InlineData("en-US", "3.5")]
    public void Setup_numbers_and_switches_survive_in_any_language(string language, string shown)
    {
        var before = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(language);
            _h.Configure(1, s => s with
            {
                DriverSettings = new JsonObject
                {
                    ["maximumRate"] = 3.5, ["mountType"] = "polar",
                    ["capabilities"] = new JsonObject { ["canPark"] = true, ["canSync"] = false }
                }
            });
            var view = new SlotSetupViewModel(new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers), 1);

            view.Fields["maximumRate"].ShouldBe(shown);
            view.Fields["capabilities.canPark"].ShouldBe("True");
            view.Fields["capabilities.canSync"].ShouldBe("False");
            view.Fields["mountType"].ShouldBe("Polar");
            view.Save().ShouldBeTrue(view.ErrorMessage);

            _h.Settings.GetSlot(1).DriverSettings["maximumRate"]!.GetValue<double>().ShouldBe(3.5);
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }
}
