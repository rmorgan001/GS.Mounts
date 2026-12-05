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
using GS.Mounts.WebUI.Layout;
using GS.Mounts.WebUI.Pages;
using GS.Mounts.WebUI.ViewModels;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

#pragma warning disable BL0006 // The test renderer is a renderer.

/// <summary>Switching the parts of a mount's page on and off (docs/specs/panel-switches.md).</summary>
public sealed class PanelSwitchTests : IDisposable
{
    private sealed class Storage : IPanelStorage
    {
        public Dictionary<(int Slot, string Panel), bool> Kept { get; } = [];
        public bool Narrow { get; set; }
        public bool Broken { get; set; }

        public Task<StoredPanels> Read(int slot, IReadOnlyList<string> panels) => Broken
            ? throw new JSException("no storage")
            : Task.FromResult(new StoredPanels(
                Kept.Where(k => k.Key.Slot == slot).ToDictionary(k => k.Key.Panel, k => k.Value), Narrow));

        public Task Write(int slot, string panel, bool shown)
        {
            if (Broken) throw new JSException("no storage");
            Kept[(slot, panel)] = shown;
            return Task.CompletedTask;
        }
    }

    // What a card goes through.
    private sealed class Probe : ComponentBase, IDisposable
    {
        public sealed class Counts
        {
            public int Made, Disposed, Updated;
        }

        [Parameter] public Counts Count { get; set; } = null!;
        [Parameter] public int Value { get; set; }

        protected override void OnInitialized() => Count.Made++;
        protected override void OnParametersSet() => Count.Updated++;
        public void Dispose() => Count.Disposed++;
    }

    private sealed class Module(List<string> calls) : IJSObjectReference
    {
        public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args)
        {
            lock (calls) calls.Add(identifier);
            object? answer = typeof(T) == typeof(IJSObjectReference) ? new Module(calls)
                : typeof(T) == typeof(string) ? "" : default(T);
            return ValueTask.FromResult((T)answer!);
        }

