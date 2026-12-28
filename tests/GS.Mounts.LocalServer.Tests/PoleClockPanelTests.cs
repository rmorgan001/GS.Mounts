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
using GS.Mounts.Core.Astronomy;
using GS.Mounts.Core.Domain;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The pole-star clock as the Polar tab gets it from a mount's panel, and the turn of RA to home.</summary>
public sealed class PoleClockPanelTests : IDisposable
{
    private readonly SessionHarness _h = new();

    public void Dispose() => _h.Dispose();

    private Abstractions.Ui.IMountPanel Panel() => new SlotDirectory(_h.Slots, _h.Settings, sites: _h.Sites).Panel(1);

    [Fact]
    public void The_clock_works_without_a_connected_mount()
    {
        var before = DateTime.UtcNow;
        var state = Panel().ReadPoleClock();
        var after = DateTime.UtcNow;

        state.Available.ShouldBeTrue();
        state.Reading!.Star.ShouldBe(PoleStar.Polaris);
        (state.LatitudeDegrees, state.LongitudeDegrees).ShouldBe((51.5, 0));
        state.RaOffsetFromHomeDegrees.ShouldBeNull();
        state.RaAwayFromHome.ShouldBeFalse();
        // The clock's time is that of the reading: between the times taken either side of it, however long it took.
        state.Utc.ShouldBeInRange(before, after);
    }

    [Fact]
    public void A_site_in_the_south_gives_sigma_octantis()
    {
        _h.Configure(1, s => s with { Site = new ObservingSite(-33.9, 151.2, 0) });

        Panel().ReadPoleClock().Reading!.Star.ShouldBe(PoleStar.SigmaOctantis);
    }

    [Fact]
    public void The_settings_saved_on_the_card_are_used()
    {
        var inverted = Panel().ReadPoleClock().Reading!;
        _h.Settings.UpdateSlot(1, s => s with
        {
            Polar = s.Polar with { PoleClock = s.Polar.PoleClock with { Orientation = ImageOrientation.Erect, Display = ClockDisplay.Both } }
        });

        var state = Panel().ReadPoleClock();

        state.Settings.Display.ShouldBe(ClockDisplay.Both);
        Angles.Normalize360(inverted.DialAngleDegrees - state.Reading!.DialAngleDegrees).ShouldBe(180, 0.5);
    }

    [Fact]
    public void The_site_is_named_from_the_slot_site_setting()
    {
        var site = _h.Sites.Create(new(" Hilltop", 52, -1.5, 100));
        _h.Configure(1, s => s with { Site = SlotSite.LinkedTo(site.Id) });

        var state = Panel().ReadPoleClock();

        state.SiteName.ShouldBe("Hilltop");
        state.LatitudeDegrees.ShouldBe(52);
    }

    [Fact]
    public void A_connected_mount_says_where_its_ra_axis_is_and_the_turn_brings_it_home()
    {
        var session = _h.Session();
        session.Connect(1);
        var panel = Panel();
        session.Command(layer => layer.Tracking = true);
        // Turned away from home by the hand controller's way: the axis is moved a little, then stopped.
        session.Command(layer => layer.MoveAxis(Axis.Axis1, 4));
        SessionHarness.Until(() => Math.Abs(panel.ReadPoleClock().RaOffsetFromHomeDegrees ?? 0) > 3, "the axis to turn");
        session.Command(layer => layer.MoveAxis(Axis.Axis1, 0));
        SessionHarness.Until(() => !session.Mount.Layer.Slewing, "the axis to stop");

        var away = panel.ReadPoleClock();

        Math.Abs(away.RaOffsetFromHomeDegrees!.Value).ShouldBeGreaterThan(2);
        away.RaAwayFromHome.ShouldBeTrue();
        away.TrackingOn.ShouldBeTrue();

        panel.RotateRaToHome();
        SessionHarness.Until(() => !session.Mount.Layer.Slewing && !panel.ReadPoleClock().RaAwayFromHome, "RA to be home");

        var home = panel.ReadPoleClock();
        home.RaOffsetFromHomeDegrees!.Value.ShouldBe(0, 0.1);
        home.TrackingOn.ShouldBeFalse();
    }

    [Fact]
    public void The_drawing_puts_the_star_where_the_dial_says()
    {
        var (x, y) = PoleClockDrawing.Point(90, 50);
        x.ShouldBe(50, 0.001);
        y.ShouldBe(0, 0.001);

        var top = PoleClockDrawing.Point(0, 50);
        top.X.ShouldBe(0, 0.001);
        top.Y.ShouldBe(-50, 0.001);
        PoleClockDrawing.StarRadius(0.75).ShouldBe(46, 0.001);
        PoleClockDrawing.StarRadius(5).ShouldBe(PoleClockDrawing.Rim);
        PoleClockDrawing.Marks().Count().ShouldBe(12);
        PoleClockDrawing.Marks().Count(m => m.Quarter).ShouldBe(4);
        PoleClockDrawing.Numerals().Select(n => n.Text).ShouldBe(["12", "3", "6", "9"]);
    }
}
