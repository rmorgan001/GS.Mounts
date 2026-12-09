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
using System.Text.RegularExpressions;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Pointing;
using GS.Mounts.LocalServer.Sessions;
using GS.Mounts.LocalServer.Voice;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.Model3D;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The faults found by the review of the 3D view, the voice and the settings files.</summary>
public sealed class ReviewOfModelAndVoiceTests : IDisposable
{
    private sealed class Speaker : ISpeech
    {
        public ConcurrentQueue<string> Said { get; } = new();

        public IReadOnlyList<string> Voices() => [];

        public void Say(string text, string voice, int volume) => Said.Enqueue(text);
    }

    private sealed class Viewer : IModel3DViewer
    {
        public List<string> Calls { get; } = [];
        public string? BrokenModel { get; set; }
        public string? BrokenCall { get; set; }
        public (double X, double Y, double Z, double YCentre)? Posed { get; private set; }

        public Task Call(string function, object? argument)
        {
            if (function == BrokenCall) throw new InvalidOperationException("The viewer refused");
            Calls.Add(function);
            return Task.CompletedTask;
        }

        public Task Inset(object? element, string side) => Call("setInset", side);

        public Task<string> Load(string url, object mount)
        {
            Calls.Add("load");
            return Task.FromResult(
                BrokenModel is not null && url.Contains(BrokenModel) ? "Error: no such file" : "OK");
        }

        public Task Pose(double x, double y, double z, double yCentre)
        {
            Posed = (x, y, z, yCentre);
            Calls.Add("pose");
            return Task.CompletedTask;
        }
    }

    private readonly Speaker _speaker = new();
    private readonly SessionHarness _h = new();
    private readonly SlotManager _slots;

    public ReviewOfModelAndVoiceTests()
    {
        var voice = new VoiceAnnouncer(_h.Settings, _speaker, _h.Monitor);
        _slots = new SlotManager(_h.Services with { Voice = voice });
        _voice = voice;
        _h.Configure(1, s => s with { Voice = true });
    }

    private readonly VoiceAnnouncer _voice;

    public void Dispose()
    {
        _slots.Dispose();
        _h.Dispose();
    }

    private SlotSetup Setup => new(_slots, _h.Settings, _h.Services.Drivers);

    private int Times(string text) => _speaker.Said.Count(s => s == $"1, {text}");

    private void Hear(string text) => SessionHarness.Until(() =>
    {
        _voice.Watch(_slots);
        return Times(text) > 0;
    }, $"\"{text}\" to be said; heard {string.Join(" | ", _speaker.Said)}", 30);

