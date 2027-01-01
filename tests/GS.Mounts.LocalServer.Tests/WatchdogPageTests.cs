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
using System.Reflection;
using System.Text.RegularExpressions;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.WebUI.Pages;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Core.Domain;
using GS.Mounts.LocalServer.Sessions;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI;
using GS.Mounts.WebUI.ViewModels;
using Microsoft.JSInterop;
using SlotSetup = GS.Mounts.LocalServer.Web.SlotSetup;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

#pragma warning disable BL0006 // The test renderer is a renderer.

/// <summary>The Client watchdog card of a slot's setup, and the line it adds to the state bar.</summary>
public sealed class WatchdogPageTests : IDisposable
{
    private readonly SessionHarness _h = new();

    public void Dispose() => _h.Dispose();

    private SlotSetup Setup => new(_h.Slots, _h.Settings, _h.Services.Drivers);

    private SlotSetupViewModel View() => new(Setup, 1);

    [Fact]
    public void The_defaults_are_shown()
    {
        var view = View();

        view.WatchdogOn.ShouldBeFalse();
        view.WatchdogTimeout.ShouldBe("10");
        view.WatchdogGone.ShouldBe("30");
        view.WatchdogAction.ShouldBe(GoneAction.Park);
        view.WatchdogWarn.ShouldBe("5");
        view.WatchdogUi.ShouldBeTrue();
        view.WatchdogProcesses.ShouldBeTrue();
    }

    [Fact]
    public void Phone_access_is_off_to_start_with_and_is_kept_when_saved()
    {
        var view = View();
        view.PhoneAccess.ShouldBeFalse();
        _h.Settings.GetSlot(1).PhoneAccess.ShouldBeFalse();

        view.PhoneAccess = true;
        view.Save().ShouldBeTrue(view.ErrorMessage);

        _h.Settings.GetSlot(1).PhoneAccess.ShouldBeTrue();
        View().PhoneAccess.ShouldBeTrue();
        _h.Settings.GetSlot(2).PhoneAccess.ShouldBeFalse();
    }

    [Fact]
    public void Saving_keeps_the_values()
    {
        var view = View();
        view.WatchdogOn = true;
        view.WatchdogTimeout = "20";
        view.WatchdogGone = "45";
        view.WatchdogAction = GoneAction.StopTracking;
        view.WatchdogWarn = "10";
        view.WatchdogUi = false;
        view.WatchdogProcesses = false;

        view.Save().ShouldBeTrue(view.ErrorMessage);

        _h.Settings.GetSlot(1).Watchdog.ShouldBe(new WatchdogSettings
        {
            On = true, MoveAxisTimeoutSeconds = 20, GoneMinutes = 45, GoneAction = GoneAction.StopTracking,
            WarnMinutes = 10, UiCountsAsPresence = false, WatchProcesses = false
        });
        View().WatchdogGone.ShouldBe("45");
    }

    [Fact]
    public void The_gone_time_can_be_turned_off_by_leaving_it_empty()
    {
        var view = View();
        view.WatchdogGone = "";

        view.Save().ShouldBeTrue(view.ErrorMessage);

        _h.Settings.GetSlot(1).Watchdog.GoneMinutes.ShouldBeNull();
        View().WatchdogGone.ShouldBe("");
    }

    [Theory]
    [InlineData("2", "30", "5", "MoveAxis")]
    [InlineData("10", "3", "0", "5 to 240")]
    [InlineData("10", "30", "30", "warning")]
    [InlineData("ten", "30", "5", "MoveAxis")]
    public void A_bad_number_is_refused_with_the_reason(string timeout, string gone, string warn, string mentions)
    {
        var view = View();
        view.WatchdogTimeout = timeout;
        view.WatchdogGone = gone;
        view.WatchdogWarn = warn;

        view.Save().ShouldBeFalse();

        view.ErrorMessage.ShouldNotBeNull().ShouldContain(mentions, Case.Insensitive);
        _h.Settings.GetSlot(1).Watchdog.ShouldBe(new WatchdogSettings());
    }

