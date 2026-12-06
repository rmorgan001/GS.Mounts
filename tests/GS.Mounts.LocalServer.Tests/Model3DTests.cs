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
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The 3D view of a mount, ported from GS Point3D Web.</summary>
public sealed class Model3DTests : IDisposable
{
    private readonly SessionHarness _h = new();

    public void Dispose() => _h.Dispose();

    private SlotSetup Setup => new(_h.Slots, _h.Settings, _h.Services.Drivers);

    // ---- Where the model's axes stand -------------------------------------------------------------------

    private static (double X, double Y, double Z, double YCentre) Pose(
        AlignmentMode mode, double latitude, double axis1, double axis2, PierSide side,
        Model3DSettings? settings = null) =>
        Model3DScene.Pose(mode, latitude, new AxisPosition(axis1, axis2), side, settings ?? new Model3DSettings());

    // The viewer's axes are the mount's application angles; the offsets are GSServer's (X: Dec + 90, Y: RA - 90).
    [Theory]
    [InlineData(30, 45, PierSide.East, 45.0, -60.0)]
    [InlineData(30, 45, PierSide.Unknown, 45.0, -60.0)]
    // Through the pole: the same axis angles, reported the other side.
    [InlineData(210, 135, PierSide.West, -45.0, 120.0)]
    public void A_northern_German_mount_is_drawn_at_its_axis_angles(
        double axis1, double axis2, PierSide side, double x, double y)
    {
        var pose = Pose(AlignmentMode.GermanPolar, 51.5, axis1, axis2, side);

        Turn(pose.X).ShouldBe(Turn(x), 1e-6);
        Turn(pose.Y).ShouldBe(Turn(y), 1e-6);
        (pose.Z, pose.YCentre).ShouldBe((-51.5, -102));
    }

    // At the pole the sky position says nothing of the RA axis; the model must still show where it is.
    [Fact]
    public void At_the_pole_the_model_still_shows_how_the_RA_axis_stands()
    {
        var home = Pose(AlignmentMode.GermanPolar, 51.5, 90, 90, PierSide.East);
        var turned = Pose(AlignmentMode.GermanPolar, 51.5, 40, 90, PierSide.East);

        Turn(home.Y).ShouldBe(0, 1e-6);
        Turn(turned.Y).ShouldBe(Turn(-50), 1e-6);
    }

    [Fact]
    public void A_southern_German_mount_turns_its_RA_axis_the_other_way()
    {
        // Mount angles in the south: application (30, -45) east side is mount (210, ...) by AxisGeometry.
        var mount = new Core.Pointing.AxisGeometry(new(AlignmentMode.GermanPolar, -33.5))
            .AppToMount(new AxisPosition(30, 45));

        var pose = Pose(AlignmentMode.GermanPolar, -33.5, mount.Axis1Degrees, mount.Axis2Degrees, PierSide.East);

        pose.Z.ShouldBe(-33.5);
        Turn(pose.Y).ShouldBe(Turn(60), 1e-6);
    }

    [Fact]
    public void An_altazimuth_mount_is_drawn_at_its_azimuth_and_altitude()
    {
        var pose = Pose(AlignmentMode.AltAz, 51.5, 120, 30, PierSide.East);

        (Turn(pose.X), Turn(pose.Y), pose.Z, pose.YCentre).ShouldBe((Turn(-30), Turn(210), -90, 0));
    }

    [Fact]
    public void The_adjustments_are_added()
    {
        var plain = Pose(AlignmentMode.GermanPolar, 51.5, 30, 45, PierSide.East);

        var adjusted = Pose(AlignmentMode.GermanPolar, 51.5, 30, 45, PierSide.East,
            new Model3DSettings { RaAdjust = 5, DecAdjust = -3 });

        (adjusted.X - plain.X, adjusted.Y - plain.Y).ShouldBe((-3, 5));
    }

    [Fact]
    public void The_pier_is_the_viewer_s_to_build_at_the_height_and_pivot_chosen()
    {
        var usual = Model3DScene.MountInfo(new Model3DSettings(), AlignmentMode.GermanPolar, 51.5);
        var chosen = Model3DScene.MountInfo(new Model3DSettings { PierHeight = 700, PierPivot = 200 }, AlignmentMode.GermanPolar, 51.5);

        ((int)usual.GetType().GetProperty("pierHeight")!.GetValue(usual)!).ShouldBe(500);
        ((int)usual.GetType().GetProperty("pierPivot")!.GetValue(usual)!).ShouldBe(130);
        ((int)chosen.GetType().GetProperty("pierHeight")!.GetValue(chosen)!).ShouldBe(700);
        ((int)chosen.GetType().GetProperty("pierPivot")!.GetValue(chosen)!).ShouldBe(200);
    }

