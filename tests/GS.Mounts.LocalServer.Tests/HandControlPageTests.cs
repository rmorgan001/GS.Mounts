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
using System.Reflection;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Domain;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI;
using GS.Mounts.WebUI.Pages;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Microsoft.JSInterop;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

#pragma warning disable BL0006 // The test renderer is a renderer.

/// <summary>
/// The phone's pages, run as a page is and over the simulator: drawn, their buttons pressed and what the page's script
/// calls called, and then read as they stand. What they do is tested here, not how their source reads.
/// </summary>
public sealed class HandControlPageTests : IDisposable
{
    private sealed class Secrets : ISecretStore
    {
        private readonly Dictionary<string, string> _all = [];
        public string? Get(string name) => _all.GetValueOrDefault(name);
        public void Set(string name, string? value)
        {
            if (string.IsNullOrEmpty(value)) _all.Remove(name);
            else _all[name] = value;
        }
        public IReadOnlyCollection<string> Names => [.. _all.Keys];
        public string? Problem => null;
    }

    // The page's script: what it is asked to do is kept, and what it has stored is given back.
    private sealed class Script : IJSRuntime
    {
        public ConcurrentQueue<string> Calls { get; } = new();
        public ConcurrentDictionary<string, string> Stored { get; } = new();

        public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args)
        {
            Calls.Enqueue(identifier);
            if (identifier == "gsmHc.get" && args is [string key, ..] && Stored.TryGetValue(key, out var kept) && kept is T value)
                return ValueTask.FromResult(value);
            return ValueTask.FromResult(default(T)!);
        }