    // Left at the mount's own park position with none saved, it stops tracking instead. Default can always be named.
    [Fact]
    public async Task Park_can_be_picked_and_the_card_says_when_it_would_only_stop_tracking()
    {
        const string note = "data-watchdog=\"nopark\"";
        async Task<string> Card() => Regex.Match(await Page(), "<section id=\"watchdog\"[^>]*>(.*?)</section>",
            RegexOptions.Singleline).Groups[1].Value;

        var card = await Card();
        card.ShouldNotContain("value=\"Park\" disabled");
        card.ShouldContain(note);
        card.ShouldContain(">Default (90° / 90°)</option>");

        _h.Configure(1, s => s with { Watchdog = new WatchdogSettings { ParkName = "Default" } });
        (await Card()).ShouldNotContain(note);

        _h.Configure(1, s => s with
        {
            Park = new ParkSettings { Positions = [new ParkPosition("Roof", new AxisPosition(0, 60))] },
            Watchdog = new WatchdogSettings()
        });
        (await Card()).ShouldNotContain(note);
    }

    // The button on the Actions card and the box in Setup are one setting.
    [Fact]
    public async Task The_button_on_the_actions_card_switches_the_saved_setting_and_leaves_the_rest()
    {
        var others = new WatchdogSettings { GoneMinutes = 45, GoneAction = GoneAction.StopTracking, WarnMinutes = 10 };
        _h.Configure(1, s => s with { Watchdog = others });
        _h.Slots[1].Connect(1);
        var page = new MountDashboardViewModel(new SlotDirectory(_h.Slots, _h.Settings).Panel(1));
        page.Refresh();

        page.ToggleWatchdog();

        _h.Settings.GetSlot(1).Watchdog.ShouldBe(others with { On = true });
        View().WatchdogOn.ShouldBeTrue();
        Regex.Match(await Page("/mount/1"), "<button[^>]*class=\"watchdog-toggle on\"[^>]*>(.*?)</button>",
            RegexOptions.Singleline).Groups[1].Value.Trim().ShouldBe("Watchdog on");

        page.Refresh();
        page.ToggleWatchdog();

        _h.Settings.GetSlot(1).Watchdog.ShouldBe(others);
    }

    [Fact]
    public void Default_is_saved_by_its_name()
    {
        var view = View();
        view.WatchdogPark = "Default";

        view.Save().ShouldBeTrue(view.ErrorMessage);

        _h.Settings.GetSlot(1).Watchdog.ParkName.ShouldBe("Default");
        View().WatchdogPark.ShouldBe("Default");
    }

    [Theory]
    [InlineData(WatchdogState.Armed, WatchdogHold.None, 30, "Watchdog armed · parks after 30 min of quiet")]
    [InlineData(WatchdogState.NoClient, WatchdogHold.None, 0, "no client has called")]
    [InlineData(WatchdogState.Parked, WatchdogHold.None, 0, "the mount is parked")]
    [InlineData(WatchdogState.NotTracking, WatchdogHold.None, 0, "not tracking")]
    [InlineData(WatchdogState.Held, WatchdogHold.PecCapture, 0, "PEC capture")]
    [InlineData(WatchdogState.MovesOnly, WatchdogHold.None, 0, "MoveAxis")]
    [InlineData(WatchdogState.DidPark, WatchdogHold.None, 12, "parked the mount 12 min ago")]
    [InlineData(WatchdogState.DidStopTracking, WatchdogHold.None, 12, "stopped tracking 12 min ago")]
    [InlineData(WatchdogState.DidAlert, WatchdogHold.None, 12, "raised an alert 12 min ago")]
    [InlineData(WatchdogState.Failed, WatchdogHold.None, 12, "failed 12 min ago")]
    public async Task The_state_bar_says_what_the_watchdog_is_doing(WatchdogState state, WatchdogHold hold, int minutes, string says)
    {
        var drawn = await StateBar(new WatchdogLine([], null, GoneAction.Park, state, hold, minutes));

        drawn.ShouldContain("data-watchdog=\"state\"");
        drawn.ShouldContain(says);
    }

