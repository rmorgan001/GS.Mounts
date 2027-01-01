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
using System.Collections.Concurrent;
using System.Net;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Gym;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI;
using GS.Mounts.WebUI.Model3D;
using GS.Mounts.WebUI.Pages;
using GS.Mounts.WebUI.ViewModels;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>Show me first: a workout on the 3D model, with the mount standing still.</summary>
public sealed class GymPreviewTests : IDisposable
{
    private sealed class StoppedClock : TimeProvider
    {
        private long _now;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => Interlocked.Read(ref _now);
        public void Pass(TimeSpan time) => Interlocked.Add(ref _now, time.Ticks);
    }

    // The browser and what is loaded in it: every call, with what it was given.
    private sealed class Script : IJSRuntime, IJSObjectReference
    {
        public ConcurrentQueue<(string Name, object?[] With)> Calls { get; } = new();

        public int Count(string name) => Calls.Count(c => c.Name == name);

        public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args)
        {
            Calls.Enqueue((identifier, args ?? []));
            object? answer = typeof(T) == typeof(IJSObjectReference) ? this : typeof(T) == typeof(string) ? "" : default(T);
            return ValueTask.FromResult((T)answer!);
        }

        public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken token, object?[]? args) =>
            InvokeAsync<T>(identifier, args);

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class Pages : NavigationManager
    {
        public Pages(string path) => Initialize("http://localhost:5050/", "http://localhost:5050/" + path);

        protected override void NavigateToCore(string uri, NavigationOptions options)
        {
            Uri = ToAbsoluteUri(uri).ToString();
            NotifyLocationChanged(false);
        }
    }

    private readonly SessionHarness _h = new();
    private readonly StoppedClock _clock = new();
    private readonly Script _script = new();
    private readonly MountPanel _panel;
    private readonly GymTabViewModel _view;

    public GymPreviewTests()
    {
        _h.Configure(1, s => s with { ShowGymTab = true, Gym = new GymSettings { Range = new GymRange(5, 5, 5, 5) } });
        _panel = new MountPanel(_h.Session(1), _h.Settings, new PulseHistory(), monitor: _h.Monitor);
        _h.Session(1).Connect(MountPanel.Client);
        SessionHarness.Until(() => Mount is { Slew: SlewState.None, Link: LinkState.Connected }, "the mount to stand still");
        _view = new GymTabViewModel(_panel, _clock);
    }

    public void Dispose() => _h.Dispose();

    private MountSnapshot? Mount => _panel.Read().Snapshot;

    private static AxisPosition At(MountSnapshot mount) => new(mount.Axis1.Degrees, mount.Axis2.Degrees);

    private MountSnapshot Shown()
    {
        var still = Mount! with { Tracking = false, Slew = SlewState.None };
        _view.Watch(still);
        _view.Refresh();
        _view.ShowFirst();
        _view.Error.ShouldBeNull();
        _view.Refusals.Select(r => r.ToString()).ShouldBeEmpty();
        _view.Preview.ShouldNotBeNull();
        return still;
    }

    // How far a point is from the straight line between two others.
    private static double Off(AxisPosition p, AxisPosition a, AxisPosition b)
    {
        var (x, y) = (b.Axis1Degrees - a.Axis1Degrees, b.Axis2Degrees - a.Axis2Degrees);
        var (u, v) = (p.Axis1Degrees - a.Axis1Degrees, p.Axis2Degrees - a.Axis2Degrees);
        var along = x * x + y * y == 0 ? 0 : Math.Clamp((u * x + v * y) / (x * x + y * y), 0, 1);
        return Math.Sqrt(Math.Pow(u - along * x, 2) + Math.Pow(v - along * y, 2));
    }

    [Fact]
    public void The_preview_follows_the_path_a_run_would_take()
    {
        var from = At(Shown());
        var request = new GymRequest(_view.Page, [.. _view.Chosen.Select(t => new GymChoice(t, GymWay.Gentle))], 1,
            new GymTicks(false, false, false, false, false), false, Within: GymRange.Start);
        var plans = _panel.PreviewGym(request);
        plans.ShouldAllBe(p => p.CannotRun == null);
        AxisPosition[] path = [from, .. plans.SelectMany(p => p.Moves).Select(m => m.To)];
        plans.Aggregate(TimeSpan.Zero, (sum, p) => sum + p.Expected).ShouldBeGreaterThan(GymPreview.Longest);
        var preview = _view.Preview!;
        preview.Takes.ShouldBe(GymPreview.Longest);

        // Looked at more often than the path has corners, it is always on the path and never goes back along it.
        var (leg, step) = (0, GymPreview.Longest / (path.Length * 8));
        while (!preview.Over)
        {
            var at = preview.At();
            while (leg < path.Length - 2 && Off(at, path[leg], path[leg + 1]) > 0.02) leg++;
            Off(at, path[leg], path[leg + 1]).ShouldBeLessThan(0.02, $"move {leg} of {path.Length}");
            _clock.Pass(step);
        }

        leg.ShouldBeGreaterThan(path.Length - 4, "it came to the last of them");
        preview.At().ShouldBe(path[^1]);
        _view.Refresh();
        _view.Preview.ShouldBeNull("the model goes back to the mount by itself");
        _panel.ReadGym().Phase.ShouldBe(GymPhase.Idle);
    }

    [Fact]
    public void A_short_workout_is_not_stretched_and_one_that_cannot_run_is_left_out()
    {
        GymPlan Plan(double to, GymReason? why) =>
            new(new GymChoice(GymTest.Axis1Sweep, GymWay.Gentle), [new GymMove(new(to, 90), GymWay.Gentle)],
                TimeSpan.FromSeconds(10), why);

        var preview = new GymPreview([Plan(100, null), Plan(0, new GymReason("GymNoWayBack"))], new(90, 90), _clock);

        preview.Takes.ShouldBe(TimeSpan.FromSeconds(10));
        preview.At().ShouldBe(new AxisPosition(90, 90));
        _clock.Pass(TimeSpan.FromSeconds(5));
        preview.At().ShouldBe(new AxisPosition(95, 90));
        _clock.Pass(TimeSpan.FromSeconds(5));
        (preview.Over, preview.At()).ShouldBe((true, new AxisPosition(100, 90)));
    }

    [Theory]
    [InlineData("a slew")]
    [InlineData("tracking")]
    [InlineData("turned by hand")]
    [InlineData("disconnected")]
    [InlineData("Start")]
    [InlineData("Stop")]
    [InlineData("leaving the tab")]
    public void A_mount_that_begins_to_move_ends_the_preview(string what)
    {
        var still = Shown();
        _clock.Pass(TimeSpan.FromSeconds(1));
        _view.Watch(still);
        _view.Refresh();
        _view.Preview.ShouldNotBeNull("nothing has happened yet");

        switch (what)
        {
            case "a slew": _view.Watch(still with { Slew = SlewState.MoveAxis }); break;
            case "tracking": _view.Watch(still with { Tracking = true }); break;
            case "turned by hand":
                _view.Watch(still with { Axis2 = still.Axis2 with { Degrees = still.Axis2.Degrees + 0.1 } });
                break;
            case "disconnected": _view.Watch(null); break;
            case "Start": _view.Press(GymAim.Workout); break;
            case "Stop": _view.Stop(); break;
            default: _view.Gone(); break;
        }

        _view.Preview.ShouldBeNull();
    }

    [Fact]
    public void A_mount_that_moves_has_no_preview_and_the_reason_is_given()
    {
        _view.Watch(Mount! with { Tracking = true });
        _view.Refresh();

        _view.ShowFirst();

        _view.Preview.ShouldBeNull();
        _view.Refusals.ShouldHaveSingleItem().Key.ShouldBe("GymMoving");
    }

    [Fact]
    public void A_workout_of_no_tests_says_so()
    {
        _view.Watch(Mount! with { Tracking = false });
        _view.Refresh();
        _view.Workout = GymWorkout.Own;

        _view.ShowFirst();

        _view.Preview.ShouldBeNull();
        _view.Refusals.ShouldHaveSingleItem().Key.ShouldBe("GymNothingChosen");
    }

    private ServiceProvider Services(Pages? pages = null)
    {
        var services = new ServiceCollection().AddLogging().AddLocalization()
            .AddSingleton<IJSRuntime>(_script).AddSingleton(new ConnectionWatch())
            .AddSingleton<ISlotDirectory>(new SlotDirectory(_h.Slots, _h.Settings))
            .AddSingleton<ISlotSetup>(new LocalServer.Web.SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers))
            .AddSingleton<NavigationManager>(pages ?? new Pages("mount/1"));
        services.AddSupplyValueFromQueryProvider();
        return services.BuildServiceProvider();
    }

    private (double, double, double, double)? Pose() => _script.Calls.LastOrDefault(c => c.Name == "setPose") is { Name: not null } c
        ? ((double)c.With[1]!, (double)c.With[2]!, (double)c.With[3]!, (double)c.With[4]!) : null;

    [Theory]
    [InlineData(CoordinatesLayout.Individual)]
    [InlineData(CoordinatesLayout.Grid)]
    public async Task The_coordinates_are_hidden_while_it_lasts(CoordinatesLayout layout)
    {
        _h.Settings.UpdateSlot(1, s => s with { Model3D = s.Model3D with { Coordinates = layout, ShowMountState = true } });
        var view = new MountDashboardViewModel(_panel);
        view.Refresh();
        await using var pages = new TestRenderer(Services());
        Task Show(AxisPosition? preview) => pages.Show(builder =>
        {
            builder.OpenComponent<Model3DCard>(0);
            builder.AddComponentParameter(1, "Slot", 1);
            builder.AddComponentParameter(2, "View", view);
            builder.AddComponentParameter(3, "Preview", preview);
            builder.CloseComponent();
        });
        async Task<string> Front() => WebUtility.HtmlDecode(
            (await pages.Read()).Elements.Single(e => e.Is("face") && e.Is("front")).Inner);
        const string said = "Preview: the mount is not moving";

        await Show(null);
        (await Front()).ShouldContain(">Dec<");
        (await Front()).ShouldNotContain(said);
        SessionHarness.Until(() => Pose() is not null, "the mount on the model");
        var mount = Pose();

        // Past the pole, where the pointing state is the other one, and not that of the mount.
        var (mode, latitude) = (view.State.Mode!.Value, view.State.Latitude!.Value);
        var preview = new AxisPosition(60, 120);
        await Show(preview);

        var front = await Front();
        front.ShouldContain(said);
        foreach (var hidden in new[] { ">Dec<", "mount-state", "coord-grid", "Tracking" }) front.ShouldNotContain(hidden);
        var chosen = _h.Settings.GetSlot(1).Model3D;
        var side = Model3DScene.SideAt(mode, latitude, preview, view.State.NorthernDeclinationMirrored);
        var wanted = Model3DScene.Pose(mode, latitude, preview, side, chosen, view.State.NorthernDeclinationMirrored);
        SessionHarness.Until(() => Pose() == wanted, "the preview on the model");
        // No room is kept for a panel that is not there.
        if (layout == CoordinatesLayout.Grid) _script.Calls.Last(c => c.Name == "setInset").With[2].ShouldBe("");

        await Show(null);

        (await Front()).ShouldContain(">Dec<");
        SessionHarness.Until(() => Pose() == mount, "the mount again");
        if (layout == CoordinatesLayout.Grid) _script.Calls.Last(c => c.Name == "setInset").With[2].ShouldNotBe("");
        pages.Failures.ShouldBeEmpty();
    }

    [Fact]
    public async Task One_viewer_serves_the_three_tabs_and_leaving_Gym_ends_the_preview()
    {
        var address = new Pages("mount/1?tab=gym");
        await using var pages = new TestRenderer(Services(address));
        await pages.Show(builder =>
        {
            builder.OpenComponent<MountDashboard>(0);
            builder.AddComponentParameter(1, "Slot", 1);
            builder.CloseComponent();
        });
        async Task Until(Func<string, bool> condition, string what)
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            while (!condition(WebUtility.HtmlDecode((await pages.Read()).Html)))
            {
                limit.IsCancellationRequested.ShouldBeFalse(what);
                await Task.Delay(20);
            }
        }
        const string said = "Preview: the mount is not moving";
        await Until(h => h.Contains("gym-stop-bar") && h.Contains("model3d-canvas"), "the tab with its model");
        (await pages.Read()).Html.ShouldContain("gym-model-note");
        SessionHarness.Until(() => Pose() is not null, "the model");

        await pages.Press(e => e.Single(x => x.Name == "button" && x.Is("gym-show")));
        await Until(h => h.Contains(said), "the preview");
        await pages.Dispatcher.InvokeAsync(() => address.NavigateTo("mount/1?tab=model"));
        await Until(h => h.Contains("model3d-canvas") && !h.Contains("gym-stop-bar"), "the model's own tab");
        (await pages.Read()).Html.ShouldNotContain(said);
        await pages.Dispatcher.InvokeAsync(() => address.NavigateTo("mount/1"));
        await Until(h => h.Contains("data-card=\"actions\"") || h.Contains("tab-main"), "the Main tab");
        await pages.Dispatcher.InvokeAsync(() => address.NavigateTo("mount/1?tab=gym"));
        await Until(h => h.Contains("gym-stop-bar"), "Gym again");

        (await pages.Read()).Html.ShouldNotContain(said);
        (_script.Count("create"), _script.Count("loadModel"), _script.Count("dispose")).ShouldBe((1, 1, 0));
        pages.Failures.ShouldBeEmpty();
    }
}
