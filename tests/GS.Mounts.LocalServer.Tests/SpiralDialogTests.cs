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
using System.Net.Sockets;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using GS.Mounts.Core.Astronomy;
using GS.Mounts.Core.Domain;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The spiral search dialog, after GSServer's Spiral Search window.</summary>
public sealed class SpiralDialogTests : IDisposable
{
    private readonly SessionHarness _h = new();

    public void Dispose() => _h.Dispose();

    private SlotDirectory Directory => new(_h.Slots, _h.Settings);

    // A quick simulator, tracking, and a little off the meridian, high in the sky.
    private MountDashboardViewModel Pointing()
    {
        _h.Configure(1, s => s with { DriverSettings = new JsonObject { ["maximumRate"] = 20, ["acceleration"] = 20 } });
        var view = new MountDashboardViewModel(Directory.Panel(1));
        view.ConnectCommand.Execute(null);
        view.ToggleTrackingCommand.Execute(null);
        // Wrapped, or the hour before 0 would be refused at some times of day.
        view.TargetRightAscension =
            Angles.Normalize24(At(view).RightAscensionHours - 1).ToString(CultureInfo.CurrentCulture);
        view.TargetDeclination = 60.ToString(CultureInfo.CurrentCulture);
        view.OpenGoTo();
        view.ConfirmSlew();
        view.ErrorMessage.ShouldBeNull();
        Arrive();
        return view;
    }

    private EquatorialCoordinates At(MountDashboardViewModel view)
    {
        view.Refresh();
        return view.State.Snapshot.ShouldNotBeNull().RaDec;
    }

    private bool Slewing => _h.Slots[1].Mount.Layer.Slewing;