    [Theory]
    [InlineData(GoneAction.Park, "Watchdog armed · parks at ")]
    [InlineData(GoneAction.StopTracking, "Watchdog armed · stops tracking at ")]
    [InlineData(GoneAction.AlertOnly, "Watchdog armed · raises an alert at ")]
    public async Task Armed_and_quiet_the_state_bar_has_a_shield_and_the_time(GoneAction action, string says)
    {
        var at = new DateTime(2026, 12, 23, 20, 27, 0);

        var drawn = await StateBar(new WatchdogLine([], null, action, WatchdogState.Armed, Minutes: 30, ActsAt: at));

        drawn.ShouldContain("watchdog-armed");
        drawn.ShouldContain("icon shield");
        drawn.ShouldContain(says + at.ToString("t", CultureInfo.CurrentCulture));
    }

    // While its own park or stop runs, the bar says so, with the shield and no Keep going: only Stop ends a park.
    [Theory]
    [InlineData(GoneAction.Park, "Watchdog is parking the mount")]
    [InlineData(GoneAction.StopTracking, "Watchdog is stopping tracking")]
    [InlineData(GoneAction.AlertOnly, "Watchdog is raising an alert")]
    public async Task While_it_acts_the_state_bar_says_what_it_is_doing(GoneAction action, string says)
    {
        var drawn = await StateBar(new WatchdogLine([], null, action, WatchdogState.Acting));

        drawn.ShouldContain(says);
        drawn.ShouldContain("watchdog-armed");
        drawn.ShouldContain("icon shield");
        drawn.ShouldNotContain("watchdog-keep");
    }

    [Fact]
    public async Task Not_armed_the_state_bar_has_no_shield()
    {
        var drawn = await StateBar(new WatchdogLine([], null, GoneAction.Park, WatchdogState.NotTracking));

        drawn.ShouldNotContain("watchdog-armed");
        drawn.ShouldNotContain("icon shield");
    }

    [Theory]
    [InlineData(WatchdogState.Armed, true)]
    [InlineData(WatchdogState.Acting, true)]
    [InlineData(WatchdogState.NotTracking, false)]
    public async Task The_phone_has_the_shield_while_armed(WatchdogState state, bool shown)
    {
        var drawn = await PhoneBar(new WatchdogLine([], null, GoneAction.Park, state, Minutes: 30));

        drawn.Contains("data-watchdog=\"armed\"", StringComparison.Ordinal).ShouldBe(shown);
        drawn.Contains("icon shield", StringComparison.Ordinal).ShouldBe(shown);
    }

    [Fact]
    public async Task The_overview_has_a_shield_beside_a_mount_the_watchdog_is_armed_on()
    {
        _h.Configure(1, s => s with { Watchdog = new WatchdogSettings { On = true } });
        var telescope = new Com.Telescope1(new Com.ComContext(
            new Hosting.ServerLifetime(_h.Clock, false, () => false, () => null, () => { }),
            _h.Slots, _h.Monitor, _h.Settings, _h.Clock)) { Connected = true };
        (await Get("/")).ShouldNotContain("data-watchdog=\"shield\"");

        if (telescope.AtPark) telescope.Unpark();
        telescope.Tracking = true;
        var page = await Get("/");
        // Looked for over half a minute: the page shows it once the watchdog's own look has seen the mount tracking.
        for (var i = 0; i < 300 && !page.Contains("data-watchdog=\"shield\"", StringComparison.Ordinal); i++)
        {
            await Task.Delay(100);
            page = await Get("/");
        }

        page.ShouldContain("data-watchdog=\"shield\"");
        page.ShouldContain("Watchdog armed");
        GC.KeepAlive(telescope);
    }

    private async Task<string> Get(string path)
    {
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(port, new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor,
            new CircuitTracker(_h.Clock), setup: Setup);
        using var client = new HttpClient { BaseAddress = host.Address };
        return WebUtility.HtmlDecode(await client.GetStringAsync(path));
    }

