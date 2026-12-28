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
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Core.Domain;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.Model3D;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The coordinates on the front of the 3D view, as in GS Point3D Web.</summary>
public sealed class Model3DCoordinateTests : IDisposable
{
    private readonly SessionHarness _h = new();

    public void Dispose() => _h.Dispose();

    private void Choose(Func<Model3DSettings, Model3DSettings> change) =>
        _h.Settings.UpdateSlot(1, s => s with { Model3D = change(s.Model3D) });

    // Off until chosen, so a test of what shows chooses it.
    private void ShowEach() =>
        Choose(s => s with { Coordinates = CoordinatesLayout.Individual, ShowMountState = true });

    private async Task<string> Page(string path = "/mount/1", bool connected = true)
    {
        // These pages are one of its clients, so the button offers to leave.
        if (connected) _h.Slots[1].Connect(MountPanel.Client);
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(
            port, new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock),
            setup: new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers));
        using var client = new HttpClient { BaseAddress = host.Address };
        return WebUtility.HtmlDecode(await client.GetStringAsync(path));
    }

    // The front of the card: everything before its back.
    private static string Front(string page)
    {
        var card = page.IndexOf("model3d-card", StringComparison.Ordinal);
        var front = page.IndexOf("class=\"face front\"", card, StringComparison.Ordinal);
        var back = page.IndexOf("class=\"face back\"", front, StringComparison.Ordinal);
        return page[front..back];
    }

    private static string[] Labels(string front) =>
        [.. Regex.Matches(front, "<(?:span class=\"label\"|dt)[^>]*>(Ra|Dec|Az|Alt|Lha|Lst)<").Select(m => m.Groups[1].Value)];

    // Every button on the front, to the end of its opening tag. The compass is the only one the card has there.
    private static string[] Buttons(string front) => [.. Regex.Matches(front, "<button\\b[^>]*>").Select(m => m.Value)];

    // Nothing on the front to connect or leave by.
    private static void HasNoConnectionButton(string front) =>
        Buttons(front).ShouldHaveSingleItem().ShouldContain("class=\"heading ");

    // ---- The choices ------------------------------------------------------------------------------------

    [Fact]
    public void They_start_off_with_the_mount_s_state_off_and_Ra_in_hours()
    {
        var chosen = new Model3DSettings();

        (chosen.Coordinates, chosen.ShowMountState, chosen.RaInDegrees)
            .ShouldBe((CoordinatesLayout.ButtonOnly, false, false));
        (chosen.ShowRa, chosen.ShowDec, chosen.ShowAz, chosen.ShowAlt, chosen.ShowLha, chosen.ShowLst)
            .ShouldBe((true, true, true, true, true, true));
    }

    [Fact]
    public void They_are_saved_with_the_mount_and_a_layout_unknown_is_refused()
    {
        Choose(s => s with
        {
            Coordinates = CoordinatesLayout.Grid, Grid = false, GridSide = GridPosition.Bottom, ShowAz = false,
            RaInDegrees = true, ShowMountState = false
        });
        var saved = _h.Settings.GetSlot(1).Model3D;

        (saved.Coordinates, saved.GridSide, saved.ShowAz, saved.RaInDegrees, saved.ShowMountState)
            .ShouldBe((CoordinatesLayout.Grid, GridPosition.Bottom, false, true, false));
        Should.Throw<SettingsException>(() => Choose(s => s with { Coordinates = (CoordinatesLayout)9 }));
        Should.Throw<SettingsException>(() => Choose(s => s with { GridSide = (GridPosition)9 }));
    }

    // ---- The front --------------------------------------------------------------------------------------

    [Fact]
    public async Task A_mount_with_nothing_chosen_shows_no_coordinates_and_no_connection_button()
    {
        var front = Front(await Page());

        Labels(front).ShouldBeEmpty();
        front.ShouldNotContain("mount-state");
        front.ShouldNotContain("class=\"coord-grid");
        HasNoConnectionButton(front);
    }

    [Fact]
    public async Task Each_coordinate_shows_on_its_own_with_the_state_beneath()
    {
        ShowEach();

        var front = Front(await Page());

        front.ShouldContain("class=\"coords\"");
        Labels(front).ShouldBe(["Ra", "Dec", "Az", "Alt", "Lha", "Lst"]);
        Regex.IsMatch(front, @"\d\dh \d\d:\d\d\.\d\d").ShouldBeTrue("Ra in hours");
        var state = Regex.Match(front, "<div class=\"mount-state[^\"]*\".*", RegexOptions.Singleline).Value;
        foreach (var words in new[] { "Tracking", "Slewing", "Parked", "At home", "Guiding", "Pier side", "UTC" })
            state.ShouldContain(words);
        HasNoConnectionButton(front);
        front.ShouldNotContain("class=\"coord-grid");
    }

    [Theory]
    [InlineData(GridPosition.Left, "pos-left", "at-bottom-right")]
    [InlineData(GridPosition.Right, "pos-right", "at-bottom-left")]
    [InlineData(GridPosition.Top, "pos-top horizontal", "at-bottom-right")]
    [InlineData(GridPosition.Bottom, "pos-bottom horizontal", "at-top-right")]
    public async Task A_grid_puts_them_in_one_panel_on_that_edge(GridPosition side, string classes, string compass)
    {
        Choose(s => s with
        {
            Coordinates = CoordinatesLayout.Grid, GridSide = side, Heading = true, ShowMountState = true
        });

        var front = Front(await Page());

        front.ShouldContain($"class=\"coord-grid {classes}");
        Labels(front).Length.ShouldBe(6);
        front.ShouldContain("At home");
        front.ShouldContain($"heading {compass}");
        front.ShouldNotContain("class=\"coords\"");
    }

    [Fact]
    public async Task Button_only_shows_no_coordinates_and_no_connection_button()
    {
        Choose(s => s with { Coordinates = CoordinatesLayout.ButtonOnly });

        var front = Front(await Page());

        Labels(front).ShouldBeEmpty();
        front.ShouldNotContain("mount-state");
        HasNoConnectionButton(front);
    }

    [Fact]
    public async Task What_is_unticked_is_left_off_and_Ra_may_show_in_degrees()
    {
        ShowEach();
        Choose(s => s with { ShowDec = false, ShowLst = false, ShowMountState = false, RaInDegrees = true });

        var front = Front(await Page());

        Labels(front).ShouldBe(["Ra", "Az", "Alt", "Lha"]);
        front.ShouldNotContain("mount-state");
        Regex.IsMatch(front, @"\d\dh \d\d:").ShouldBeFalse("Ra still in hours");
    }

    [Fact]
    public async Task A_mount_not_connected_shows_no_state_and_no_connection_button()
    {
        ShowEach();

        var front = Front(await Page("/mount/1/model", connected: false));

        HasNoConnectionButton(front);
        front.ShouldContain("--");
        front.ShouldNotContain("mount-state");
    }

    [Fact]
    public async Task The_mount_s_state_can_show_without_any_coordinates()
    {
        Choose(s => s with { ShowMountState = true });

        var front = Front(await Page());

        Labels(front).ShouldBeEmpty();
        front.ShouldContain("class=\"mount-state");
        front.ShouldContain("At home");
    }

    [Theory]
    [InlineData(CoordinatesLayout.Individual)]
    [InlineData(CoordinatesLayout.Grid)]
    public async Task Each_part_of_the_state_can_be_left_off(CoordinatesLayout layout)
    {
        Choose(s => s with
        {
            Coordinates = layout, ShowMountState = true, ShowTracking = false, ShowParked = false, ShowUtc = false,
            ShowGuiding = false
        });

        var front = Front(await Page());

        foreach (var words in new[] { "Slewing", "At home", "Pier side" })
            front.ShouldContain(words);
        foreach (var words in new[] { ">Tracking<", ">Parked<", ">Guiding<", ">UTC<" })
            front.ShouldNotContain(words);
    }

    [Fact]
    public async Task The_back_offers_each_part_of_the_state_once_it_is_shown()
    {
        string Options(string page) => page[page.IndexOf("class=\"face back\"", StringComparison.Ordinal)..];

        var off = Options(await Page());
        off.ShouldContain("Show on the front");
        off.ShouldNotContain("Pier side");
        Choose(s => s with { ShowMountState = true });
        var on = Options(await Page(connected: false));

        foreach (var words in new[] { "Tracking", "Slewing", "Parked", "At home", "Guiding", "Pier side", "UTC" })
            on.ShouldContain(words);
    }

    // ---- The back ---------------------------------------------------------------------------------------

    [Fact]
    public async Task The_back_offers_the_layouts_the_items_and_Ra_s_units()
    {
        ShowEach();

        var page = await Page();

        var options = page[page.IndexOf("class=\"face back\"", StringComparison.Ordinal)..];
        var layouts = Regex.Matches(options, "<button [^>]*role=\"radio\"[^>]*>.*?</button>", RegexOptions.Singleline)
            .Select(m => Regex.Match(m.Value, "<span class=\"layout-name\">([^<]*)</span>").Groups[1].Value).ToArray();
        layouts.ShouldBe(["Individual", "Left", "Right", "Top", "Bottom", "Button only"]);
        Regex.Matches(options, "<button [^>]*role=\"radio\"[^>]*aria-checked=\"true\"").Count.ShouldBe(1);
        foreach (var words in new[] { "Coordinates on the front", "Mount state", "Ra shown in", "Hours", "Degrees" })
            options.ShouldContain(words);
    }

    // ---- The viewer makes room --------------------------------------------------------------------------

    private sealed class Viewer : IModel3DViewer
    {
        public List<(object? Element, string Side)> Insets { get; } = [];

        public Task Call(string function, object? argument) => Task.CompletedTask;
        public Task Inset(object? element, string side)
        {
            Insets.Add((element, side));
            return Task.CompletedTask;
        }
        public Task<string> Load(string url, object mount) => Task.FromResult("OK");
        public Task Pose(double x, double y, double z, double yCentre) => Task.CompletedTask;
    }

    [Fact]
    public async Task The_model_moves_clear_of_a_grid_and_back_again()
    {
        var viewer = new Viewer();
        var settings = new Model3DSettings();
        var sync = new Model3DSync(viewer, settings, AlignmentMode.GermanPolar, 51.5, () => DateTime.UtcNow);
        Task Apply(Model3DSettings chosen) =>
            sync.Apply(chosen, AlignmentMode.GermanPolar, 51.5, null, null, "compass", "panel");

        await Apply(settings);
        viewer.Insets.ShouldBeEmpty();
        var grid = settings with { Coordinates = CoordinatesLayout.Grid };
        await Apply(grid);
        await Apply(grid);
        await Apply(grid with { GridSide = GridPosition.Top });
        await Apply(settings);

        viewer.Insets.ShouldBe([("panel", "left"), ("panel", "top"), (null, "")]);
    }
}