        public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken token, object?[]? args) =>
            InvokeAsync<T>(identifier, args);

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class Browser(List<string> calls) : IJSRuntime
    {
        public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args) =>
            new Module(calls).InvokeAsync<T>(identifier, args);

        public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken token, object?[]? args) =>
            InvokeAsync<T>(identifier, args);
    }

    private readonly SessionHarness _h = new();
    private readonly Storage _storage = new();
    private readonly List<string> _calls = [];
    private readonly TestRenderer _renderer;

    public PanelSwitchTests() => _renderer = new TestRenderer(new ServiceCollection().AddLogging().AddLocalization()
        .AddSingleton<IJSRuntime>(new Browser(_calls)).BuildServiceProvider());

    public void Dispose()
    {
        _renderer.Dispose();
        _h.Dispose();
    }

    private async Task<PanelLayout> Layout(int slot = 1)
    {
        var layout = new PanelLayout(_storage);
        await layout.Load(slot);
        return layout;
    }

    private static RenderFragment Panel(
        PanelLayout layout, string id, RenderFragment content, bool always = false,
        EventCallback removed = default) => builder =>
    {
        builder.OpenComponent<CascadingValue<PanelLayout>>(0);
        builder.AddComponentParameter(1, "Value", layout);
        builder.AddComponentParameter(2, "ChildContent", (RenderFragment)(inner =>
        {
            inner.OpenComponent<SwitchablePanel>(0);
            inner.AddComponentParameter(1, nameof(SwitchablePanel.PanelId), id);
            inner.AddComponentParameter(2, nameof(SwitchablePanel.ChildContent), content);
            inner.AddComponentParameter(3, nameof(SwitchablePanel.Always), always);
            inner.AddComponentParameter(4, nameof(SwitchablePanel.OnRemoved), removed);
            inner.CloseComponent();
        }));
        builder.CloseComponent();
    };

    private static RenderFragment Child(Probe.Counts counts, int value = 0) => builder =>
    {
        builder.OpenComponent<Probe>(0);
        builder.AddComponentParameter(1, nameof(Probe.Count), counts);
        builder.AddComponentParameter(2, nameof(Probe.Value), value);
        builder.CloseComponent();
    };

    private Task Toggle(PanelLayout layout, string id) => _renderer.Dispatcher.InvokeAsync(() => layout.Toggle(id));

    private async Task Settle()
    {
        for (var i = 0; i < 20; i++) await _renderer.Dispatcher.InvokeAsync(Task.Yield);
        _renderer.Failures.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_panel_switched_off_is_taken_away_and_switching_it_on_makes_it_again()
    {
        var layout = await Layout();
        var counts = new Probe.Counts();
        await _renderer.Show(Panel(layout, "gauges", Child(counts)));
        (counts.Made, counts.Disposed).ShouldBe((1, 0));

        await Toggle(layout, "gauges");
        await Settle();
        (counts.Made, counts.Disposed).ShouldBe((1, 1));
        var updated = counts.Updated;
        for (var i = 1; i < 6; i++) await _renderer.Show(Panel(layout, "gauges", Child(counts, i)));
        await Settle();
        counts.Updated.ShouldBe(updated, "what is off is given nothing new");

        await Toggle(layout, "gauges");
        await Settle();

        (counts.Made, counts.Disposed).ShouldBe((2, 1));
    }

    [Fact]
    public async Task Switching_the_3D_model_off_disposes_its_viewer_and_on_makes_another()
    {
        var layout = await Layout();
        _h.Configure(1);
        var view = new MountDashboardViewModel(new MountPanel(_h.Slots[1], _h.Settings, new PulseHistory()));
        view.Refresh();
        RenderFragment card = builder =>
        {
            builder.OpenComponent<Model3DCard>(0);
            builder.AddComponentParameter(1, "Slot", 1);
            builder.AddComponentParameter(2, "View", view);
            builder.CloseComponent();
        };
        int Count(string call)
        {
            lock (_calls) return _calls.Count(c => c == call);
        }
        await _renderer.Show(Panel(layout, "model3d", card));
        SessionHarness.Until(() => Count("create") == 1, "the viewer");

        await Toggle(layout, "model3d");
        SessionHarness.Until(() => Count("dispose") == 1, "the viewer's end");
        await Toggle(layout, "model3d");

        SessionHarness.Until(() => Count("create") == 2, "the second viewer");
        _renderer.Failures.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("telemetry")]
    [InlineData("charts")]
    [InlineData("snap")]
    [InlineData("statistics")]
    public async Task Only_the_Main_tab_s_four_cards_can_be_switched_off(string panel)
    {
        _storage.Kept[(1, panel)] = false;
        var layout = await Layout();
        layout.IsShown(panel).ShouldBeTrue("whatever the browser says");

        await layout.Toggle(panel);

        layout.IsShown(panel).ShouldBeTrue();
        PanelLayout.Panels.ShouldBe(["actions", "hand", "gauges", "model3d"]);
    }

    // So that what the hand control's buttons set moving can be stopped as they go.
    [Fact]
    public async Task Switching_a_panel_off_is_told_once_to_whoever_asks()
    {
        var layout = await Layout();
        var told = 0;
        var removed = EventCallback.Factory.Create(this, () => told++);
        RenderFragment Hand() => Panel(layout, "hand", _ => { }, removed: removed);
        await _renderer.Show(Hand());
        await Settle();
        told.ShouldBe(0);

        await Toggle(layout, "hand");
        await Settle();
        await _renderer.Show(Hand());
        await Settle();
        told.ShouldBe(1);

        await Toggle(layout, "hand");
        await Settle();
        told.ShouldBe(1);
    }

    // As on the 3D model's own tab, where there is no switch.
    [Fact]
    public async Task A_panel_shown_always_stays_though_switched_off()
    {
        var layout = await Layout();
        var counts = new Probe.Counts();
        await layout.Toggle("model3d");
        await _renderer.Show(Panel(layout, "model3d", Child(counts)));
        counts.Made.ShouldBe(0);

        await _renderer.Show(Panel(layout, "model3d", Child(counts), always: true));
        await Settle();

        (counts.Made, counts.Disposed).ShouldBe((1, 0));
    }

    [Fact]
    public async Task Each_slot_keeps_its_own_choices()
    {
        var one = await Layout(1);
        await one.Toggle("gauges");

        (await Layout(1)).IsShown("gauges").ShouldBeFalse();
        (await Layout(2)).IsShown("gauges").ShouldBeTrue();
        await one.Toggle("gauges");
        (await Layout(1)).IsShown("gauges").ShouldBeTrue();
    }

    [Fact]
    public async Task Everything_starts_on_but_the_3D_model_on_a_narrow_window()
    {
        var wide = await Layout();
        PanelLayout.Panels.ShouldAllBe(id => wide.IsShown(id));

        _storage.Narrow = true;
        var narrow = await Layout();

        PanelLayout.Panels.Where(id => !narrow.IsShown(id)).ShouldBe(["model3d"]);
        await narrow.Toggle("model3d");
        (await Layout()).IsShown("model3d").ShouldBeTrue("the owner's choice outlasts the narrow window");
    }

    [Fact]
    public async Task Storage_that_fails_leaves_the_defaults_and_switching_still_works()
    {
        _storage.Broken = true;
        var layout = await Layout();
        layout.IsShown("gauges").ShouldBeTrue();

        await layout.Toggle("gauges");

        layout.IsShown("gauges").ShouldBeFalse();
    }

    private async Task<string> Page(string path)
    {
        _h.Configure(1);
        _h.Slots[1].Connect(MountPanel.Client);
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(
            port, new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock));
        using var client = new HttpClient { BaseAddress = host.Address };
        return WebUtility.HtmlDecode(await client.GetStringAsync(path));
    }

    [Fact]
    public async Task The_Main_tab_has_the_four_switches_above_its_cards()
    {
        var page = await Page("/mount/1");

        var bar = Regex.Match(page, "<div class=\"panel-bar\".*?</div>", RegexOptions.Singleline).Value;
        var buttons = Regex.Matches(bar, "<button[^>]*data-panel=\"(\\w+)\"[^>]*aria-pressed=\"(\\w+)\"");
        buttons.Select(b => b.Groups[1].Value).ShouldBe(["actions", "hand", "gauges", "model3d"]);
        buttons.ShouldAllBe(b => b.Groups[2].Value == "true");
        // The four switches, and the button that puts the card order back.
        Regex.Matches(bar, "<button").Count.ShouldBe(5);
        bar.ShouldContain("Hand control");
        bar.ShouldContain("\u2713");
        var at = page.IndexOf("class=\"panel-bar\"", StringComparison.Ordinal);
        at.ShouldBeGreaterThan(page.IndexOf("class=\"mount-tabs\"", StringComparison.Ordinal));
        at.ShouldBeLessThan(page.IndexOf("class=\"card-actions", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("/mount/1?tab=charts")]
    [InlineData("/mount/1?tab=snap")]
    [InlineData("/mount/1?tab=model")]
    [InlineData("/mount/1?tab=stats")]
    public async Task No_other_tab_has_the_bar(string path) => (await Page(path)).ShouldNotContain("panel-bar");

    [Fact]
    public async Task The_setup_page_has_no_bar() =>
        (await Page("/mount/1/setup")).ShouldNotContain("panel-bar");
}
