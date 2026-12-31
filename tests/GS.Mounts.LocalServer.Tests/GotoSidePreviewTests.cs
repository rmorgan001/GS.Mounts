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
using GS.Mounts.Core.Astronomy;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Pointing;
using GS.Mounts.Localization;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.Pages;
using GS.Mounts.WebUI.ViewModels;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Microsoft.JSInterop;
using Shouldly;

#pragma warning disable BL0006 // The test renderer is a renderer.

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The GoTo dialog's line on where the GoTo will end, which is there before anything moves.</summary>
public sealed class GotoSidePreviewTests : IDisposable
{
    private readonly SessionHarness _h = new();
    private readonly CultureInfo _culture = CultureInfo.CurrentCulture;
    private readonly ServiceProvider _services = new ServiceCollection().AddLogging().AddLocalization()
        .AddSingleton<IJSRuntime, NoScript>().BuildServiceProvider();
    private readonly TestRenderer _page;

    public GotoSidePreviewTests()
    {
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
        _page = new TestRenderer(_services);
    }

    public void Dispose()
    {
        CultureInfo.CurrentCulture = _culture;
        _page.Dispose();
        _services.Dispose();
        _h.Dispose();
    }

    private sealed class NoScript : IJSRuntime
    {
        // What the page asked of the browser.
        public List<string> Asked { get; } = [];

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args)
        {
            Asked.Add(identifier);
            return default;
        }