    private void Arrive()
    {
        var waited = System.Diagnostics.Stopwatch.StartNew();
        while (Slewing)
        {
            waited.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(60), "the slew should have ended");
            Thread.Sleep(20);
        }
    }

    private static SpiralPointState[] States(MountDashboardViewModel view) =>
        [.. Enumerable.Range(0, 49).Select(view.SpiralStateOf)];

    [Fact]
    public void It_starts_as_GSServer_does()
    {
        var view = new MountDashboardViewModel(Directory.Panel(1));

        (view.SpiralWidthArcseconds, view.SpiralHeightArcseconds).ShouldBe((4800, 4800));
        view.SpiralLimits.ShouldBeTrue();
        view.SpiralDistanceDegrees.ShouldBe(0);
        view.FocalLengthMm.ShouldBe(1260);
        States(view).ShouldAllBe(s => s == SpiralPointState.Clear);
    }

    [Fact]
    public void New_lays_a_spiral_where_the_mount_points_without_moving_it()
    {
        var view = Pointing();

        view.SpiralNew();

        view.ErrorMessage.ShouldBeNull();
        Slewing.ShouldBeFalse();
        States(view).Count(s => s == SpiralPointState.Current).ShouldBe(1);
        view.SpiralStateOf(0).ShouldBe(SpiralPointState.Current);
        // Steps of 4800 seconds of arc at declination 60: the farthest corner and four tenths again.
        view.SpiralDistanceDegrees.ShouldBeInRange(4, 8);
    }

    [Fact]
    [Trait("Category", "Slow")]
    public void Points_gone_to_are_marked()
    {
        var view = Pointing();
        view.SpiralOut();
        Arrive();
        view.SpiralOut();
        Arrive();

        States(view)[..4].ShouldBe(
        [
            SpiralPointState.Visited, SpiralPointState.Visited, SpiralPointState.Current, SpiralPointState.Clear
        ]);
    }

    [Fact]
    public void A_point_can_be_gone_to_directly()
    {
        var view = Pointing();
        view.SpiralNew();
        var centre = At(view);

        view.SpiralGoTo(3);
        Arrive();

        view.ErrorMessage.ShouldBeNull();
        view.SpiralIndex.ShouldBe(3);
        view.SpiralStateOf(3).ShouldBe(SpiralPointState.Current);
        view.SpiralStateOf(0).ShouldBe(SpiralPointState.Visited);
        At(view).DeclinationDegrees.ShouldBe(centre.DeclinationDegrees + 4800.0 / 3600, 0.1);
        view.SpiralPoint(3).ShouldNotBeNull().DeclinationDegrees
            .ShouldBe(centre.DeclinationDegrees + 4800.0 / 3600, 0.05);
    }

    [Fact]
    public void Clear_forgets_it()
    {
        var view = Pointing();
        view.SpiralOut();
        Arrive();

        view.SpiralClear();

        view.SpiralDistanceDegrees.ShouldBe(0);
        view.SpiralPoint(0).ShouldBeNull();
        States(view).ShouldAllBe(s => s == SpiralPointState.Clear);
    }

    // As GSServer: a changed step takes effect at the next New.
    [Fact]
    public void A_changed_step_waits_for_New()
    {
        var view = Pointing();
        view.SpiralNew();
        var before = view.SpiralPoint(3)!.Value.DeclinationDegrees;

        view.SpiralHeightArcseconds = 600;

        view.SpiralPoint(3)!.Value.DeclinationDegrees.ShouldBe(before);
        view.SpiralNew();
        view.SpiralPoint(3)!.Value.DeclinationDegrees.ShouldBe(At(view).DeclinationDegrees + 600.0 / 3600, 0.05);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(36001)]
    public void A_step_outside_1_to_36000_arc_seconds_is_refused(int step)
    {
        var view = Pointing();
        view.SpiralWidthArcseconds = step;

        view.SpiralNew();

        view.ErrorMessage.ShouldNotBeNull().ShouldContain("36000");
        view.SpiralPoint(0).ShouldBeNull();
    }

    [Fact]
    public void New_is_refused_without_a_connection()
    {
        var view = new MountDashboardViewModel(Directory.Panel(1));

        view.SpiralNew();

        view.ErrorMessage.ShouldNotBeNull();
        view.SpiralPoint(0).ShouldBeNull();
    }

    // Limits off: no new spiral however far the mount has gone.
    [Fact]
    [Trait("Category", "Slow")]
    public void With_limits_off_the_spiral_stays_after_a_long_move()
    {
        var view = Pointing();
        view.SpiralWidthArcseconds = view.SpiralHeightArcseconds = 360;
        view.SpiralNew();
        var centre = view.SpiralPoint(0)!.Value;
        view.SpiralLimits = false;
        view.TargetDeclination = 40.ToString(CultureInfo.CurrentCulture);
        view.OpenGoTo();
        view.ConfirmSlew();
        Arrive();

        view.SpiralOut();
        Arrive();

        view.SpiralPoint(0)!.Value.ShouldBe(centre);
    }

    // ---- The field of view calculator, GSServer's figures ------------------------------------------------

    [Fact]
    public void The_camera_gives_the_step()
    {
        var view = new MountDashboardViewModel(Directory.Panel(1))
        {
            CameraWidthMm = 23.5, CameraHeightMm = 15.7, FocalLengthMm = 1000
        };

        view.CalculateCamera();

        (view.CalculatedWidth, view.CalculatedHeight).ShouldBe(((int)(23.5 * 3460 / 1000 * 60), (int)(15.7 * 3460 / 1000 * 60)));
        view.SpiralWidthArcseconds.ShouldBe(4800); // not until accepted
        view.AcceptCalculation();
        (view.SpiralWidthArcseconds, view.SpiralHeightArcseconds)
            .ShouldBe((view.CalculatedWidth, view.CalculatedHeight));
    }

    [Fact]
    public void The_eyepiece_gives_a_square()
    {
        var view = new MountDashboardViewModel(Directory.Panel(1)) { EyepieceStopMm = 27, FocalLengthMm = 1200 };

        view.CalculateEyepiece();

        var expected = (int)(27.0 / 1200 * 57.3 * 3600);
        (view.CalculatedWidth, view.CalculatedHeight).ShouldBe((expected, expected));
    }

    [Fact]
    public void Nothing_is_taken_from_an_empty_calculation()
    {
        var view = new MountDashboardViewModel(Directory.Panel(1)) { FocalLengthMm = 0 };

        view.CalculateCamera();
        view.AcceptCalculation();

        view.ErrorMessage.ShouldNotBeNull();
        view.SpiralWidthArcseconds.ShouldBe(4800);
    }

    // ---- The page --------------------------------------------------------------------------------------

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_button_is_in_Actions_and_the_dialog_waits_for_it(bool canSlew)
    {
        _h.Configure(1, s => canSlew
            ? s
            : s with { DriverSettings = new JsonObject { ["capabilities"] = new JsonObject { ["canSlewAsync"] = false } } });
        _h.Slots[1].Connect(1);
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(
            port, Directory, _h.Monitor, new CircuitTracker(_h.Clock));
        using var client = new HttpClient { BaseAddress = host.Address };

        var page = WebUtility.HtmlDecode(await client.GetStringAsync("/mount/1"));

        string Card(string name) => Regex.Match(page, $"<section class=\"{name}\"[^>]*>(.*?)</section>",
            RegexOptions.Singleline).Groups[1].Value;
        var button = Regex.Match(Card("card-actions"), "<button[^>]*class=\"spiral-open\"[^>]*>(.*?)</button>",
            RegexOptions.Singleline);
        button.Success.ShouldBeTrue();
        button.Groups[1].Value.ShouldContain("<svg");
        button.Groups[1].Value.ShouldContain("Spiral search");
        button.Value[..button.Value.IndexOf('>')].Contains("disabled").ShouldBe(!canSlew);
        Card("move").ShouldNotContain("spiral");
        page.ShouldNotContain("spiral-dialog");
    }
}
