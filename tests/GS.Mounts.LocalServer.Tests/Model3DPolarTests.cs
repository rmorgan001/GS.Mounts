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
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Domain;
using GS.Mounts.WebUI.Model3D;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The polar error lines of the 3D view (spec section 13, part 9).</summary>
public sealed class Model3DPolarTests
{
    private sealed class Viewer : IModel3DViewer
    {
        public List<(string Function, object? Argument)> Calls { get; } = [];

        public Task Call(string function, object? argument)
        {
            Calls.Add((function, argument));
            return Task.CompletedTask;
        }

        public Task Inset(object? element, string side) => Task.CompletedTask;
        public Task<string> Load(string url, object mount) => Task.FromResult("OK");
        public Task Pose(double x, double y, double z, double yCentre) => Task.CompletedTask;
    }

    private static string Label(PolarErrorState error, double scale) => $"{error.TotalArcsec:0}″ ×{scale:0}";

    [Fact]
    public void The_error_is_drawn_sixty_times_larger_unless_that_would_be_a_wide_angle()
    {
        Model3DScene.PolarScale(new PolarErrorState(120, 60)).ShouldBe(60);
        Model3DScene.PolarScale(new PolarErrorState(0, 0)).ShouldBe(60);
        var large = new PolarErrorState(3 * 3600, 4 * 3600);
        (Model3DScene.PolarScale(large) * large.TotalArcsec / 3600).ShouldBe(Model3DScene.PolarMaxDrawnDegrees, 1e-9);
    }

    [Fact]
    public void The_total_is_the_angle_between_the_poles()
    {
        new PolarErrorState(180, -240).TotalArcsec.ShouldBe(300, 1e-9);
    }

    [Fact]
    public void Nothing_is_drawn_unless_the_error_is_known_asked_for_and_the_mount_has_a_polar_axis()
    {
        var error = new PolarErrorState(120, 60);
        var on = new Model3DSettings();

        Model3DScene.Polar(null, on, AlignmentMode.GermanPolar, "pole", Label).ShouldBeNull();
        Model3DScene.Polar(error, on with { ShowPolarError = false }, AlignmentMode.GermanPolar, "pole", Label).ShouldBeNull();
        Model3DScene.Polar(error, on, AlignmentMode.AltAz, "pole", Label).ShouldBeNull();
        var drawn = Model3DScene.Polar(error, on, AlignmentMode.GermanPolar, "pole", Label)!;
        (drawn.East, drawn.High, drawn.Scale, drawn.PoleLabel).ShouldBe((120, 60, 60, "pole"));
        drawn.AxisLabel.ShouldBe("134″ ×60");
        Model3DScene.Polar(error, on, AlignmentMode.Polar, "pole", Label).ShouldNotBeNull();
    }

    [Fact]
    public void The_polar_lines_are_on_by_default()
    {
        new Model3DSettings().ShowPolarError.ShouldBeTrue();
    }

    [Fact]
    public async Task The_viewer_is_told_of_the_lines_when_they_appear_change_and_go_and_not_otherwise()
    {
        var viewer = new Viewer();
        var settings = new Model3DSettings();
        var sync = new Model3DSync(viewer, settings, AlignmentMode.GermanPolar, 51.5, () => DateTime.UtcNow);
        Task Apply(Model3DPolar? polar) => sync.Apply(settings, AlignmentMode.GermanPolar, 51.5, null, null, "compass", "panel", false, polar);
        var first = new Model3DPolar(120, 60, 60, "pole", "axis");

        await Apply(null);
        await Apply(first);
        await Apply(first with { });
        await Apply(first with { East = 90 });
        await Apply(null);
        await Apply(null);

        viewer.Calls.Where(c => c.Function == "setPolarError").Select(c => c.Argument).ShouldBe([first, first with { East = 90 }, null]);
    }

    [Fact]
    public async Task The_lines_are_sent_after_the_model_is_loaded()
    {
        var viewer = new Viewer();
        var settings = new Model3DSettings();
        var sync = new Model3DSync(viewer, settings, AlignmentMode.GermanPolar, 51.5, () => DateTime.UtcNow);

        await sync.Apply(settings with { Mount = Model3DMount.Heq5Pro }, AlignmentMode.GermanPolar, 51.5, null, null, "compass", "panel", false,
            new Model3DPolar(1, 1, 60, "pole", "axis"));

        sync.Loaded.ShouldBeTrue();
        viewer.Calls.Last().Function.ShouldBe("setPolarError");
    }

    [Fact]
    public void Every_text_of_the_lines_is_in_every_language()
    {
        var folder = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(folder, "GS.Mounts.sln"))) folder = Path.GetDirectoryName(folder)!;
        foreach (var file in Directory.GetFiles(Path.Combine(folder, "src", "GS.Mounts.Localization"), "Strings*.resx"))
        {
            var text = File.ReadAllText(file);
            foreach (var name in new[] { "Model3DPolarError", "TipModel3DPolarError", "Model3DPolarPole", "Model3DPolarAxis" })
                text.ShouldContain($"name=\"{name}\"", Case.Sensitive, $"{Path.GetFileName(file)} {name}");
        }
    }

    [Fact]
    public void The_viewer_has_the_function_the_page_calls()
    {
        var folder = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(folder, "GS.Mounts.sln"))) folder = Path.GetDirectoryName(folder)!;
        var script = File.ReadAllText(Path.Combine(folder, "src", "GS.Mounts.WebUI", "wwwroot", "model3d", "model3d.js"));

        script.ShouldContain("export function setPolarError(viewer, data)");
        script.ShouldContain("drawPolarError()");
    }
}
