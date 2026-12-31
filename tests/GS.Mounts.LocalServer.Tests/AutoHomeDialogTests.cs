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
using System.Reflection;
using System.Text.RegularExpressions;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Domain;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.Pages;
using GS.Mounts.WebUI.ViewModels;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using Shouldly;

#pragma warning disable BL0006 // The test renderer is a renderer.

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The auto home dialog of the Actions card, as GSServer's.</summary>
public sealed class AutoHomeDialogTests : IDisposable
{
    private readonly SessionHarness _h = new();

    public void Dispose() => _h.Dispose();

    private MountPanel Panel() => new(_h.Slots[1], _h.Settings, new PulseHistory(), monitor: _h.Monitor);

    private MountDashboardViewModel Connected(Func<SlotSettings, SlotSettings>? change = null)
    {
        _h.Configure(1, change);
        _h.Slots[1].Connect(MountPanel.Client);
        var view = new MountDashboardViewModel(Panel());
        view.Refresh();
        return view;
    }

    [Fact]
    public void Opening_shows_the_choices_and_moves_nothing()
    {
        var view = Connected();
        view.AutoHomeLimit = 40;

        view.OpenAutoHome();

        view.AutoHomeOpen.ShouldBeTrue();
        view.AutoHomeRunning.ShouldBeFalse();
        // GSServer starts at 100 each time, with no offset and its sensors at 90, 90.
        (view.AutoHomeLimit, view.AutoHomeOffset).ShouldBe((100, 0));
        view.AutoHomeSensor.ShouldBe(new AxisPosition(90, 90));
        view.State.Snapshot!.Slew.ShouldBe(SlewState.None);
        MountDashboardViewModel.AutoHomeOffsets.ShouldBe([0, -90, 90]);
    }

    [Fact]
    public void A_mount_without_home_sensors_has_no_dialog()
    {
        var view = Connected(s => s with { DriverSettings = new() { ["homeSensor"] = false } });

        view.State.HomeSensor.ShouldBeFalse();
        view.OpenAutoHome();

        view.AutoHomeOpen.ShouldBeFalse();
    }

    [Fact]
    public void Start_searches_and_Cancel_stops_the_search_and_closes()
    {
        var view = Connected();
        view.OpenAutoHome();

        view.AutoHomeCommand.Execute(null);

        view.ErrorMessage.ShouldBeNull();
        view.AutoHomeOpen.ShouldBeTrue();
        view.AutoHomeRunning.ShouldBeTrue();
        view.State.AutoHomeProgress.ShouldNotBeNull();
        _h.Monitor.Records.ShouldContain(r => r.Method == "AutoHomeAsync" && r.Message == "Started");

        view.CancelAutoHome();

        view.AutoHomeOpen.ShouldBeFalse();
        SessionHarness.Until(() =>
        {
            view.Refresh();
            return view.State.Snapshot!.Slew == SlewState.None;
        }, "the stop");
        view.State.AutoHomeProgress.ShouldBeNull();
    }

    private static void Ended(MountDashboardViewModel view) => SessionHarness.Until(() =>
    {
        view.Refresh();
        return !view.AutoHomeOpen;
    }, "the search ending", 60);

    [Fact]
    [Trait("Category", "Slow")]
    public void A_finished_search_says_it_succeeded_until_dismissed()
    {
        var view = Connected();
        view.OpenAutoHome();
        view.AutoHomeCommand.Execute(null);
        view.AutoHomeEnded.ShouldBeNull();

        Ended(view);

        view.AutoHomeEnded.ShouldBe(new AutoHomeOutcome(AutoHomeEnd.Succeeded));
        view.Refresh();
        view.AutoHomeEnded.ShouldNotBeNull();
        view.CloseAutoHomeEnded();
        view.AutoHomeEnded.ShouldBeNull();
    }

    [Fact]
    public void A_search_stopped_by_something_else_says_so()
    {
        var view = Connected();
        view.OpenAutoHome();
        view.AutoHomeCommand.Execute(null);

        Panel().Abort();
        Ended(view);

        view.AutoHomeEnded.ShouldBe(new AutoHomeOutcome(AutoHomeEnd.Stopped));
    }

