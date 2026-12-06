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
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The driver settings are edited in a dialog; the move and pulse rates are cards of the page.</summary>
public sealed class SetupDialogTests : IDisposable
{
    private readonly SessionHarness _h = new();

    public void Dispose() => _h.Dispose();

    private SlotSetupViewModel Setup() => new(new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers), 1);

    // ---- Cancel puts back what was there when the dialog opened ----------------------------------------

    [Fact]
    public void Cancelling_the_move_rates_puts_them_back_and_leaves_other_edits()
    {
        var view = Setup();
        view.DisplayName = "Edited before";
        view.MoveRates[1] = "7";
        var restore = view.Remember(SetupPart.MoveRates);
        view.MoveRates[1] = "9";
        view.MoveRates[2] = "";

        restore();

        view.MoveRates[1].ShouldBe("7");
        view.MoveRates[2].ShouldNotBeEmpty();
        view.DisplayName.ShouldBe("Edited before");
    }

    [Fact]
    public void Cancelling_the_pulse_rates_puts_every_box_back()
    {
        var view = Setup();
        var restore = view.Remember(SetupPart.PulseRates);
        (view.PulseRows[0].Rate, view.PulseRows[0].Duration, view.PulseRows[0].Interval) = ("5", "6", "7");

        restore();

        (view.PulseRows[0].Duration, view.PulseRows[0].Interval).ShouldBe(("1000", "1000"));
        view.PulseRows[0].Rate.ShouldNotBe("5");
    }

    [Fact]
    public void Cancelling_the_driver_settings_puts_them_back()
    {
        var view = Setup();
        var before = view.Fields["maximumRate"];
        var restore = view.Remember(SetupPart.Driver);
        view.Fields["maximumRate"] = "12";

        restore();

        view.Fields["maximumRate"].ShouldBe(before);
    }

    // ---- The page --------------------------------------------------------------------------------------

    [Fact]
    public async Task Each_has_a_button_and_a_closed_dialog_and_no_card_of_its_own()
    {
        _h.Configure(1);
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(
            port, new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock),
            setup: new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers));
        using var client = new HttpClient { BaseAddress = host.Address };

        var page = WebUtility.HtmlDecode(await client.GetStringAsync("/mount/1/setup"));

        var cards = Regex.Match(page, "<div class=\"cards settings\"[^>]*>(.*?)<div class=\"confirm-backdrop",
            RegexOptions.Singleline).Groups[1].Value;
        cards.ShouldNotBeEmpty();
        // The simulator has nothing left for its dialog.
        Regex.IsMatch(cards, "<button[^>]*>Simulator driver settings[^<]*</button>").ShouldBeFalse();
        // The move and pulse rates are cards of their own, not dialogs.
        foreach (var words in new[] { "Move rates", "Pulse rates" })
            Regex.IsMatch(cards, $"<button[^>]*>{words}[^<]*</button>").ShouldBeFalse(words);
        cards.ShouldContain("pulse-chart");
        cards.ShouldContain("class=\"rates\"");
        var dialogs = Regex.Matches(page, "<div class=\"confirm-backdrop setup-dialog closed\"").Count;
        dialogs.ShouldBe(1);
    }
}