    [Fact]
    public void A_new_pier_loads_the_model_again()
    {
        var plain = new Model3DSettings { Mount = Model3DMount.Fork };
        Model3DScene.ModelKey(plain with { PierHeight = 600 }, AlignmentMode.GermanPolar, 51.5)
            .ShouldNotBe(Model3DScene.ModelKey(plain, AlignmentMode.GermanPolar, 51.5));
        Model3DScene.ModelKey(plain with { PierPivot = 90 }, AlignmentMode.GermanPolar, 51.5)
            .ShouldNotBe(Model3DScene.ModelKey(plain, AlignmentMode.GermanPolar, 51.5));
    }

    [Theory]
    [InlineData(99, false)]
    [InlineData(100, true)]
    [InlineData(1000, true)]
    [InlineData(1001, false)]
    public void The_pier_height_has_limits(int height, bool allowed) =>
        SettingsValidator.Check(SessionHarness.Simulated(1) with { Model3D = new Model3DSettings { PierHeight = height } })
            .Any(p => p.Path == "model3d").ShouldBe(!allowed);

    [Theory]
    [InlineData(-1, false)]
    [InlineData(0, true)]
    [InlineData(500, true)]
    [InlineData(501, false)]
    public void The_pier_pivot_has_limits(int pivot, bool allowed) =>
        SettingsValidator.Check(SessionHarness.Simulated(1) with { Model3D = new Model3DSettings { PierPivot = pivot } })
            .Any(p => p.Path == "model3d").ShouldBe(!allowed);

    private static double Turn(double degrees) => Math.Round(((degrees % 360) + 360) % 360, 6) % 360;

    // ---- Which model ------------------------------------------------------------------------------------

    [Theory]
    [InlineData(AlignmentMode.GermanPolar, Model3DMount.Eq6rPro, true)]
    [InlineData(AlignmentMode.GermanPolar, Model3DMount.Fork, false)]
    [InlineData(AlignmentMode.AltAz, Model3DMount.Am5, true)]
    [InlineData(AlignmentMode.AltAz, Model3DMount.Eq6rPro, false)]
    [InlineData(AlignmentMode.Polar, Model3DMount.Fork, true)]
    [InlineData(AlignmentMode.Polar, Model3DMount.Am5, false)]
    public void The_parts_are_assembled_where_the_real_mount_works_that_way(
        AlignmentMode mode, Model3DMount mount, bool assembled) =>
        Model3DScene.ShowsAssembly(mode, mount).ShouldBe(assembled);

    [Theory]
    [InlineData(Model3DOta.Refractor, AlignmentMode.AltAz, ForkSide.Left, "RefractorAltAz.obj")]
    [InlineData(Model3DOta.Newtonian, AlignmentMode.AltAz, ForkSide.Left, "ReflectorAltAz.obj")]
    [InlineData(Model3DOta.MaksutovCassegrain, AlignmentMode.GermanPolar, ForkSide.Left, "SchmidtCassegrain.obj")]
    [InlineData(Model3DOta.Refractor, AlignmentMode.Polar, ForkSide.Right, "DualTelescopePolarRight.obj")]
    public void The_usual_model_follows_the_telescope(
        Model3DOta ota, AlignmentMode mode, ForkSide side, string file) =>
        Model3DScene.ModelUrl(new Model3DSettings { Ota = ota, ForkSide = side }, mode)
            .ShouldBe("/_content/GS.Mounts.WebUI/model3d/models/" + file);

