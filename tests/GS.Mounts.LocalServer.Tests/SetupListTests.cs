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
using System.Net.Sockets;
using System.Text.RegularExpressions;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>Guide rates and the largest sync are chosen from lists.</summary>
public sealed class SetupListTests : IDisposable
{
    private const double Sidereal = 15.0410671787 / 3600;

    private readonly SessionHarness _h = new();
    private readonly CultureInfo _culture = CultureInfo.CurrentCulture;

    public SetupListTests() => CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");

    public void Dispose()
    {
        CultureInfo.CurrentCulture = _culture;
        _h.Dispose();
    }

    private SlotSetupViewModel View() => new(new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers), 1);

    private static string[] Whole(int from, int to) =>
        [.. Enumerable.Range(from, to - from + 1).Select(i => i.ToString(CultureInfo.InvariantCulture))];

    [Fact]
    public void The_position_jump_allowance_starts_at_half_a_degree_and_is_saved_as_typed()
    {
        var view = View();
        view.PositionJumpAllowance.ShouldBe("0.5");
        view.PositionJumpAllowance = "1.5";

        view.Save().ShouldBeTrue(view.ErrorMessage);

        _h.Settings.GetSlot(1).PositionJumpAllowanceDegrees.ShouldBe(1.5);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("11")]
    [InlineData("half")]
    public void A_position_jump_allowance_that_cannot_be_used_is_not_saved(string typed)
    {
        var view = View();
        view.PositionJumpAllowance = typed;

        view.Save().ShouldBeFalse();

        _h.Settings.GetSlot(1).PositionJumpAllowanceDegrees.ShouldBe(0.5);
    }

    [Fact]
    public void Guide_rates_run_from_0_to_100_percent_and_start_at_50()
    {
        var view = View();

        view.GuideRateRa.ShouldBe("50");
        view.GuideRateDec.ShouldBe("50");
        view.GuideRateRaDegrees.ShouldBe("0.002089");
        view.GuideRateChoices(view.GuideRateRa).ShouldBe(Whole(0, 100));
    }

    [Fact]
    public void Rates_left_at_50_save_nothing()
    {
        var view = View();

        view.Save().ShouldBeTrue(view.ErrorMessage);

        _h.Settings.GetSlot(1).GuideRates.ShouldBeNull();
    }

    [Fact]
    public void Choosing_one_rate_saves_both()
    {
        var view = View();
        view.GuideRateDec = "0";

        view.Save().ShouldBeTrue(view.ErrorMessage);

        var saved = _h.Settings.GetSlot(1).GuideRates!;
        saved.RightAscensionDegreesPerSecond.ShouldBe(0.5 * Sidereal, 1e-12);
        saved.DeclinationDegreesPerSecond.ShouldBe(0);
    }

    // A rate from elsewhere need not be a whole percentage; it is offered, so that it can be kept.
    [Fact]
    public void A_saved_rate_between_the_steps_is_in_the_list()
    {
        _h.Configure(1, s => s with { GuideRates = new GuideRateSettings(0.001, 0.002) });
        var view = View();

        var choices = view.GuideRateChoices(view.GuideRateRa);

        choices.Count.ShouldBe(102);
        choices[Array.IndexOf([.. choices], "24")].ShouldBe("24");
        Array.IndexOf([.. choices], view.GuideRateRa).ShouldBe(24); // 23.9345, between 23 and 24
    }

    [Theory]
    [InlineData(-0.0001)]
    [InlineData(0.0042)] // above the sidereal rate
    public void A_guide_rate_outside_0_to_100_percent_is_refused(double rate) =>
        Should.Throw<SettingsException>(() => SettingsValidator.Validate(
            new SlotSettings { Slot = 1, GuideRates = new GuideRateSettings(rate, 0.001) }));

    [Fact]
    public void The_largest_sync_runs_from_20_to_60_with_30_chosen_and_none_possible()
    {
        var view = View();

        view.SyncLimit.ShouldBe("30");
        view.SyncLimitChoices.ShouldBe(Whole(20, 60));
        view.SyncLimit = "";
        view.Save().ShouldBeTrue(view.ErrorMessage);
        _h.Settings.GetSlot(1).SyncLimitDegrees.ShouldBeNull();
        View().SyncLimit.ShouldBe("");
    }

    [Fact]
    public void A_saved_sync_limit_between_the_steps_is_in_the_list()
    {
        _h.Configure(1, s => s with { SyncLimitDegrees = 25.5 });

        var view = View();

        view.SyncLimitChoices.Count.ShouldBe(42);
        view.SyncLimitChoices[6].ShouldBe("25.5");
    }

    [Fact]
    public async Task The_page_offers_lists()
    {
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(
            port, new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock),
            new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers));
        using var client = new HttpClient { BaseAddress = host.Address };

        var page = WebUtility.HtmlDecode(await client.GetStringAsync("/mount/1/setup"));

        var lists = Regex.Matches(page, "<select[^>]*>(.*?)</select>", RegexOptions.Singleline)
            .Select(m => m.Groups[1].Value).ToList();
        lists.Count(l => l.Contains(">100 %<") && l.Contains(">0 %<")).ShouldBe(2);
        // The degrees stand on their own under each list.
        page.ShouldContain(">0.002089 \u00b0/s<");
        page.ShouldNotContain("= 0.002089");
        // Explanations wait for the pointer: both guide rates and both poll intervals carry theirs as a tooltip.
        const string percent = "Percentage of the sidereal rate.";
        const string poll = "A two-axis poll takes roughly 30 to 50 ms at 9600 baud; USB adapters add their latency.";
        foreach (var note in new[] { percent, poll })
        {
            Regex.Matches(page, $"<label[^>]*title=\"{Regex.Escape(note)}\"").Count.ShouldBe(2, note);
            Regex.Matches(page, Regex.Escape(note)).Count.ShouldBe(2, "shown as text as well: " + note);
        }
        lists.Count(l => l.Contains(">20°<") && l.Contains(">60°<") && l.Contains("No limit")).ShouldBe(1);
    }
}