    private static string Source(params string[] path)
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(folder!.FullName, "GS.Mounts.sln"))) folder = folder.Parent;
        return File.ReadAllText(Path.Combine([folder.FullName, .. path]));
    }

    // ---- 1: the view follows the theme ------------------------------------------------------------------

    [Fact]
    public void A_change_of_theme_is_told_to_whoever_draws_in_its_colours()
    {
        var script = Source("src", "GS.Mounts.WebUI", "wwwroot", "theme.js");

        var apply = Regex.Match(script, "function apply\\(name\\) \\{.*?\\n    \\}", RegexOptions.Singleline).Value;

        apply.ShouldContain("dispatchEvent(new Event('gsthemechange'))");
    }

    // ---- 2 and 5: the viewer ----------------------------------------------------------------------------

    private DateTime _now = new(2026, 11, 28, 12, 0, 0, DateTimeKind.Utc);

    private static readonly Model3DSettings Usual = new() { Mount = Model3DMount.Fork };

    private (Model3DSync Sync, Viewer Viewer) Made(Model3DSettings? settings = null)
    {
        var viewer = new Viewer();
        return (new Model3DSync(viewer, settings ?? Usual, AlignmentMode.GermanPolar, 51.5, () => _now), viewer);
    }

    private static Task Apply(Model3DSync sync, Model3DSettings settings, (AxisPosition, PierSide)? at = null) =>
        sync.Apply(settings, AlignmentMode.GermanPolar, 51.5, at, home: null, heading: "compass");

    [Fact]
    public async Task Going_back_from_a_model_that_would_not_load_clears_the_message()
    {
        var (sync, viewer) = Made();
        await Apply(sync, Usual);
        viewer.BrokenModel = "Reflector";

        await Apply(sync, Usual with { Ota = Model3DOta.Reflector });
        sync.Failure.ShouldNotBeNull();
        await Apply(sync, Usual);

        (sync.Failure, sync.Loaded).ShouldBe((null, true));
    }

    [Fact]
    public async Task A_model_that_would_not_load_is_tried_again_only_after_a_while()
    {
        var (sync, viewer) = Made();
        viewer.BrokenModel = "Refractor";

        await Apply(sync, Usual);
        await Apply(sync, Usual);
        viewer.Calls.Count(c => c == "load").ShouldBe(1);
        viewer.BrokenModel = null;
        _now += TimeSpan.FromSeconds(11);
        await Apply(sync, Usual);

        (sync.Failure, sync.Loaded).ShouldBe((null, true));
    }

    [Fact]
    public async Task A_change_the_viewer_refused_is_sent_again_and_its_message_then_goes()
    {
        var (sync, viewer) = Made();
        await Apply(sync, Usual);
        var red = Usual with { Color = "#ef6461" };
        viewer.BrokenCall = "setModelColor";

        await Should.ThrowAsync<InvalidOperationException>(() => Apply(sync, red));
        sync.Fail("The viewer refused");
        viewer.BrokenCall = null;
        _now += TimeSpan.FromSeconds(11);
        await Apply(sync, red);

        viewer.Calls.ShouldContain("setModelColor");
        (sync.Failure, sync.Loaded).ShouldBe((null, true));
    }

    [Fact]
    public async Task A_mount_not_connected_is_drawn_at_its_home_position()
    {
        var (sync, viewer) = Made();

        await Apply(sync, Usual);

        var home = DefaultPositions.Home(new AxisGeometry(new(AlignmentMode.GermanPolar, 51.5)));
        viewer.Posed.ShouldBe(Model3DScene.Pose(AlignmentMode.GermanPolar, 51.5, home, PierSide.East, Usual));
        viewer.Posed!.Value.Z.ShouldBe(-51.5);
    }

    [Fact]
    public async Task Nothing_is_sent_that_the_viewer_already_has()
    {
        var (sync, viewer) = Made();
        await Apply(sync, Usual, (new AxisPosition(90, 90), PierSide.East));
        viewer.Calls.Clear();

        await Apply(sync, Usual, (new AxisPosition(90, 90), PierSide.East));

        viewer.Calls.ShouldBeEmpty();
    }

    // ---- 3: a refused command ---------------------------------------------------------------------------

    [Fact]
    [Trait("Category", "Slow")]
    public void A_refused_command_does_not_swallow_the_end_of_a_slew()
    {
        _slots[1].Connect(1);
        _slots[1].Command(layer => layer.Tracking = true);
        _voice.Watch(_slots);
        var now = _slots[1].Mount.State.Read().RaDec;
        _slots[1].Command(layer => _ = layer.SlewToCoordinatesAsync(
            new EquatorialCoordinates((now.RightAscensionHours + 22.8) % 24, 60)));
        Hear("slewing to coordinates");
        var view = new MountDashboardViewModel(new SlotDirectory(_slots, _h.Settings).Panel(1));

        // A guide pulse is refused while the mount slews, and leaves the slew alone.
        view.Pulse(GuideDirection.North, 100).ShouldBeFalse();

        Hear("error");
        Hear("slewing complete");
    }

    // The field-of-view calculator is a sum on the page: nothing has been asked of the mount.
    [Fact]
    public void A_figure_missing_from_the_calculator_is_shown_and_not_spoken()
    {
        var view = new MountDashboardViewModel(new SlotDirectory(_slots, _h.Settings).Panel(1));
        view.FocalLengthMm = 0;

        view.CalculateCamera();
        view.ErrorMessage.ShouldNotBeNull();
        view.CalculateEyepiece();
        // Speech is queued: what is said last shows that all before it has been.
        _slots[1].Announce(MountAnnouncement.SettingsSaved);
        Hear("settings saved");

        Times("error").ShouldBe(0);
    }

    // ---- 4: waking --------------------------------------------------------------------------------------

    [Fact]
    public async Task Waking_does_not_say_the_mount_went_away()
    {
        _slots[1].Connect(1);
        Hear("connected");

        _slots[1].Suspend();
        await _slots[1].ResumeAsync().WaitAsync(TimeSpan.FromSeconds(20));
        // Speech is queued: what is said last shows that all before it has been.
        _slots[1].Announce(MountAnnouncement.SettingsSaved);
        Hear("settings saved");

        (Times("connected"), Times("disconnected")).ShouldBe((1, 0));
    }

    // ---- 7: disconnected elsewhere ----------------------------------------------------------------------

    [Fact]
    public void The_setup_page_notices_a_connection_made_or_ended_elsewhere()
    {
        _slots[1].Connect(1);
        var view = new SlotSetupViewModel(Setup, 1);
        view.Connected.ShouldBeTrue();
        view.DisplayName = "being typed";

        view.RefreshConnected().ShouldBeFalse();
        _slots[1].Disconnect(1);
        view.RefreshConnected().ShouldBeTrue();

        view.Connected.ShouldBeFalse();
        view.DisplayName.ShouldBe("being typed");
        Source("src", "GS.Mounts.WebUI", "Pages", "SlotSetup.razor").ShouldContain("RefreshConnected()");
    }
}