        public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken token, object?[]? args) => InvokeAsync<T>(identifier, args);
    }

    private sealed class Addresses : NavigationManager
    {
        public ConcurrentQueue<(string To, bool Reload)> Went { get; } = new();
        public Addresses() => Initialize("http://192.168.1.20:5050/", "http://192.168.1.20:5050/hc/1");
        protected override void NavigateToCore(string uri, NavigationOptions options) => Went.Enqueue((uri, options.ForceLoad));
    }

    /// <summary>The mount's panel with some of its commands held up, refused or kept count of.</summary>
    public class Wrapped : DispatchProxy
    {
        public object Inner { get; set; } = null!;
        public ConcurrentQueue<string> Calls { get; } = new();
        public ConcurrentDictionary<string, ManualResetEventSlim> Held { get; } = new();
        public ConcurrentDictionary<string, Exception> Refused { get; } = new();
        public ConcurrentDictionary<string, Func<object?[]?, object?>> Instead { get; } = new();

        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            var name = method!.Name;
            Calls.Enqueue(args is [bool flag] ? $"{name}({flag})" : name);
            // Until the test lets it go, which the end of every test does.
            if (Held.TryGetValue(name, out var gate)) gate.Wait();
            if (Refused.TryGetValue(name, out var refusal)) throw refusal;
            if (Instead.TryGetValue(name, out var instead)) return instead(args);
            try
            {
                return method.Invoke(Inner, args);
            }
            catch (TargetInvocationException e) when (e.InnerException is not null)
            {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(e.InnerException).Throw();
                throw;
            }
        }
    }

    private readonly SessionHarness _h = new();
    private readonly RecordingMonitor _log = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 24, 21, 0, 0, TimeSpan.Zero));
    private readonly AccessPin _pin;
    private readonly Script _script = new();
    private readonly Addresses _addresses = new();
    private readonly CircuitOrigin _origin;
    private readonly Wrapped _panel;
    private readonly TestRenderer _page;

    public HandControlPageTests()
    {
        _pin = new AccessPin(new Secrets(), _time);
        _pin.Set("123");
        _h.Configure(1, s => s with
        {
            PhoneAccess = true,
            Park = s.Park with { Positions = [new ParkPosition("Cover", new AxisPosition(10, 20)), new ParkPosition("Flat", new AxisPosition(45, 80))] }
        });
        // A phone, let in by the PIN as it is now.
        _origin = new CircuitOrigin { FromNetwork = true, Address = "192.168.1.77", Device = "iPhone", Pin = _pin, PinStamp = _pin.Stamp };
        var real = new SlotDirectory(_h.Slots, _h.Settings, monitor: _log);
        var panel = DispatchProxy.Create<IMountPanel, Wrapped>();
        _panel = (Wrapped)(object)panel;
        _panel.Inner = real.PhonePanel(1);
        var directory = DispatchProxy.Create<ISlotDirectory, Wrapped>();
        var wrapped = (Wrapped)(object)directory;
        wrapped.Inner = real;
        wrapped.Instead[nameof(ISlotDirectory.PhonePanel)] = _ => panel;
        _page = new TestRenderer(new ServiceCollection().AddLogging().AddLocalization()
            .AddSingleton<IJSRuntime>(_script).AddSingleton<NavigationManager>(_addresses).AddSingleton(directory)
            .AddSingleton<ISettingsService>(_h.Settings).AddSingleton<TimeProvider>(_time).AddSingleton(_origin)
            .AddSingleton<ConnectionWatch>().BuildServiceProvider());
    }

    public void Dispose()
    {
        foreach (var gate in _panel.Held.Values) gate.Set();
        _page.Dispose();
        _h.Dispose();
    }

    private IMountPanel Real => (IMountPanel)_panel.Inner;

    private void Connect(bool tracking = false)
    {
        Real.Connect();
        if (tracking) Real.SetTracking(true);
    }

    private async Task<T> Open<T>() where T : IComponent
    {
        await _page.Show(builder =>
        {
            builder.OpenComponent<T>(0);
            if (typeof(T) != typeof(HcSlots)) builder.AddComponentParameter(1, "Slot", 1);
            builder.CloseComponent();
        });
        return await _page.Find<T>();
    }

    private async Task<IReadOnlyList<TestRenderer.Element>> Elements() => (await _page.Read()).Elements;

    private async Task<string> Html() => System.Net.WebUtility.HtmlDecode((await _page.Read()).Html);

    // The page draws itself again four times a second: what is waited for is on it soon, or on a busy computer later.
    private async Task Until(Func<IReadOnlyList<TestRenderer.Element>, bool> seen, string what)
    {
        for (var i = 0; i < 600; i++)
        {
            if (seen(await Elements())) return;
            await Task.Delay(50);
        }
        _page.Failures.ShouldBeEmpty();
        throw new TimeoutException($"Waited for {what}: {await Html()}");
    }

    // Done on the page's own thread, as a call from its script is.
    private Task Call(Func<Task> act) => _page.Dispatcher.InvokeAsync(act);

    private Task Call(Action act) => _page.Dispatcher.InvokeAsync(act);

    private Task PressTracking() =>
        _page.Press(all => all.First(e => e.Name == "button" && e["title"] == "Tracking"));

    // In time: a page that is held up by a command does not answer. Asked from another thread, since the page's own
    // would do the work there and then, and the wait would be the test's. A command held up is held until the test lets
    // it go, so a page held up by it never answers: how long is allowed is only for how busy the computer may be.
    private static async Task Promptly(Func<Task> act, string what)
    {
        var task = Task.Run(act);
        (await Task.WhenAny(task, Task.Delay(TimeSpan.FromSeconds(30)))).ShouldBe(task, $"{what} was held up");
        await task;
    }

    private static bool Pad(IReadOnlyList<TestRenderer.Element> page, bool usable) =>
        page.Where(e => e["data-axis"] is not null).ToList() is { Count: 4 } pad && pad.All(b => b.Attributes.ContainsKey("disabled") != usable);

    private IEnumerable<string> Clicks => _log.Records.Where(r => r.Device == MonitorDevice.Ui).Select(r => r.Method + " " + r.Message);

    private Task ChangePin() => Call(() => _pin.Set("456"));

    // The phone enters the new PIN, and its pages are let in as they were.
    private Task EnterNewPin() => Call(() => _origin.PinStamp = _pin.Stamp);

    // A command that is refused is refused before it is handed to another thread, and one that is given arrives from
    // that thread in its own time: no wait shows that nothing is on its way. What shows it is a command given
    // afterwards by the same way and seen to arrive, with the refused one not among what arrived before it. This says,
    // where a page is asked, which asking it is; it goes with the work to the other thread, so that the panel can tell
    // two calls of one name apart.
    private static readonly AsyncLocal<string?> Asking = new();

    // ---- The pad waits for its rate (the earlier review's 4) --------------------------------------------------

    [Fact]
    public async Task The_pad_cannot_be_pressed_until_the_rate_chosen_on_this_phone_has_been_read()
    {
        Connect();
        // The script is slow to say what rate was kept.
        var asked = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var slow = new SlowRate(_script, asked.Task);
        using var page = new TestRenderer(new ServiceCollection().AddLogging().AddLocalization()
            .AddSingleton<IJSRuntime>(slow).AddSingleton<NavigationManager>(_addresses)
            .AddSingleton<ISlotDirectory>(new SlotDirectory(_h.Slots, _h.Settings))
            .AddSingleton<ISettingsService>(_h.Settings).AddSingleton(_origin).AddSingleton<ConnectionWatch>().BuildServiceProvider());
        await page.Show(builder =>
        {
            builder.OpenComponent<HcMount>(0);
            builder.AddComponentParameter(1, "Slot", 1);
            builder.CloseComponent();
        });
        await slow.Asked.Task.WaitAsync(TimeSpan.FromSeconds(30));
        // The answer is the test's to give and has not been given. A tap on Park draws the page again meanwhile, so a
        // page that took itself for ready too soon shows it here.
        var waiting = await page.Find<HcMount>();
        await page.Dispatcher.InvokeAsync(waiting.ParkTap);
        var early = (await page.Read()).Elements;
        early.ShouldContain(e => e.Is("hc-sheet"));
        Pad(early, usable: false).ShouldBeTrue();

        asked.SetResult("3");
        for (var i = 0; i < 600 && !Pad((await page.Read()).Elements, usable: true); i++) await Task.Delay(50);
        var drawn = await page.Read();
        Pad(drawn.Elements, usable: true).ShouldBeTrue();
        // And the rate it then moves at is the one that was kept.
        drawn.Elements.Single(e => e.Name == "option" && e.Attributes.ContainsKey("selected"))["value"].ShouldBe("3");
        page.Failures.ShouldBeEmpty();
    }

    private sealed class SlowRate(IJSRuntime inner, Task<string?> rate) : IJSRuntime
    {
        public TaskCompletionSource Asked { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args)
        {
            if (identifier == "gsmHc.get" && args is [string key, ..] && key.StartsWith("gs-hc-rate-n-", StringComparison.Ordinal))
            {
                Asked.TrySetResult();
                return new ValueTask<T>(Wait<T>());
            }
            return inner.InvokeAsync<T>(identifier, args);
        }

        private async Task<T> Wait<T>() => (T)(object)(await rate)!;

        public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken token, object?[]? args) => InvokeAsync<T>(identifier, args);
    }

    // ---- The rate list and the bottom bar ---------------------------------------------------------------------

    [Fact]
    public async Task The_home_page_has_one_list_of_move_rates_and_no_rate_buttons()
    {
        Connect();
        // More rates than the list holds. The settings keep ten, so the panel is made to tell of twelve.
        _panel.Instead[nameof(IMountPanel.Read)] =
            _ => Real.Read() with { MoveRates = [.. Enumerable.Range(1, 12).Select(n => n / 10.0)] };
        await Open<HcMount>();
        await Until(all => Pad(all, usable: true), "the pad");

        var drawn = await Elements();
        var list = drawn.Single(e => e.Is("hc-rate-list"));
        list.Name.ShouldBe("select");
        System.Text.RegularExpressions.Regex.Matches(list.Inner, "<option value=\"(\\d+)\"")
            .Select(m => m.Groups[1].Value).ShouldBe(Enumerable.Range(1, 10).Select(n => n.ToString()));
        drawn.Single(e => e.Is("hc-rates")).Inner.ShouldNotContain("<button");
    }

    [Theory]
    [InlineData("home")]
    [InlineData("actions")]
    [InlineData("settings")]
    public async Task A_message_is_only_ever_in_the_bottom_bar_and_that_is_there_only_when_there_is_one(string which)
    {
        const string connectFirst = "Connect it with the Connect button on the Home page.";
        static int Times(string html, string what) => html.Split(what).Length - 1;
        Task opened = which switch
        {
            "home" => Open<HcMount>(),
            "actions" => Open<HcActions>(),
            _ => Open<HcSettings>()
        };
        await opened;
        await Until(all => all.Any(e => e.Is("hc-message")), "the message");

        var drawn = await Elements();
        var html = await Html();
        var bar = drawn.Single(e => e.Name == "section" && e.Is("hc-statusbar"));
        drawn.Where(e => e.Is("hc-message")).ShouldHaveSingleItem().Inner.ShouldBe(connectFirst);
        // What the whole page has of these, the bar has: none of it is anywhere else.
        foreach (var what in new[] { connectFirst, "hc-message", "class=\"hc-state" })
        {
            (what, Times(html, what)).ShouldBe((what, Times(bar.Inner, what)));
        }

        // Connected, and with nothing to say: no message at all, not an empty one.
        Connect();
        SessionHarness.Until(() => Real.Read() is { Snapshot: not null, Capabilities: not null }, "the mount's state");
        var read = Real.Read();
        var linked = read.Snapshot! with { Link = LinkState.Connected };
        var calm = read with { Stale = false, Headroom = null, Snapshot = linked };
        _panel.Instead[nameof(IMountPanel.Read)] = _ => calm;
        await Until(all => !all.Any(e => e.Is("hc-message")), "the message to go");
        (await Html()).ShouldNotContain("hc-message");
    }

    // ---- Stop is always there, and acts as it is touched (the earlier review's 10; this one's 4 and 6) ---------

    private static List<TestRenderer.Element> Stops(IReadOnlyList<TestRenderer.Element> page) => [.. page.Where(e => e.Is("hc-stop"))];

    private static void ActsAsTouched(TestRenderer.Element stop)
    {
        stop["data-hc-now"].ShouldBe("StopNow");
        // Not on release, and never greyed.
        stop.Handlers.ShouldNotContainKey("onclick");
        stop.Attributes.ShouldNotContainKey("disabled");
    }

    [Fact]
    public async Task On_the_main_page_Stop_acts_as_it_is_touched_and_stops_the_mount_whatever_it_is_doing()
    {
        Connect();
        var page = await Open<HcMount>();
        await Until(all => Pad(all, usable: true), "the pad");

        ActsAsTouched(Stops(await Elements()).ShouldHaveSingleItem());
        await Call(page.StopNow);

        Clicks.ShouldContain(c => c.Contains("ClickStopCommand"));
    }

    // The earlier review's 1: the mount is stopped, and only then is tracking off offered, and only while there is tracking.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Stop_stops_at_once_and_then_offers_tracking_off_only_if_the_mount_was_tracking(bool tracking)
    {
        Connect(tracking);
        var page = await Open<HcMount>();
        await Until(all => Pad(all, usable: true), "the pad");
        _panel.Calls.Clear();

        await Call(page.StopNow);

        // Stopped by the time the call is back, with nothing asked first.
        _panel.Calls.ShouldContain("Abort");
        _panel.Calls.ShouldNotContain("EmergencyStop");
        (await Elements()).Any(e => e.Is("hc-emergency")).ShouldBe(tracking);
        Real.Read().Snapshot!.Tracking.ShouldBe(tracking);
    }

    // A button drawn after the first (Park comes back after Unpark, a Stop over a sheet) is bound by the script again.
    [Fact]
    public async Task The_main_page_has_its_script_bind_the_buttons_after_each_drawing()
    {
        Connect();
        var page = await Open<HcMount>();
        await Until(all => Pad(all, usable: true), "the pad");
        while (_script.Calls.TryDequeue(out _)) { }

        await Call(page.ParkTap);

        for (var i = 0; i < 1500 && !_script.Calls.Contains("gsmHc.bind"); i++) await Task.Delay(20);
        _script.Calls.ShouldContain("gsmHc.bind");
    }

    [Theory]
    [InlineData("park")]
    [InlineData("picker")]
    [InlineData("tracking")]
    [InlineData("connect")]
    public async Task Over_every_sheet_and_question_of_the_main_page_a_Stop_stays_on_top(string what)
    {
        Connect();
        var page = await Open<HcMount>();
        await Until(all => Pad(all, usable: true), "the pad");

        switch (what)
        {
            case "park": await Call(page.ParkHold); break;
            case "picker": await Call(page.ParkTap); break;
            case "tracking": await PressTracking(); break;
            default: await _page.Press(all => all.First(e => e.Is("hc-connect"))); break;
        }

        var drawn = await Elements();
        drawn.ShouldContain(e => e.Is("hc-sheet"));
        var over = Stops(drawn).Where(s => s.Is("hc-stop-over")).ShouldHaveSingleItem();
        ActsAsTouched(over);
    }

    [Theory]
    [InlineData(typeof(HcActions))]
    [InlineData(typeof(HcGauges))]
    [InlineData(typeof(HcSettings))]
    public async Task On_the_other_pages_of_a_mount_Stop_acts_as_it_is_touched_too_and_the_server_is_watched(Type page)
    {
        Connect();
        await _page.Show(builder =>
        {
            builder.OpenComponent(0, page);
            builder.AddComponentParameter(1, "Slot", 1);
            builder.CloseComponent();
        });
        var drawn = await Elements();

        ActsAsTouched(Stops(drawn).ShouldHaveSingleItem());
        // The banner that says the server is lost is on the page, hidden until the script shows it.
        var banner = drawn.Single(e => e["id"] == "hc-lost");
        banner.Attributes.ShouldContainKey("hidden");
        banner.Inner.ShouldContain("Disconnected.");
        // The script watches the server and binds the Stop.
        for (var i = 0; i < 1500 && !_script.Calls.Contains("gsmHc.watch"); i++) await Task.Delay(20);
        _script.Calls.ShouldContain("gsmHc.watch");

        var component = (await _page.Read()).Components.Single(c => c.GetType() == page);
        var ping = page.GetMethod("Ping")!;
        var stop = page.GetMethod("StopNow")!;
        ping.GetCustomAttribute<JSInvokableAttribute>().ShouldNotBeNull();
        stop.GetCustomAttribute<JSInvokableAttribute>().ShouldNotBeNull();
        (await _page.Dispatcher.InvokeAsync(() => (bool)ping.Invoke(component, null)!)).ShouldBeTrue();
        await Call(() => { stop.Invoke(component, null); });
        SessionHarness.Until(() => Clicks.Any(c => c.Contains("ClickStopCommand")), "the stop");

        // A phone that is no longer let in is told so, and its Stop does nothing: when the Stop it gives once it is
        // let in again has reached the mount, the one before has not.
        var stops = new ConcurrentQueue<string?>();
        _panel.Instead[nameof(IMountPanel.Abort)] = _ =>
        {
            stops.Enqueue(Asking.Value);
            Real.Abort();
            return null;
        };
        await ChangePin();
        (await _page.Dispatcher.InvokeAsync(() => (bool)ping.Invoke(component, null)!)).ShouldBeFalse();
        await Call(() =>
        {
            Asking.Value = "not let in";
            stop.Invoke(component, null);
        });
        await EnterNewPin();
        await Call(() =>
        {
            Asking.Value = "let in again";
            stop.Invoke(component, null);
        });
        SessionHarness.Until(() => stops.Contains("let in again"), "the stop of the phone let in again");
        stops.ShouldBe(["let in again"]);
    }

    [Fact]
    public async Task On_the_Actions_page_a_Stop_stays_on_top_of_a_sheet_and_acts_as_it_is_touched()
    {
        Connect();
        await Open<HcActions>();

        await _page.Press(all => all.First(e => e.Is("hc-act-goto")));
        await Until(all => all.Any(e => e.Is("hc-goto")), "the GoTo sheet");

        ActsAsTouched(Stops(await Elements()).Single(s => s.Is("hc-stop-over")));
        // Buttons drawn after the first are bound by the script again.
        for (var i = 0; i < 1500 && !_script.Calls.Contains("gsmHc.bind"); i++) await Task.Delay(20);
        _script.Calls.ShouldContain("gsmHc.bind");
    }

    // ---- The offer to turn tracking off (this review's 6) ----------------------------------------------------

    [Fact]
    public async Task While_tracking_off_is_offered_a_plain_Stop_stays_on_top_and_the_pad_beneath_takes_no_touch()
    {
        Connect(tracking: true);
        var page = await Open<HcMount>();
        await Until(all => Pad(all, usable: true), "the pad");

        await Call(page.StopNow);
        var drawn = await Elements();

        drawn.ShouldContain(e => e.Is("hc-emergency"));
        ActsAsTouched(Stops(drawn).Where(s => s.Is("hc-stop-over")).ShouldHaveSingleItem());
        Pad(drawn, usable: false).ShouldBeTrue();
        // Stop again, by the one on top: it stops again and tracking is left alone.
        var stops = Clicks.Count(c => c.Contains("ClickStopCommand"));
        await Call(page.StopNow);
        Clicks.Count(c => c.Contains("ClickStopCommand")).ShouldBe(stops + 1);
        Clicks.ShouldNotContain(c => c.Contains("ClickTrackingCommand|False"));
    }

    [Fact]
    public async Task When_the_offer_goes_by_itself_the_pad_beneath_stays_dead_for_a_moment()
    {
        Connect(tracking: true);
        var page = await Open<HcMount>();
        await Until(all => Pad(all, usable: true), "the pad");
        await Call(page.StopNow);

        // Ten seconds with no answer: the offer goes.
        _time.Advance(TimeSpan.FromSeconds(10.1));
        await Until(all => !all.Any(e => e.Is("hc-emergency")), "the offer to go");
        var gone = await Elements();

        // A finger coming down for the offer lands on the pad: the pad is greyed, and a press that got through is refused.
        Pad(gone, usable: false).ShouldBeTrue();
        _panel.Calls.Clear();
        await Call(() => page.Hold(1, 1));
        // A press that is let through has been sent by the time the call above comes back.
        _panel.Calls.ShouldNotContain("MoveAxis");

        // A moment later the pad is the pad again.
        _time.Advance(TimeSpan.FromSeconds(1));
        await Until(all => Pad(all, usable: true), "the pad to come back");
        await Call(() => page.Hold(1, 1));
        SessionHarness.Until(() => _panel.Calls.Contains("MoveAxis"), "the move");
        await Call(page.ReleaseAll);
    }

    private static string? RateShown(IReadOnlyList<TestRenderer.Element> page) =>
        page.Single(e => e.Name == "option" && e.Attributes.ContainsKey("selected"))["value"];

    // The Reverse buttons are drawn about where "Keep tracking" was, and they and the rate list act with no question.
    [Fact]
    public async Task When_the_offer_goes_by_itself_the_reverse_buttons_and_the_rate_list_stay_dead_for_that_moment_too()
    {
        Connect(tracking: true);
        var page = await Open<HcMount>();
        await Until(all => Pad(all, usable: true), "the pad");
        var rate = RateShown(await Elements());
        var other = rate == "2" ? "3" : "2";
        await Call(page.StopNow);

        // Ten seconds with no answer: the offer goes.
        _time.Advance(TimeSpan.FromSeconds(10.1));
        await Until(all => !all.Any(e => e.Is("hc-emergency")), "the offer to go");
        var gone = await Elements();

        // Greyed, and a tap or a choice that got through all the same changes nothing, on the page or kept by the phone.
        while (_script.Calls.TryDequeue(out _)) { }
        foreach (var title in new[] { "Reverse N/S", "Reverse E/W" })
        {
            var button = gone.Single(e => e["title"] == title);
            button.Attributes.ShouldContainKey("disabled");
            await _page.Press(all => all.Single(e => e["title"] == title));
            (await Elements()).Single(e => e["title"] == title)["aria-pressed"].ShouldBe("false", title);
        }
        var list = gone.Single(e => e.Is("hc-rate-list"));
        list.Attributes.ShouldContainKey("disabled");
        await _page.Press(all => all.Single(e => e.Is("hc-rate-list")), "onchange",
            new ChangeEventArgs { Value = other });
        RateShown(await Elements()).ShouldBe(rate);
        _script.Calls.ShouldNotContain("gsmHc.set");

        // A moment later they are themselves again.
        _time.Advance(TimeSpan.FromSeconds(1));
        await Until(all => !all.Single(e => e["title"] == "Reverse N/S").Attributes.ContainsKey("disabled")
                           && !all.Single(e => e.Is("hc-rate-list")).Attributes.ContainsKey("disabled"), "the buttons to come back");
        await _page.Press(all => all.Single(e => e["title"] == "Reverse N/S"));
        (await Elements()).Single(e => e["title"] == "Reverse N/S")["aria-pressed"].ShouldBe("true");
        await _page.Press(all => all.Single(e => e.Is("hc-rate-list")), "onchange",
            new ChangeEventArgs { Value = other });
        RateShown(await Elements()).ShouldBe(other);
    }

    [Fact]
    public async Task An_offer_closed_by_its_own_button_leaves_the_pad_usable_at_once()
    {
        Connect(tracking: true);
        var page = await Open<HcMount>();
        await Until(all => Pad(all, usable: true), "the pad");
        await Call(page.StopNow);

        await _page.Press(all => all.Single(e => e.Is("hc-cancel")));

        await Until(all => !all.Any(e => e.Is("hc-emergency")) && Pad(all, usable: true), "the pad at once");
    }

    // ---- A phone no longer let in (the earlier review's 8; this review's 3) ----------------------------------

    [Fact]
    public async Task The_main_page_tells_its_script_when_the_phone_is_no_longer_let_in_and_takes_no_press()
    {
        Connect();
        var page = await Open<HcMount>();
        await Until(all => Pad(all, usable: true), "the pad");
        (await _page.Dispatcher.InvokeAsync(page.Ping)).ShouldBeTrue();

        await ChangePin();
        _panel.Calls.Clear();

        (await _page.Dispatcher.InvokeAsync(page.Ping)).ShouldBeFalse();
        await Call(() => page.Hold(1, 1));
        await Call(page.StopNow);
        await Call(page.ParkHold);
        // One that was let through would have done its work by the time its call above came back.
        _panel.Calls.ShouldNotContain("MoveAxis");
        _panel.Calls.ShouldNotContain("Abort");
        (await Elements()).ShouldNotContain(e => e.Is("hc-sheet"));
    }

    [Theory]
    [InlineData(typeof(HcMount))]
    [InlineData(typeof(HcActions))]
    [InlineData(typeof(HcGauges))]
    [InlineData(typeof(HcSettings))]
    public async Task No_page_of_a_mount_is_drawn_for_a_phone_that_is_not_let_in(Type page)
    {
        Connect();
        await ChangePin();

        await _page.Show(builder =>
        {
            builder.OpenComponent(0, page);
            builder.AddComponentParameter(1, "Slot", 1);
            builder.CloseComponent();
        });

        var drawn = await Elements();
        drawn.ShouldNotContain(e => e.Is("hc-stop") || e.Is("hc-pad") || e.Is("hc-statusbar"));
        (await Html()).ShouldContain("No such mount");
    }

    [Fact]
    public async Task The_park_picker_does_not_open_for_a_phone_that_is_no_longer_let_in()
    {
        Connect();
        var page = await Open<HcMount>();
        await Until(all => Pad(all, usable: true), "the pad");
        await ChangePin();

        await Call(page.ParkTap);

        (await Elements()).ShouldNotContain(e => e.Is("hc-sheet"));
    }

    [Fact]
    public async Task A_park_position_picked_after_the_PIN_changed_is_not_chosen()
    {
        Connect();
        var page = await Open<HcMount>();
        await Until(all => Pad(all, usable: true), "the pad");
        var chosen = new ConcurrentQueue<string?>();
        _panel.Instead[nameof(IMountPanel.ChoosePark)] = given =>
        {
            chosen.Enqueue((string?)given![0]);
            Real.ChoosePark((string?)given[0]);
            return null;
        };
        await Call(page.ParkTap);

        // The PIN changes with the picker still open.
        await Call(async () =>
        {
            _pin.Set("456");
            await _page.Press(all => all.Single(e => e.Name == "button" && e["title"] == "Flat"));
        });

        // Let in again, it picks another: when that one has been chosen, the first has not.
        await EnterNewPin();
        await Call(page.ParkTap);
        await _page.Press(all => all.Single(e => e.Name == "button" && e["title"] == "Cover"));
        SessionHarness.Until(() => chosen.Contains("Cover"), "the position picked once let in again");
        chosen.ShouldBe(["Cover"]);
        SessionHarness.Until(() => _h.Settings.GetSlot(1).Park.Name == "Cover", "the park position");
    }

    [Fact]
    public async Task A_park_position_picked_by_a_phone_that_is_let_in_is_chosen()
    {
        Connect();
        var page = await Open<HcMount>();
        await Until(all => Pad(all, usable: true), "the pad");
        await Call(page.ParkTap);

        await _page.Press(all => all.Single(e => e.Name == "button" && e["title"] == "Flat"));

        SessionHarness.Until(() => _h.Settings.GetSlot(1).Park.Name == "Flat", "the park position");
        (await Elements()).ShouldNotContain(e => e.Is("hc-sheet"));
    }

    // The buttons of the open sheet, without its Close.
    private static List<TestRenderer.Element> Sheet(IReadOnlyList<TestRenderer.Element> all)
    {
        var sheet = all.Single(e => e.Is("hc-sheet")).Inner;
        return [.. all.Where(e => e.Name == "button" && e["title"] is { } title && title != "Close"
                                  && sheet.Contains($"title=\"{title}\"", StringComparison.Ordinal))];
    }

    private const string AddMore = "More park positions can be added on the full pages.";

    [Fact]
    public async Task The_phones_park_picker_has_Default_first_with_its_degrees()
    {
        Connect();
        var page = await Open<HcMount>();
        await Until(all => Pad(all, usable: true), "the pad");
        System.Net.WebUtility.HtmlDecode((await Elements()).Single(e => e.Is("hc-park")).Inner)
            .ShouldContain("Default · Hold to park", Case.Sensitive);

        await Call(page.ParkTap);

        var positions = Sheet(await Elements());
        positions.Select(e => e["title"]).ShouldBe(["Default", "Cover", "Flat"]);
        System.Net.WebUtility.HtmlDecode(positions[0].Inner).ShouldBe("Default (90° / 90°)");
        positions.Select(e => e["aria-pressed"]).ShouldBe(["true", "false", "false"]);
        (await Html()).ShouldNotContain(AddMore);
    }

    [Fact]
    public async Task Default_can_be_picked_again_on_the_phone()
    {
        Connect();
        Real.ChoosePark("Flat");
        _h.Settings.GetSlot(1).Park.Name.ShouldBe("Flat");
        var page = await Open<HcMount>();
        await Until(all => Pad(all, usable: true), "the pad");
        await Call(page.ParkTap);

        await _page.Press(all => Sheet(all).Single(e => e["title"] == "Default"));

        SessionHarness.Until(() => _h.Settings.GetSlot(1).Park.Name is null, "Default to be chosen");
    }

    [Fact]
    public async Task With_only_Default_the_picker_says_where_to_add_more()
    {
        _h.Configure(1, s => s with { PhoneAccess = true, Park = new ParkSettings() });
        Connect();
        var page = await Open<HcMount>();
        await Until(all => Pad(all, usable: true), "the pad");

        await Call(page.ParkTap);

        Sheet(await Elements()).ShouldHaveSingleItem()["title"].ShouldBe("Default");
        (await Html()).ShouldContain(AddMore);
    }

    // In German, where the word for a default is another: the name is not translated.
    [Fact]
    public async Task ReSync_on_the_phone_offers_Default_by_its_name_after_Home_and_sets_it()
    {
        bool StandsAt(double one, double two) => Real.Read().Snapshot is { } now
            && Math.Abs(now.Axis1.Degrees - one) < 0.1 && Math.Abs(now.Axis2.Degrees - two) < 0.1;
        System.Globalization.CultureInfo.CurrentUICulture = System.Globalization.CultureInfo.GetCultureInfo("de-DE");
        Connect();
        // The simulator starts at Default, so it is put somewhere else first.
        Real.ReSync(false, "Flat");
        SessionHarness.Until(() => StandsAt(45, 80), "the mount to stand at Flat");
        await Open<HcActions>();
        await Until(all => all.Any(e => e.Is("hc-act-resync") && !e.Attributes.ContainsKey("disabled")), "the page");
        await _page.Press(all => all.Single(e => e.Is("hc-act-resync")));
        // Home is the first of the choices, which are the buttons with axis angles.
        static IEnumerable<TestRenderer.Element> Parks(IReadOnlyList<TestRenderer.Element> all) =>
            all.Where(e => e.Name == "button" && e["title"]?.Contains(" · X ") == true).Skip(1);
        Parks(await Elements()).Select(e => e["title"]!.Split(": ")[^1])
            .ShouldBe(["Default · X 90° Y 90°", "Cover · X 10° Y 20°", "Flat · X 45° Y 80°"]);

        await _page.Press(all => Parks(all).First());
        await _page.Press(all => all.Single(e => e.Name == "button" && e.Is("hc-yes")));
        // The question comes after the sheet.
        await _page.Press(all => all.Last(e => e.Name == "button" && e.Is("hc-yes")));

        SessionHarness.Until(() => StandsAt(90, 90), "the mount to stand at Default");
    }

    [Fact]
    public async Task The_list_of_mounts_names_none_to_a_phone_that_is_no_longer_let_in()
    {
        _h.Configure(2, s => s with { PhoneAccess = true });
        await Open<HcSlots>();
        (await Elements()).Count(e => e.Name == "a" && e["href"]?.StartsWith("hc/", StringComparison.Ordinal) == true).ShouldBe(2);
        await _page.Show(_ => { });
        await ChangePin();

        await Open<HcSlots>();

        var drawn = await Html();
        (await Elements()).ShouldNotContain(e => e.Name == "a");
        drawn.ShouldNotContain("Simulator");
        // It is sent to ask again, where the server shows the keypad.
        for (var i = 0; i < 1500 && _addresses.Went.IsEmpty; i++) await Task.Delay(20);
        _addresses.Went.ShouldContain(("hc?choose", true));
    }

    // ---- A slow command (this review's 7) ------------------------------------------------------------------

    private async Task Confirm()
    {
        await Promptly(() => _page.Press(all => all.Single(e => e.Is("hc-yes"))), "The answer to the question");
    }

    [Theory]
    [InlineData("Park")]
    [InlineData("Unpark")]
    [InlineData("SetTracking")]
    public async Task While_a_command_waits_for_the_mount_Stop_and_the_watch_on_the_server_are_not_held_up(string command)
    {
        Connect();
        if (command == "Unpark")
        {
            Real.Park();
            SessionHarness.Until(() => Real.Read().Snapshot is { AtPark: true }, "parked");
        }
        var page = await Open<HcMount>();
        await Until(all => all.Any(e => e.Is("hc-park") && !e.Attributes.ContainsKey("disabled")), "the page");
        using var gate = new ManualResetEventSlim();
        _panel.Held[command] = gate;

        switch (command)
        {
            case "Park": await Call(page.ParkHold); break;
            case "Unpark": await _page.Press(all => all.Single(e => e.Is("hc-park"))); break;
            default: await PressTracking(); break;
        }
        await Confirm();
        SessionHarness.Until(() => _panel.Calls.Any(c => c.StartsWith(command, StringComparison.Ordinal)), "the command to be given");

        // The command has not come back, and the page answers all the same.
        var answered = false;
        await Promptly(async () => answered = await _page.Dispatcher.InvokeAsync(page.Ping), "The watch on the server");
        answered.ShouldBeTrue();
        await Promptly(() => Call(page.StopNow), "Stop");
        await Promptly(() => Call(() => page.Release(1)), "Letting go");
        Clicks.ShouldContain(c => c.Contains("ClickStopCommand"));

        gate.Set();
    }

    [Fact]
    public async Task What_was_confirmed_is_what_is_done_whatever_has_changed_meanwhile()
    {
        Connect();
        var page = await Open<HcMount>();
        await Until(all => Pad(all, usable: true), "the pad");

        // Tracking is off, so the question is whether to turn it on; another client turns it on before the answer.
        await PressTracking();
        Real.SetTracking(true);
        SessionHarness.Until(() => Real.Read().Snapshot is { Tracking: true }, "tracking on");
        _panel.Calls.Clear();
        await Confirm();

        SessionHarness.Until(() => _panel.Calls.Any(c => c.StartsWith("SetTracking", StringComparison.Ordinal)), "the command");
        _panel.Calls.Where(c => c.StartsWith("SetTracking", StringComparison.Ordinal)).ShouldBe(["SetTracking(True)"]);
    }

    // The earlier review's 5: tracking the way that was asked, both ways.
    [Fact]
    public async Task Tracking_off_that_was_confirmed_is_tracking_off_though_it_went_off_meanwhile()
    {
        Connect(tracking: true);
        await Open<HcMount>();
        await Until(all => Pad(all, usable: true) && all.Any(e => e["title"] == "Tracking" && e["aria-pressed"] == "true"), "tracking shown");

        await PressTracking();
        Real.SetTracking(false);
        SessionHarness.Until(() => Real.Read().Snapshot is { Tracking: false }, "tracking off");
        _panel.Calls.Clear();
        await Confirm();

        SessionHarness.Until(() => _panel.Calls.Any(c => c.StartsWith("SetTracking", StringComparison.Ordinal)), "the command");
        _panel.Calls.Where(c => c.StartsWith("SetTracking", StringComparison.Ordinal)).ShouldBe(["SetTracking(False)"]);
    }

    // And the mount's own PEC on the Actions page: which way is settled when the question is put.
    [Fact]
    public async Task On_the_Actions_page_the_PEC_of_the_mount_is_switched_the_way_that_was_asked()
    {
        Connect();
        var on = false;
        _panel.Instead[nameof(IMountPanel.Read)] = _ =>
        {
            var state = Real.Read();
            return state.Snapshot is null ? state : state with { PPec = new PPecState(on, false) };
        };
        _panel.Instead[nameof(IMountPanel.SetPPec)] = _ => null;
        await Open<HcActions>();
        await Until(all => all.Any(e => e.Is("hc-act-ppec") && !e.Attributes.ContainsKey("disabled")), "the PEC button");

        await _page.Press(all => all.Single(e => e.Is("hc-act-ppec")));
        // Another client switches it on before the answer.
        on = true;
        await Until(all => all.Any(e => e.Is("hc-act-ppec") && e["aria-pressed"] == "true"), "it shown on");
        await Confirm();

        SessionHarness.Until(() => _panel.Calls.Any(c => c.StartsWith("SetPPec", StringComparison.Ordinal)), "the command");
        _panel.Calls.Where(c => c.StartsWith("SetPPec", StringComparison.Ordinal)).ShouldBe(["SetPPec(True)"]);
    }

    [Fact]
    public async Task A_command_the_mount_refuses_is_still_told_on_the_page()
    {
        Connect();
        var page = await Open<HcMount>();
        await Until(all => Pad(all, usable: true), "the pad");
        _panel.Refused["Park"] = new InvalidOperationException("The mount will not park now");

        await Call(page.ParkHold);
        await Confirm();

        await Until(all => all.Any(e => e.Is("hc-message") && e.Inner.Contains("The mount will not park now")), "the refusal");
    }

    [Fact]
    public async Task A_command_confirmed_after_the_PIN_changed_is_not_given()
    {
        Connect();
        var page = await Open<HcMount>();
        await Until(all => Pad(all, usable: true), "the pad");
        await Call(page.ParkHold);
        await ChangePin();
        _panel.Calls.Clear();

        await Confirm();

        // Let in again, it asks for tracking and says yes: when that has been given, the park has not.
        await EnterNewPin();
        await PressTracking();
        await Confirm();
        SessionHarness.Until(() => _panel.Calls.Contains("SetTracking(True)"), "the command confirmed once let in again");
        _panel.Calls.ShouldNotContain("Park");
        Clicks.ShouldNotContain(c => c.Contains("ClickPark"));
    }

    // ---- A Stop touched just after an answer (the review of 2026-12-25) ---------------------------------------

    // Whether the mount itself was told something by the pages and, after that, to stop.
    private bool StoppedAfter(string told)
    {
        var all = Clicks.ToList();
        var at = all.FindIndex(c => c.Contains(told));
        return at >= 0 && all.FindLastIndex(c => c.Contains("ClickStopCommand")) > at;
    }

    [Theory]
    [InlineData("Park", "ClickPark False")]
    [InlineData("Unpark", "ClickPark True")]
    [InlineData("SetTracking", "ClickTrackingCommand|True")]
    public async Task A_command_that_a_Stop_overtakes_on_its_way_to_the_mount_is_stopped_again(string command, string told)
    {
        Connect();
        if (command == "Unpark")
        {
            Real.Park();
            SessionHarness.Until(() => Real.Read().Snapshot is { AtPark: true }, "parked");
        }
        var page = await Open<HcMount>();
        await Until(all => all.Any(e => e.Is("hc-park") && !e.Attributes.ContainsKey("disabled")), "the page");
        using var gate = new ManualResetEventSlim();
        _panel.Held[command] = gate;
        switch (command)
        {
            case "Park": await Call(page.ParkHold); break;
            case "Unpark": await _page.Press(all => all.Single(e => e.Is("hc-park"))); break;
            default: await PressTracking(); break;
        }
        await Confirm();
        SessionHarness.Until(() => _panel.Calls.Any(c => c.StartsWith(command, StringComparison.Ordinal)), "the command on its way");

        // Stop is touched while the command has looked and not yet reached the mount, which it does afterwards.
        await Call(page.StopNow);
        Clicks.ShouldNotContain(c => c.Contains(told));
        gate.Set();

        // It is stopped again, and tracking, which a stop leaves as it was, has not come on behind the stop.
        SessionHarness.Until(() => StoppedAfter(told), "the command to be stopped again");
        SessionHarness.Until(() => Real.Read().Snapshot is { Tracking: false }, "tracking off as it was");
    }

    // A confirmed command looks at the stops, away from the page's own thread, before it is given: the first such look
    // is held here until the gate is opened, which is a command still waiting for its thread. The event returned is set
    // once it is held.
    private ManualResetEventSlim HoldACommandBeforeItLooks(ManualResetEventSlim gate)
    {
        var waiting = new ManualResetEventSlim();
        var held = 0;
        _panel.Instead["get_Stops"] = _ =>
        {
            if (!_page.Dispatcher.CheckAccess() && Interlocked.Exchange(ref held, 1) == 0)
            {
                waiting.Set();
                gate.Wait(TimeSpan.FromSeconds(30));
            }
            return Real.Stops;
        };
        return waiting;
    }

    [Fact]
    public async Task A_command_still_waiting_when_Stop_is_touched_is_not_given_afterwards()
    {
        Connect();
        var page = await Open<HcMount>();
        await Until(all => all.Any(e => e.Is("hc-park") && !e.Attributes.ContainsKey("disabled")), "the page");
        using var gate = new ManualResetEventSlim();
        using var waiting = HoldACommandBeforeItLooks(gate);
        await Call(page.ParkHold);
        await Confirm();
        SessionHarness.Until(() => waiting.IsSet, "the park to be waiting");

        await Call(page.StopNow);
        gate.Set();

        // The next answer, given after the Stop, goes the same way and is given; by then the park would have been.
        await PressTracking();
        await Confirm();
        SessionHarness.Until(() => _panel.Calls.Contains("SetTracking(True)"), "the command asked for after the Stop");
        _panel.Calls.ShouldNotContain("Park");
        Clicks.ShouldNotContain(c => c.Contains("ClickPark"));
        SessionHarness.Until(() => Real.Read().Snapshot is { Tracking: true, AtPark: false, Slew: not SlewState.Park },
            "tracking, and no park");
    }

    [Fact]
    public async Task On_the_Actions_page_a_command_still_waiting_when_Stop_is_touched_is_not_given_afterwards()
    {
        Connect();
        // A mount with PEC of its own, for a second command that can be told from the first.
        _panel.Instead[nameof(IMountPanel.Read)] = _ =>
        {
            var state = Real.Read();
            return state.Snapshot is null ? state : state with { PPec = new PPecState(false, false) };
        };
        _panel.Instead[nameof(IMountPanel.SetPPec)] = _ => null;
        var page = await Open<HcActions>();
        await Until(all => all.Any(e => e.Is("hc-act-home") && !e.Attributes.ContainsKey("disabled"))
                           && all.Any(e => e.Is("hc-act-ppec") && !e.Attributes.ContainsKey("disabled")), "the buttons");
        using var gate = new ManualResetEventSlim();
        using var waiting = HoldACommandBeforeItLooks(gate);
        await _page.Press(all => all.Single(e => e.Is("hc-act-home")));
        await Confirm();
        SessionHarness.Until(() => waiting.IsSet, "the command to be waiting");

        // This page's Stop goes to the mount from another thread: it has got there before the command is let go.
        await Call(page.StopNow);
        SessionHarness.Until(() => Clicks.Any(c => c.Contains("ClickStopCommand")), "the stop");
        gate.Set();

        // The next answer, given after the Stop, goes the same way and is given; by then the first would have been.
        await _page.Press(all => all.Single(e => e.Is("hc-act-ppec")));
        await Confirm();
        SessionHarness.Until(() => _panel.Calls.Contains("SetPPec(True)"), "the command asked for after the Stop");
        _panel.Calls.ShouldNotContain("FindHome");
        Clicks.ShouldNotContain(c => c.Contains("AcceptHomeDialogCmd"));
    }

    [Fact]
    public async Task On_the_Actions_page_a_command_that_a_Stop_overtakes_is_stopped_again()
    {
        Connect();
        var page = await Open<HcActions>();
        await Until(all => all.Any(e => e.Is("hc-act-home") && !e.Attributes.ContainsKey("disabled")), "the Find home button");
        using var gate = new ManualResetEventSlim();
        _panel.Held["FindHome"] = gate;
        await _page.Press(all => all.Single(e => e.Is("hc-act-home")));
        await Confirm();
        SessionHarness.Until(() => _panel.Calls.Contains("FindHome"), "the command on its way");

        // This page's Stop goes to the mount from another thread: it has got there before the command is let go.
        await Call(page.StopNow);
        SessionHarness.Until(() => Clicks.Any(c => c.Contains("ClickStopCommand")), "the stop");
        Clicks.ShouldNotContain(c => c.Contains("AcceptHomeDialogCmd"));
        gate.Set();

        SessionHarness.Until(() => StoppedAfter("AcceptHomeDialogCmd"), "the command to be stopped again");
    }

    // ---- The tour's voice (the review of 2026-12-25) ----------------------------------------------------------

    // The speakers of the server's computer, which no test may use.
    private sealed class Speaker : ISpeech
    {
        public ConcurrentQueue<string> Said { get; } = new();
        public int Silenced { get; private set; }
        public IReadOnlyList<string> Voices() => [];
        public void Say(string text, string voice, int volume) => Said.Enqueue(text);
        public void Silence() => Silenced++;
    }

    // Every page of the phone carries the tour's button, hidden, and what its script may call with it.
    [Theory]
    [InlineData("a phone", false)]
    [InlineData("a phone whose PIN has changed", false)]
    [InlineData("a page whose first request was never seen", false)]
    [InlineData("this computer", true)]
    public async Task Only_a_page_on_this_computer_has_the_server_speak_a_tour_or_stop_speaking(string who, bool speaks)
    {
        _h.Settings.Server.VoiceOn.ShouldBeTrue();
        _origin.FromNetwork = who switch
        {
            "this computer" => false,
            "a page whose first request was never seen" => null,
            _ => true
        };
        if (who == "a phone whose PIN has changed") await ChangePin();
        var speaker = new Speaker();
        using var page = new TestRenderer(new ServiceCollection().AddLogging().AddLocalization()
            .AddSingleton<IJSRuntime>(_script).AddSingleton<NavigationManager>(_addresses)
            .AddSingleton<ISettingsService>(_h.Settings).AddSingleton(_origin).AddSingleton<ISpeech>(speaker)
            .BuildServiceProvider());
        await page.Show(builder =>
        {
            builder.OpenComponent<GS.Mounts.WebUI.Layout.TourButton>(0);
            builder.AddComponentParameter(1, "Hidden", true);
            builder.CloseComponent();
        });
        var button = await page.Find<GS.Mounts.WebUI.Layout.TourButton>();

        // Both are done before the call is back: what the speakers were asked is all they will be.
        await page.Dispatcher.InvokeAsync(() => button.Say("Anything a page cares to have said"));
        await page.Dispatcher.InvokeAsync(button.Silence);

        speaker.Said.ShouldBe(speaks ? ["Anything a page cares to have said"] : []);
        speaker.Silenced.ShouldBe(speaks ? 1 : 0);
        page.Failures.ShouldBeEmpty();
    }

    // ---- At a limit (the earlier review's 6) -----------------------------------------------------------------

    [Theory]
    [InlineData(1, false, "n")]
    [InlineData(-1, false, "s")]
    [InlineData(1, true, "s")]
    public async Task Past_a_limit_the_north_or_south_button_that_goes_further_is_greyed(
        int sign, bool reversed, string greyed)
    {
        Connect();
        if (reversed) _script.Stored["gs-hc-rev-ns"] = "1";
        // The mount says that axis 2 may not go this way.
        _panel.Instead[nameof(IMountPanel.Read)] = _ =>
        {
            var state = Real.Read();
            return state.Snapshot is null ? state : state with { PastLimit = new(false, false, sign > 0, sign < 0) };
        };
        await Open<HcMount>();
        await Until(all => all.Any(e => e["data-axis"] == "1" && !e.Attributes.ContainsKey("disabled")), "the pad");

        var drawn = await Elements();
        var north = drawn.Single(e => e["data-axis"] == "2" && e["data-sign"] == "1");
        var south = drawn.Single(e => e["data-axis"] == "2" && e["data-sign"] == "-1");

        (greyed == "n" ? north : south).Is("hc-blocked").ShouldBeTrue();
        (greyed == "n" ? north : south).Attributes.ShouldContainKey("disabled");
        (greyed == "n" ? south : north).Attributes.ShouldNotContainKey("disabled");
    }

    [Theory]
    [InlineData(1, false, "w")]
    [InlineData(-1, false, "e")]
    [InlineData(1, true, "e")]
    public async Task At_an_hour_angle_limit_the_button_that_goes_further_is_greyed_and_the_way_back_is_left(
        int into, bool reversed, string greyed)
    {
        Connect();
        if (reversed) _script.Stored["gs-hc-rev-ew"] = "1";
        // The mount says it is at a limit that axis 1 turns into this way.
        _panel.Instead[nameof(IMountPanel.Read)] = _ =>
        {
            var state = Real.Read();
            return state.Snapshot is null ? state : state with { Headroom = AtLimit(into) };
        };
        await Open<HcMount>();
        await Until(all => all.Any(e => e["data-axis"] == "2" && !e.Attributes.ContainsKey("disabled")), "the pad");

        var drawn = await Elements();
        var west = drawn.Single(e => e["data-axis"] == "1" && e["data-sign"] == "1");
        var east = drawn.Single(e => e["data-axis"] == "1" && e["data-sign"] == "-1");

        (greyed == "w" ? west : east).Attributes.ShouldContainKey("disabled");
        (greyed == "w" ? west : east).Is("hc-blocked").ShouldBeTrue();
        (greyed == "w" ? east : west).Attributes.ShouldNotContainKey("disabled");
        // North and south have nothing to do with it.
        drawn.Where(e => e["data-axis"] == "2").ShouldAllBe(e => !e.Attributes.ContainsKey("disabled"));
    }

    private static LimitHeadroom AtLimit(int into) => new(LimitKind.HourAngleEast, 0, true, into);
}