    [Fact]
    public void A_mount_disconnected_during_the_search_says_so()
    {
        var view = Connected();
        view.OpenAutoHome();
        view.AutoHomeCommand.Execute(null);

        _h.Slots[1].Disconnect(MountPanel.Client);
        Ended(view);

        view.AutoHomeEnded.ShouldBe(new AutoHomeOutcome(AutoHomeEnd.Disconnected));
    }

    private sealed class Asked : IJSRuntime
    {
        // What the page asked of the browser.
        public List<string> Calls { get; } = [];

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args)
        {
            Calls.Add(identifier);
            return default;
        }

        public ValueTask<TValue> InvokeAsync<TValue>(
            string identifier, CancellationToken cancellationToken, object?[]? args) => InvokeAsync<TValue>(identifier, args);
    }

    // A browser says a drawing has arrived some time after it was sent. With the search over in between, the result is
    // wanted and not yet drawn, and taking the keyboard then ended the page.
    [Fact]
    public async Task A_search_ending_before_the_last_drawing_arrived_leaves_the_page_alive()
    {
        var view = Connected();
        view.OpenAutoHome();
        view.AutoHomeCommand.Execute(null);
        var browser = new Asked();
        using var services = new ServiceCollection().AddLogging().AddLocalization()
            .AddSingleton<IJSRuntime>(browser).BuildServiceProvider();
        using var page = new TestRenderer(services);
        RenderFragment result = builder =>
        {
            builder.OpenComponent<AutoHomeResultDialog>(0);
            builder.AddAttribute(1, nameof(AutoHomeResultDialog.View), view);
            builder.AddAttribute(2, nameof(AutoHomeResultDialog.Slot), 1);
            builder.CloseComponent();
        };
        var arrives = new TaskCompletionSource();
        page.Arrives = arrives.Task;
        await page.Show(result);
        page.Arrives = Task.CompletedTask;

        _h.Slots[1].Disconnect(MountPanel.Client);
        Ended(view);
        await page.Dispatcher.InvokeAsync(arrives.SetResult);
        await page.Dispatcher.InvokeAsync(() => { });   // behind what the arrival set going
        await page.Show(result);

        page.Failures.ShouldBeEmpty();
        // And OK has the keyboard, once it is there.
        browser.Calls.Count(c => c.EndsWith("focus", StringComparison.Ordinal)).ShouldBe(1);
    }

    [Fact]
    public void Cancel_shows_no_result_and_opening_again_clears_the_last()
    {
        var view = Connected();
        view.OpenAutoHome();
        view.AutoHomeCommand.Execute(null);
        view.CancelAutoHome();
        view.Refresh();
        view.AutoHomeEnded.ShouldBeNull();

        SessionHarness.Until(() =>
        {
            view.Refresh();
            return view.State.Snapshot!.Slew == SlewState.None;
        }, "the stop");
        view.OpenAutoHome();
        view.AutoHomeCommand.Execute(null);
        Panel().Abort();
        Ended(view);

        view.OpenAutoHome();

        view.AutoHomeEnded.ShouldBeNull();
    }

    private int Starts() => _h.Monitor.Records.Count(r => r.Method == "AutoHomeAsync" && r.Message == "Started");

    [Fact]
    public void A_Start_that_arrives_after_Cancel_does_nothing()
    {
        var view = Connected();
        view.OpenAutoHome();
        var asked = view.AutoHomeSession;

        view.CancelAutoHome();
        view.StartAutoHome(asked);
        // Nor does it start the search of a dialog opened since.
        view.OpenAutoHome();
        view.StartAutoHome(asked);

        Starts().ShouldBe(0);
        view.AutoHomeRunning.ShouldBeFalse();
    }

    [Fact]
    public async Task Two_clicks_on_Start_start_one_search()
    {
        var view = Connected();
        view.OpenAutoHome();
        var asked = view.AutoHomeSession;

        await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(() => view.StartAutoHome(asked))));

        Starts().ShouldBe(1);
        view.CancelAutoHome();
    }

    // A state read before the search began cannot say that it has ended.
    [Fact]
    public void A_reading_taken_before_the_search_does_not_close_the_dialog()
    {
        _h.Configure(1);
        _h.Slots[1].Connect(MountPanel.Client);
        var panel = SlowReading.Over(Panel(), out var slow);
        var view = new MountDashboardViewModel(panel);
        view.OpenAutoHome();
        // The reading is taken, then the search starts before the page has it.
        slow.Held = () => view.StartAutoHome(view.AutoHomeSession);

        view.Refresh();

        view.AutoHomeOpen.ShouldBeTrue();
        view.CancelAutoHome();
    }

    /// <summary>A panel whose next reading is handed over only after something else has happened.</summary>
    public class SlowReading : DispatchProxy
    {
        private IMountPanel _inner = null!;

        public Action? Held { get; set; }

        public static IMountPanel Over(IMountPanel inner, out SlowReading slow)
        {
            var panel = Create<IMountPanel, SlowReading>();
            slow = (SlowReading)(object)panel;
            slow._inner = inner;
            return panel;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            var result = targetMethod!.Invoke(_inner, args);
            if (targetMethod.Name != nameof(IMountPanel.Read) || Held is not { } held) return result;
            Held = null;
            held();
            return result;
        }
    }

    [Fact]
    public void Cancel_before_Start_leaves_the_mount_alone()
    {
        var view = Connected();
        Panel().SetTracking(true);
        view.OpenAutoHome();

        view.CancelAutoHome();

        view.AutoHomeOpen.ShouldBeFalse();
        _h.Monitor.Records.ShouldNotContain(r => r.Method == "AbortSlew");
    }

    [Fact]
    public void A_refused_start_stays_in_the_dialog_with_the_reason()
    {
        var view = Connected();
        Panel().Park();
        SessionHarness.Until(() =>
        {
            view.Refresh();
            return view.State.Snapshot!.AtPark;
        }, "the park", 60);
        view.OpenAutoHome();

        view.AutoHomeCommand.Execute(null);

        view.AutoHomeOpen.ShouldBeTrue();
        view.AutoHomeRunning.ShouldBeFalse();
        view.ErrorMessage.ShouldNotBeNull();
    }

    [Fact]
    public void Sensor_positions_are_saved_as_chosen_and_reset()
    {
        var view = Connected();
        view.OpenAutoHome();

        view.SetAutoHomeSensor(Axis.Axis1, 91.3);
        view.SetAutoHomeSensor(Axis.Axis2, 88);

        _h.Settings.GetSlot(1).AutoHomeSensor.ShouldBe(new AxisPosition(91.3, 88));
        view.AutoHomeSensor.ShouldBe(new AxisPosition(91.3, 88));

        view.ResetAutoHomeSensor();

        _h.Settings.GetSlot(1).AutoHomeSensor.ShouldBeNull();
        view.AutoHomeSensor.ShouldBe(new AxisPosition(90, 90));
    }

    [Theory]
    [InlineData(84.9)]
    [InlineData(95.1)]
    public void A_sensor_position_outside_GSServer_s_list_is_refused(double degrees)
    {
        var view = Connected();

        view.SetAutoHomeSensor(Axis.Axis1, degrees);

        view.ErrorMessage.ShouldNotBeNull();
        _h.Settings.GetSlot(1).AutoHomeSensor.ShouldBeNull();
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task The_button_is_offered_only_with_home_sensors(bool sensors, bool disabled)
    {
        _h.Configure(1, s => s with { DriverSettings = new() { ["homeSensor"] = sensors } });
        _h.Slots[1].Connect(1);
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(
            port, new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock));
        using var client = new HttpClient { BaseAddress = host.Address };

        var page = WebUtility.HtmlDecode(await client.GetStringAsync("/mount/1"));

        var button = Regex.Match(page, "<button[^>]*class=\"auto-home\"[^>]*>").Value;
        button.ShouldNotBeEmpty();
        button.Contains("disabled").ShouldBe(disabled);
        // The dialog is not on the page until wanted.
        page.ShouldNotContain("auto-home-dialog");
    }
}