    private async Task<string> StateBar(WatchdogLine line)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddLocalization();
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, NullLoggerFactory.Instance);
        var panel = new MountPanel(_h.Session(1), _h.Settings, new PulseHistory());
        var telescope = new Com.Telescope1(new Com.ComContext(
            new Hosting.ServerLifetime(_h.Clock, false, () => false, () => null, () => { }),
            _h.Slots, _h.Monitor, _h.Settings, _h.Clock)) { Connected = true };
        var snapshot = panel.Read().Snapshot.ShouldNotBeNull();
        var drawn = await renderer.Dispatcher.InvokeAsync(async () => (await renderer.RenderComponentAsync<MountStateBar>(
            ParameterView.FromDictionary(new Dictionary<string, object?>
            {
                ["Snapshot"] = snapshot, ["Watchdog"] = line
            }))).ToHtmlString());
        GC.KeepAlive(telescope);
        return WebUtility.HtmlDecode(drawn);
    }

    private async Task<string> Page(string address = "/mount/1/setup")
    {
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(port, new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor,
            new CircuitTracker(_h.Clock), setup: Setup);
        using var client = new HttpClient { BaseAddress = host.Address };
        return WebUtility.HtmlDecode(await client.GetStringAsync(address));
    }

    [Fact]
    public async Task The_state_line_names_the_clients_once_one_has_called()
    {
        _h.Configure(1, s => s with { Watchdog = new WatchdogSettings { On = true } });
        var telescope = new Com.Telescope1(new Com.ComContext(
            new Hosting.ServerLifetime(_h.Clock, false, () => false, () => null, () => { }),
            _h.Slots, _h.Monitor, _h.Settings, _h.Clock));
        var before = await Mount();
        before.ShouldNotContain("data-watchdog=\"clients\"");

        telescope.Connected = true;
        var page = await Mount();

        page.ShouldContain("data-watchdog=\"clients\"");
        page.ShouldContain("s ago");
        page.ShouldNotContain("data-watchdog=\"acting\"");
        GC.KeepAlive(telescope);
    }

    private async Task<string> Mount()
    {
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(port, new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor,
            new CircuitTracker(_h.Clock), setup: Setup);
        using var client = new HttpClient { BaseAddress = host.Address };
        return WebUtility.HtmlDecode(await client.GetStringAsync("/mount/1"));
    }

    [Fact]
    public void The_panel_reports_the_watchdog_line_while_connected_and_nothing_otherwise()
    {
        var panel = new MountPanel(_h.Session(1), _h.Settings, new PulseHistory());
        panel.Read().Watchdog.ShouldBeNull();
    }

    /// <summary>Notes what is asked of a panel, and passes it on.</summary>
    public class PanelCalls : DispatchProxy
    {
        public IMountPanel Inner { get; set; } = null!;
        public System.Collections.Concurrent.ConcurrentQueue<string> Asked { get; } = new();

        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            Asked.Enqueue(method!.Name);
            try
            {
                return method.Invoke(Inner, args);
            }
            catch (TargetInvocationException e) when (e.InnerException is { } inner)
            {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(inner).Throw();
                throw;
            }
        }
    }

    // The page's script: it does nothing, and gives back what the phone has kept.
    private sealed class Script : IJSRuntime
    {
        public Dictionary<string, string> Kept { get; } = [];

        public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args) =>
            identifier == "gsmHc.get" && args is [string key, ..] && Kept.TryGetValue(key, out var kept)
            && kept is T value
                ? ValueTask.FromResult(value)
                : ValueTask.FromResult(default(T)!);

        public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken token, object?[]? args) =>
            InvokeAsync<T>(identifier, args);
    }

    private sealed class Addresses : NavigationManager
    {
        public Addresses() => Initialize("http://192.168.1.20:5050/", "http://192.168.1.20:5050/hc/1");

        protected override void NavigateToCore(string uri, NavigationOptions options)
        {
        }
    }

    /// <summary>The server's list of mounts, which gives a phone the panel it is told to.</summary>
    public class PhoneDirectory : DispatchProxy
    {
        public ISlotDirectory Inner { get; set; } = null!;
        public IMountPanel Phone { get; set; } = null!;

        protected override object? Invoke(MethodInfo? method, object?[]? args) =>
            method!.Name == nameof(ISlotDirectory.PhonePanel) ? Phone : method.Invoke(Inner, args);
    }

    // A phone's pages of the mount, to be run as pages are: over the simulator, tracking, with a client connected and
    // the watchdog on. What the pages ask of the mount's panel is noted.
    private (TestRenderer Pages, PanelCalls Calls, ClientWatchdog Watchdog, Com.Telescope1 Telescope) Phone(
        Script script)
    {
        _h.Configure(1, s => s with { PhoneAccess = true, Watchdog = new WatchdogSettings { On = true } });
        // The phone's panel as the server makes it, with the log that a note of the hand control is written to.
        var real = new SlotDirectory(_h.Slots, _h.Settings, monitor: _h.Monitor);
        var panel = DispatchProxy.Create<IMountPanel, PanelCalls>();
        var calls = (PanelCalls)(object)panel;
        calls.Inner = real.PhonePanel(1);
        // The phone connected to the mount some time ago, before the program did: a connected mount is what its
        // pages have most to do for.
        calls.Inner.Connect();
        var telescope = new Com.Telescope1(new Com.ComContext(
            new Hosting.ServerLifetime(_h.Clock, false, () => false, () => null, () => { }),
            _h.Slots, _h.Monitor, _h.Settings, _h.Clock)) { Connected = true };
        if (telescope.AtPark) telescope.Unpark();
        telescope.Tracking = true;
        calls.Inner.Read().Snapshot.ShouldNotBeNull();
        var watchdog = _h.Session(1).Watchdog.ShouldNotBeNull();
        watchdog.LastUiTouch.ShouldBe(0);
        var directory = DispatchProxy.Create<ISlotDirectory, PhoneDirectory>();
        ((PhoneDirectory)(object)directory).Inner = real;
        ((PhoneDirectory)(object)directory).Phone = panel;
        var pages = new TestRenderer(new ServiceCollection().AddLogging().AddLocalization()
            .AddSingleton<IJSRuntime>(script).AddSingleton<NavigationManager>(new Addresses()).AddSingleton(directory)
            .AddSingleton<ISettingsService>(_h.Settings)
            .AddSingleton(new CircuitOrigin { FromNetwork = true, Address = "192.168.1.77", Device = "iPhone" })
            .AddSingleton<ConnectionWatch>().BuildServiceProvider());
        return (pages, calls, watchdog, telescope);
    }

    private static Task Open(TestRenderer pages, Type page) => pages.Show(builder =>
    {
        builder.OpenComponent(0, page);
        builder.AddComponentParameter(1, "Slot", 1);
        builder.CloseComponent();
    });

    // A page draws itself again four times a second: what is waited for is on it soon, or on a busy computer later.
    private static async Task Drawn(
        TestRenderer pages, Func<IReadOnlyList<TestRenderer.Element>, bool> seen, string what)
    {
        for (var i = 0; i < 600; i++)
        {
            if (seen((await pages.Read()).Elements)) return;
            await Task.Delay(50);
        }
        pages.Failures.ShouldBeEmpty();
        throw new TimeoutException($"Waited for {what}: {WebUtility.HtmlDecode((await pages.Read()).Html)}");
    }

    // A page that renews the wait by itself would hold off a park for as long as it was left open. Each of the phone's
    // pages of a mount is opened here as a page is, over a real mount and its watchdog, and left to its own timer.
    [Theory]
    [InlineData(typeof(HcMount))]
    [InlineData(typeof(HcActions))]
    [InlineData(typeof(HcGauges))]
    [InlineData(typeof(HcSettings))]
    public async Task A_phone_page_left_open_is_not_someone_there(Type page)
    {
        var (pages, calls, watchdog, telescope) = Phone(new Script());
        using var closing = pages;

        await Open(pages, page);
        // The page's timer reads the mount once each time it comes round: five more reads are four whole rounds.
        int Reads() => calls.Asked.Count(name => name == nameof(IMountPanel.Read));
        var from = Reads();
        SessionHarness.Until(() => Reads() >= from + 5, "the page's timer to come round");

        pages.Failures.ShouldBeEmpty();
        calls.Asked.ShouldNotContain(nameof(IMountPanel.KeepGoing));
        watchdog.LastUiTouch.ShouldBe(0, ByItself(calls));
        watchdog.LastSetGoing.ShouldBe(0);
        GC.KeepAlive(telescope);
    }

    private static string ByItself(PanelCalls calls) =>
        $"something the page does by itself counted as its use: {string.Join(", ", calls.Asked.Distinct())}";

    private static bool PadCanBePressed(IReadOnlyList<TestRenderer.Element> page) =>
        page.Where(e => e["data-axis"] is not null).ToList() is { Count: 4 } pad
        && pad.All(b => !b.Attributes.ContainsKey("disabled"));

    private static TestRenderer.Element? RateShown(IReadOnlyList<TestRenderer.Element> page) =>
        page.FirstOrDefault(e => e.Name == "option" && e.Attributes.ContainsKey("selected"));

    // The hand control sets the rate it shows as it opens, and again each time its timer has read the mount. Its own
    // SetRate does that, and once noted each as someone's choice. Here the page is run as a page is. It opens with a
    // rate kept on the phone that is not the one it starts with; then the mount's rates are changed in the setup while
    // it is open, so that the rate it shows is another one. Both times the rate it sets is a new one, and neither is
    // anyone's use of the page.
    [Fact]
    public async Task The_rate_the_hand_control_sets_by_itself_is_not_someone_there()
    {
        var script = new Script();
        script.Kept["gs-hc-rate-n-1"] = "3";
        var (pages, calls, watchdog, telescope) = Phone(script);
        using var closing = pages;

        await Open(pages, typeof(HcMount));
        // The pad can be pressed only once the page has set its rate.
        await Drawn(pages, all => PadCanBePressed(all) && RateShown(all)?["value"] == "3",
            "the page to open at the rate kept");
        watchdog.LastUiTouch.ShouldBe(0, "the rate the page set as it opened counted as its use");

        // Rate 3 is another rate now, and the one it was is still in the list, as rate 4.
        _h.Settings.UpdateSlot(1, s => s with { MoveRates = [0.004, 0.01, 0.02, 0.03, 0.1, 0.25, 0.5, 1, 2, 3] });
        // The page shows it only when its timer has read the mount and set the rate again.
        await Drawn(pages, all => RateShown(all)?.Inner.Contains("0.02°/s", StringComparison.Ordinal) == true,
            "the page to show the changed rate");
        // The script's heartbeat, with no button held.
        var hand = await pages.Find<HcMount>();
        await pages.Dispatcher.InvokeAsync(() => hand.Heartbeat(1));

        watchdog.LastUiTouch.ShouldBe(0, ByItself(calls));
        watchdog.LastSetGoing.ShouldBe(0);
        calls.Asked.ShouldNotContain(nameof(IMountPanel.NoteHandSpeed));
        calls.Asked.ShouldNotContain(nameof(IMountPanel.KeepGoing));

        // A rate someone picks is a use of the page.
        await pages.Press(all => all.Single(e => e.Name == "select" && e.Is("hc-rate-list")), "onchange",
            new ChangeEventArgs { Value = "1" });

        calls.Asked.ShouldContain(nameof(IMountPanel.NoteHandSpeed));
        watchdog.LastUiTouch.ShouldBeGreaterThan(0);
        pages.Failures.ShouldBeEmpty();
        GC.KeepAlive(telescope);
    }

    // What the timer of a phone page does, each time it comes round. The test below holds the pages to this.
    private static readonly string[] TimerDoes =
        ["InvokeAsync", "Allowed", "Navigation.NavigateTo", "_view?.Refresh", "SetRate", "_session?.Update", "StateHasChanged"];

    // The timers of the phone's pages do nothing but what they do in the two tests above, where the pages are run. One
    // that is given something more to do fails here, to be seen to there: something that counts only now and then, as
    // the hand control's setting of its rate did, may not have its moment while a page is merely left open.
    [Theory]
    [InlineData("HcMount.razor")]
    [InlineData("HcActions.razor")]
    [InlineData("HcGauges.razor")]
    [InlineData("HcSettings.razor")]
    public void The_timer_of_a_phone_page_does_only_what_is_known_not_to_count(string page)
    {
        var source = File.ReadAllText(Path.Combine(Repository.Root, "src", "GS.Mounts.WebUI", "Pages", page));
        var timers = System.Text.RegularExpressions.Regex.Matches(source, "new PeriodicTimer\\(");
        timers.Count.ShouldBe(1, "a second timer is not looked at here");
        var from = source.IndexOf("WaitForNextTickAsync(closed))", timers[0].Index, StringComparison.Ordinal);
        from.ShouldBeGreaterThan(0);
        var to = source.IndexOf("catch (OperationCanceledException)", from, StringComparison.Ordinal);
        var body = string.Join("\n", source[from..to].Split('\n').Where(line => !line.TrimStart().StartsWith("//", StringComparison.Ordinal)));

        var does = System.Text.RegularExpressions.Regex.Matches(body, @"([A-Za-z_][A-Za-z0-9_.?]*)\(")
            .Select(call => call.Groups[1].Value).Where(name => name is not ("WaitForNextTickAsync" or "if")).Distinct();

        does.ShouldBeSubsetOf(TimerDoes);
        // A rate set as chosen is noted as someone's choice, which counts.
        body.ShouldNotContain("chosen");
        does.ShouldContain("_view?.Refresh");
    }

    [Theory]
    [InlineData(252, true)]
    [InlineData(null, false)]
    public async Task The_phone_shows_the_countdown_with_Keep_going(int? actingIn, bool shown)
    {
        var drawn = await PhoneBar(new WatchdogLine([], actingIn, GoneAction.Park));

        drawn.Contains("class=\"watchdog-keep\"", StringComparison.Ordinal).ShouldBe(shown);
        drawn.Contains("Parking in 4:12", StringComparison.Ordinal).ShouldBe(shown);
    }

    private async Task<string> PhoneBar(WatchdogLine line)
    {
        var panel = DispatchProxy.Create<IMountPanel, Warned>();
        ((Warned)(object)panel).State = new SlotDirectory(_h.Slots, _h.Settings).Panel(1).Read()
            with { Watchdog = line };
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddLocalization();
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, NullLoggerFactory.Instance);

        var drawn = await renderer.Dispatcher.InvokeAsync(async () => (await renderer.RenderComponentAsync<HcStatusBar>(
            ParameterView.FromDictionary(new Dictionary<string, object?> { ["View"] = new MountDashboardViewModel(panel) }))).ToHtmlString());
        return WebUtility.HtmlDecode(drawn);
    }

    /// <summary>A panel that reads as it is told to and does nothing else.</summary>
    public class Warned : DispatchProxy
    {
        public MountPanelState State { get; set; } = default!;

        protected override object? Invoke(MethodInfo? method, object?[]? args) =>
            method?.Name == nameof(IMountPanel.Read) ? State
            : method?.ReturnType is { IsValueType: true } type && type != typeof(void) ? Activator.CreateInstance(type) : null;
    }

    [Fact]
    public void Keep_going_counts_as_web_ui_activity()
    {
        _h.Configure(1, s => s with { Watchdog = new WatchdogSettings { On = true } });
        var telescope = new Com.Telescope1(new Com.ComContext(
            new Hosting.ServerLifetime(_h.Clock, false, () => false, () => null, () => { }),
            _h.Slots, _h.Monitor, _h.Settings, _h.Clock));
        telescope.Connected = true;
        var panel = new MountPanel(_h.Session(1), _h.Settings, new PulseHistory());
        var watchdog = _h.Session(1).Watchdog.ShouldNotBeNull();
        watchdog.LastUiTouch.ShouldBe(0);

        panel.KeepGoing();

        watchdog.LastUiTouch.ShouldBeGreaterThan(0);
        var line = panel.Read().Watchdog.ShouldNotBeNull();
        line.Clients.ShouldNotBeEmpty();
        line.ActingInSeconds.ShouldBeNull();
        GC.KeepAlive(telescope);
    }

    // Only a command that sets the mount going is told to the watchdog as that: reading the page, a stop and
    // tracking turned off are not.
    [Fact]
    public void The_panel_tells_the_watchdog_of_a_command_that_sets_the_mount_going()
    {
        _h.Configure(1, s => s with { Watchdog = new WatchdogSettings { On = true, UiCountsAsPresence = false } });
        var telescope = new Com.Telescope1(new Com.ComContext(
            new Hosting.ServerLifetime(_h.Clock, false, () => false, () => null, () => { }),
            _h.Slots, _h.Monitor, _h.Settings, _h.Clock));
        telescope.Connected = true;
        if (telescope.AtPark) telescope.Unpark();
        var panel = new MountPanel(_h.Session(1), _h.Settings, new PulseHistory());
        var watchdog = _h.Session(1).Watchdog.ShouldNotBeNull();

        // The stamp is read before the sleep, which only sees to it that the next command's is a later one: a slow
        // computer lengthens it, and nothing is held to an upper limit. Each command stamps before it returns.
        long Told()
        {
            var at = watchdog.LastSetGoing;
            Thread.Sleep(2);
            return at;
        }

        panel.Read();
        panel.SetTracking(false);
        panel.MoveAxis(Axis.Axis1, 0);
        panel.Abort();
        panel.KeepGoing();
        Told().ShouldBe(0);

        panel.SetTracking(true);
        var tracking = Told();
        tracking.ShouldBeGreaterThan(0);

        panel.MoveAxis(Axis.Axis1, 0.5);
        var moving = Told();
        moving.ShouldBeGreaterThan(tracking);
        panel.MoveAxis(Axis.Axis1, 0);
        Told().ShouldBe(moving);

        panel.Slew(new EquatorialCoordinates((panel.Read().Snapshot!.SiderealTimeHours + 1) % 24, 40));
        var slewing = Told();
        slewing.ShouldBeGreaterThan(moving);
        panel.Abort();
        panel.Read();
        Told().ShouldBe(slewing);
        GC.KeepAlive(telescope);
    }

    // An unpark sets the mount going, and so do a flip and Find home, which are slews. A park does not.
    [Fact]
    [Trait("Category", "Slow")]
    public void The_panel_tells_the_watchdog_of_an_unpark_a_flip_and_Find_home()
    {
        // The limits are those a flip can be made within, an hour from the meridian.
        _h.Configure(1, s => s with
        {
            Limits = new LimitSettings(-90, 45, 45),
            Watchdog = new WatchdogSettings { On = true, UiCountsAsPresence = false }
        });
        var telescope = new Com.Telescope1(new Com.ComContext(
            new Hosting.ServerLifetime(_h.Clock, false, () => false, () => null, () => { }),
            _h.Slots, _h.Monitor, _h.Settings, _h.Clock));
        telescope.Connected = true;
        var panel = new MountPanel(_h.Session(1), _h.Settings, new PulseHistory());
        var watchdog = _h.Session(1).Watchdog.ShouldNotBeNull();

        // The stamp is read before the sleep, which only sees to it that the next command's is a later one: a slow
        // computer lengthens it, and nothing is held to an upper limit. Each command stamps before it returns.
        long Told()
        {
            var at = watchdog.LastSetGoing;
            Thread.Sleep(2);
            return at;
        }

        void Stopped() =>
            SessionHarness.Until(() => panel.Read().Snapshot is { Slew: SlewState.None }, "the mount to stop", 120);

        if (!telescope.AtPark)
        {
            panel.Park();
            SessionHarness.Until(() => panel.Read().Snapshot is { AtPark: true }, "the park", 120);
        }
        Told().ShouldBe(0);

        panel.Unpark();
        var unparked = Told();
        unparked.ShouldBeGreaterThan(0);

        telescope.Tracking = true;
        telescope.SlewToCoordinates((telescope.SiderealTime + 1) % 24, 40);
        SessionHarness.Until(
            () => panel.Read() is { Snapshot.Slew: SlewState.None, FlipAvailable: true }, "the flip zone", 120);
        Told().ShouldBe(unparked);

        panel.FlipSideOfPier();
        var flipping = Told();
        flipping.ShouldBeGreaterThan(unparked);
        panel.Abort();
        Stopped();

        panel.FindHome();
        var homing = Told();
        homing.ShouldBeGreaterThan(flipping);
        panel.Abort();
        Stopped();

        panel.Park();
        SessionHarness.Until(() => panel.Read().Snapshot is { AtPark: true }, "the park", 120);
        Told().ShouldBe(homing);
        GC.KeepAlive(telescope);
    }
}
