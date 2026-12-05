// Copyright(C) 2019-2026 Rob Morgan (robert.morgan.e@gmail.com). Licensed under the GNU GPL v3 or later.
using System.Net;
using System.Text.RegularExpressions;
using GS.Mounts.LocalServer.Web;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>Each button of the hand control says what it does when pointed at.</summary>
public sealed class HandControlTipTests : IDisposable
{
    private readonly SessionHarness _h = new();

    public void Dispose() => _h.Dispose();

    [Theory]
    [InlineData("/mount/1")]
    [InlineData("/mount/1/hand")]
    public async Task Every_button_of_the_hand_control_has_a_tooltip(string path)
    {
        _h.Slots[1].Connect(1);
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(
            port, new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock));
        using var client = new HttpClient { BaseAddress = host.Address };

        var page = WebUtility.HtmlDecode(await client.GetStringAsync(path));

        var hand = Regex.Match(page, "<section class=\"move\".*?</section>", RegexOptions.Singleline).Value;
        var buttons = Regex.Matches(hand, "<button [^>]*>").Select(m => m.Value).ToList();
        buttons.Count.ShouldBeGreaterThanOrEqualTo(13);
        buttons.ShouldAllBe(b => Regex.IsMatch(b, "title=\"[^\"]+\""));
        hand.ShouldContain("title=\"Hold to move up and left\"");
        hand.ShouldContain("title=\"Hold to send guide pulses: North\"");
        hand.ShouldContain("title=\"Stop the motion at once, without asking\"");
    }
}