    [Fact]
    public void Every_file_named_is_there()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(folder!.FullName, "GS.Mounts.sln"))) folder = folder.Parent;
        var root = Path.Combine(folder.FullName, "src", "GS.Mounts.WebUI", "wwwroot");

        var urls =
            (from ota in Enum.GetValues<Model3DOta>()
             from mode in Enum.GetValues<AlignmentMode>()
             from side in Enum.GetValues<ForkSide>()
             select Model3DScene.ModelUrl(new Model3DSettings { Ota = ota, ForkSide = side }, mode))
            .Concat(Model3DScene.Backgrounds.Where(b => b.File is not null)
                .Select(b => Model3DScene.Folder + "backgrounds/" + b.File));

        foreach (var url in urls.Distinct())
            File.Exists(Path.Combine(root, url.Replace("/_content/GS.Mounts.WebUI/", "").Replace('/', Path.DirectorySeparatorChar)))
                .ShouldBeTrue(url);
    }

    // ---- The choices ------------------------------------------------------------------------------------

    [Fact]
    public void A_mount_starts_with_GS_Point3D_Web_s_choices()
    {
        var chosen = new SlotSettings { Slot = 1 }.Model3D;

        (chosen.Mount, chosen.Ota, chosen.Support, chosen.OtaSize)
            .ShouldBe((Model3DMount.Eq6rPro, Model3DOta.Refractor, Model3DSupport.MediumTripod, 100));
        (chosen.Color, chosen.Background, chosen.Grid, chosen.Heading, chosen.Cardinals, chosen.LetterSize)
            .ShouldBe(("#52b788", "NorthAmerica", true, false, false, LetterSize.Large));
        chosen.Camera.ShouldBeNull();
    }

    [Fact]
    public void The_choices_are_saved_with_the_mount()
    {
        var chosen = new Model3DSettings
        {
            Mount = Model3DMount.Am5, Ota = Model3DOta.Newtonian, Color = "#112233", Background = "Stars",
            Grid = false, RaAdjust = 7, Camera = new Model3DCamera(1, 2, 3, 4, 5, 6)
        };

        _h.Settings.UpdateSlot(1, s => s with { Model3D = chosen });

        _h.Settings.GetSlot(1).Model3D.ShouldBe(chosen);
    }

    [Theory]
    [InlineData("colour")]
    [InlineData("background")]
    [InlineData("size")]
    [InlineData("adjust")]
    [InlineData("camera")]
    [InlineData("none")]
    public void A_choice_that_cannot_be_drawn_is_refused(string wrong)
    {
        var bad = new Model3DSettings();
        bad = wrong switch
        {
            "colour" => bad with { Color = "green" },
            "background" => bad with { Background = "Elsewhere" },
            "size" => bad with { OtaSize = 33 },
            "adjust" => bad with { DecAdjust = 91 },
            "camera" => bad with { Camera = new Model3DCamera(double.NaN, 0, 0, 0, 0, 0) },
            _ => null!
        };

        Should.Throw<SettingsException>(() => _h.Settings.UpdateSlot(1, s => s with { Model3D = bad }));
    }

    [Fact]
    public void Choices_made_on_the_card_are_not_undone_by_an_open_setup_page()
    {
        var view = new SlotSetupViewModel(Setup, 1);
        _h.Settings.UpdateSlot(1, s => s with { Model3D = s.Model3D with { Grid = false } });

        view.Save().ShouldBeTrue(view.ErrorMessage);

        _h.Settings.GetSlot(1).Model3D.Grid.ShouldBeFalse();
    }

    // ---- The pages --------------------------------------------------------------------------------------

    private async Task<(string Page, HttpStatusCode Status)[]> Get(params string[] paths)
    {
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(
            port, new SlotDirectory(_h.Slots, _h.Settings, sites: _h.Sites), _h.Monitor, new CircuitTracker(_h.Clock),
            setup: Setup);
        using var client = new HttpClient { BaseAddress = host.Address };
        var got = new List<(string, HttpStatusCode)>();
        foreach (var path in paths)
        {
            var response = await client.GetAsync(path);
            got.Add((WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync()), response.StatusCode));
        }
        return [.. got];
    }

    private static string Card(string page) => Regex.Match(
        page, "<section class=\"model3d-card[^\"]*\".*?</section>", RegexOptions.Singleline).Value;

    [Fact]
    public async Task The_mount_s_page_has_the_card_beside_the_hand_control()
    {
        _h.Slots[1].Connect(1);

        var page = (await Get("/mount/1"))[0].Page;

        var card = Card(page);
        card.ShouldNotBeEmpty();
        card.ShouldContain("3D Model");
        card.ShouldContain("<canvas");
        card.ShouldContain("href=\"mount/1/model\"");
        // Its options are on the back, out of reach until turned over.
        Regex.IsMatch(card, "<div class=\"face back\"[^>]*inert").ShouldBeTrue(card);
        card.ShouldContain("class=\"model3d-options\"");
        var at = page.IndexOf("model3d-card", StringComparison.Ordinal);
        at.ShouldBeGreaterThan(page.IndexOf("class=\"move\"", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_view_has_a_window_of_its_own_connected_or_not(bool connected)
    {
        if (connected) _h.Slots[1].Connect(1);

        var page = (await Get("/mount/1/model"))[0].Page;

        Card(page).ShouldContain("<canvas");
        page.ShouldContain("GS Mount 1");
        page.ShouldNotContain("<nav");
        Card(page).ShouldNotContain("href=\"mount/1/model\"");
    }

    [Fact]
    public async Task The_choices_are_on_the_back_of_the_card_and_not_on_the_setup_page()
    {
        _h.Slots[1].Connect(1);

        var got = await Get("/mount/1", "/mount/1/setup");

        var card = Card(got[0].Page);
        foreach (var words in new[]
                 {
                     "Mount", "Telescope", "Support", "OTA size", "Model color", "Background", "Ground grid",
                     "Compass heading", "Distant N E S W", "RA adjust (°)", "Dec adjust (°)", "Sky-Watcher EQ6-R Pro",
                     "North America nebula", "Save current view"
                 })
            card.ShouldContain(words);
        got[1].Page.ShouldNotContain("model3d-options");
        got[1].Page.ShouldNotContain("3D Model</h3>");
    }

    [Theory]
    [InlineData("model3d.js")]
    [InlineData("babylon.custom.min.js")]
    [InlineData("compassN.png")]
    [InlineData("compassS.png")]
    [InlineData("models/Refractor.obj")]
    [InlineData("backgrounds/NorthAmerica.jpg")]
    public async Task The_viewer_s_files_are_served(string file) =>
        (await Get("/_content/GS.Mounts.WebUI/model3d/" + file))[0].Status.ShouldBe(HttpStatusCode.OK);
}
