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
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>How many times a mount's connection is reopened after it fails, in the mount's setup.</summary>
public sealed class ReconnectSetupTests : IDisposable
{
    private readonly SessionHarness _h = new();

    public void Dispose() => _h.Dispose();

    private SlotSetup Setup => new(_h.Slots, _h.Settings, _h.Services.Drivers);

    private SlotSetupViewModel View() => new(Setup, 1);

    [Fact]
    public void The_default_of_three_is_shown()
    {
        View().ReconnectAttempts.ShouldBe("3");
    }

    [Fact]
    public void A_change_is_saved_and_shown_again()
    {
        var view = View();
        view.ReconnectAttempts = "7";

        view.Save().ShouldBeTrue(view.ErrorMessage);

        _h.Settings.GetSlot(1).ReconnectAttempts.ShouldBe(7);
        View().ReconnectAttempts.ShouldBe("7");
    }

    [Theory]
    [InlineData("0")]
    [InlineData("21")]
    public void A_number_outside_one_to_twenty_is_refused_with_the_reason(string attempts)
    {
        var view = View();
        view.ReconnectAttempts = attempts;

        view.Save().ShouldBeFalse();

        view.ErrorMessage.ShouldNotBeNull().ShouldContain("reconnect attempts");
        _h.Settings.GetSlot(1).ReconnectAttempts.ShouldBe(3);
    }

    [Fact]
    public void Something_that_is_not_a_number_is_refused_by_name()
    {
        var view = View();
        view.ReconnectAttempts = "often";

        view.Save().ShouldBeFalse();

        view.ErrorMessage.ShouldNotBeNull().ShouldContain("Reconnect attempts");
    }

    [Fact]
    public async Task The_field_is_on_the_setup_page_with_its_help()
    {
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(
            port, new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock), setup: Setup);
        using var client = new HttpClient { BaseAddress = host.Address };

        var page = WebUtility.HtmlDecode(await client.GetStringAsync("/mount/1/setup"));

        page.ShouldContain("Reconnect attempts");
        page.ShouldContain("before the slot is disconnected");
    }
}