        public ValueTask<TValue> InvokeAsync<TValue>(
            string identifier, CancellationToken cancellationToken, object?[]? args) => InvokeAsync<TValue>(identifier, args);
    }

    private PointingLayer Layer => _h.Session().Mount.Layer;

    // The dialog open, with the mount tracking half an hour short of the meridian, counterweight down.
    private MountDashboardViewModel Open()
    {
        _h.Configure(1);
        var view = new MountDashboardViewModel(new SlotDirectory(_h.Slots, _h.Settings).Panel(1));
        view.ConnectCommand.Execute(null);
        Layer.Tracking = true;
        Layer.ReSyncToPark(new AxisGeometry(Layer.Options.Geometry).PrimaryFromHourAngle(-0.5, 40));
        _h.Session().Mount.State.Refresh();
        view.Refresh();
        view.OpenGoTo();
        return view;
    }

    private Task Show(MountDashboardViewModel view) => _page.Show(builder =>
    {
        builder.OpenComponent<ActionDialogs>(0);
        builder.AddComponentParameter(1, "View", view);
        builder.AddComponentParameter(2, "Slot", 1);
        builder.CloseComponent();
    });

    // Found and typed into in one turn of the page, so that it cannot draw itself again between the two.
    private Task Type(int box, string text) => _page.Dispatcher.InvokeAsync(async () =>
    {
        var input = (await _page.Read()).Elements.Where(element => element.Name == "input").ElementAt(box);
        await _page.Fire(input, "oninput", new ChangeEventArgs { Value = text });
    });

    private Task TypeRightAscension(double hourAngle) =>
        Type(0, Angles.Normalize24(Layer.SiderealTimeHours - hourAngle).ToString("F6", CultureInfo.CurrentCulture));

    private async Task<string> Line() => WebUtility.HtmlDecode(
        (await _page.Read()).Elements.Single(element => element.Is("goto-side")).Inner);

    private async Task LineBecomes(string words)
    {
        for (var i = 0; i < 600 && await Line() != words; i++) await Task.Delay(50);
        (await Line()).ShouldBe(words);
        _page.Failures.ShouldBeEmpty();
    }

    private string Words(PierSide side, string counterweight, string reason, bool turnsOver = false)
    {
        var text = _services.GetRequiredService<IStringLocalizer<Strings>>();
        return text["GoToWillEnd", $"pier{side}", text[counterweight].Value,
            turnsOver ? text["GoToTurnsOver", text[reason].Value].Value : text[reason].Value];
    }

    // What cannot be used is said in a sentence that names its box, not in an exception's words.
    [Theory]
    [InlineData(0, "25", "GoToRaRange")]
    [InlineData(0, "abc", "GoToRaRange")]
    [InlineData(1, "95", "GoToDecRange")]
    public async Task The_dialog_says_what_is_wrong_with_a_box_as_it_is_typed_and_when_it_is_used(
        int box, string typed, string key)
    {
        var view = Open();
        await Show(view);
        await TypeRightAscension(0.5);
        await Type(1, "40");
        await Type(box, typed);
        var words = _services.GetRequiredService<IStringLocalizer<Strings>>()[key].Value;
        await LineBecomes(words);

        await _page.Press(elements => elements.Single(element => element.Is("go")));

        WebUtility.HtmlDecode((await _page.Read()).Html).ShouldContain(words);
        // The pop-up takes this.
        view.ErrorMessage.ShouldNotBeNull().ShouldNotContain("Parameter");
    }

    // A browser says a drawing has arrived some time after it was sent. With GoTo pressed in between, the dialog is
    // wanted and not yet drawn, and taking the keyboard then ended the page.
    [Fact]
    public async Task GoTo_pressed_before_the_last_drawing_arrived_leaves_the_page_alive()
    {
        var view = Open();
        view.CloseGoTo();
        var arrives = new TaskCompletionSource();
        _page.Arrives = arrives.Task;
        await Show(view);
        _page.Arrives = Task.CompletedTask;

        await _page.Dispatcher.InvokeAsync(view.OpenGoTo);
        await _page.Dispatcher.InvokeAsync(arrives.SetResult);
        await _page.Dispatcher.InvokeAsync(() => { });   // behind what the arrival set going
        await Show(view);

        _page.Failures.ShouldBeEmpty();
        // And the first box has the keyboard, once it is there.
        ((NoScript)_services.GetRequiredService<IJSRuntime>()).Asked.Count(a => a.EndsWith("focus", StringComparison.Ordinal))
            .ShouldBe(1);
    }

    [Fact]
    public async Task The_dialog_says_where_the_GoTo_will_end_as_the_coordinates_are_typed()
    {
        await Show(Open());
        var here = Layer.SideOfPier;

        await TypeRightAscension(-0.4);
        await Type(1, "40");
        await LineBecomes(Words(here, "GoToCounterweightDown", "GoToReasonKeepCurrent"));

        // Two hours short of the meridian there is one way to point.
        await TypeRightAscension(-2);
        await LineBecomes(Words(here, "GoToCounterweightDown", "GoToReasonOutsideLimits"));

        // One that would be refused has the reason in its place.
        Layer.Tracking = false;
        await TypeRightAscension(-1);
        await LineBecomes(Layer.SlewProblem(
            new EquatorialCoordinates(Angles.Normalize24(Layer.SiderealTimeHours + 1), 40)).ShouldNotBeNull());
        Layer.Slewing.ShouldBeFalse();
    }

    [Fact]
    public async Task The_dialog_says_that_the_mount_will_turn_over_when_it_will_and_only_then()
    {
        await Show(Open());
        var here = Layer.SideOfPier;
        await Type(1, "40");

        await TypeRightAscension(-2);
        await LineBecomes(Words(here, "GoToCounterweightDown", "GoToReasonOutsideLimits"));

        // Two hours past the meridian it can point only from the other side.
        await TypeRightAscension(2);
        await LineBecomes(Words(
            here == PierSide.East ? PierSide.West : PierSide.East, "GoToCounterweightDown", "GoToReasonOutsideLimits",
            turnsOver: true));
    }

    [Fact]
    public async Task With_a_box_still_empty_the_dialog_says_nothing()
    {
        var view = Open();
        await Show(view);
        await TypeRightAscension(-0.4);
        await Type(1, "40");
        await LineBecomes(Words(Layer.SideOfPier, "GoToCounterweightDown", "GoToReasonKeepCurrent"));

        await Type(1, "");

        await LineBecomes("");
        view.PreviewGoTo(view.TargetRightAscension, view.TargetDeclination).ShouldBeNull();
        view.ErrorMessage.ShouldBeNull();
    }

    [Theory]
    [InlineData("12.5", 12.5)]
    [InlineData("12:30:00", 12.5)]
    [InlineData("12 30", 12.5)]
    public void The_boxes_take_what_their_tip_says(string typed, double hours)
    {
        var view = Open();
        (view.TargetRightAscension, view.TargetDeclination) = (typed, "-23:30:00");

        view.ConfirmSlew();

        // The layer takes the target of every slew it is asked for, also of one it then refuses.
        Layer.TargetRightAscension.ShouldBe(hours, 1e-9);
        Layer.TargetDeclination.ShouldBe(-23.5, 1e-9);
    }
}
