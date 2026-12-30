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
using System.Diagnostics;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using GS.Mounts.Core.Domain;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>
/// The phone's pad is marked N, S, E and W: each goes that way on the sky, on either side of the pier and in either
/// hemisphere. A simulated mount is stood where the test wants it and moved by the phone's own buttons.
/// </summary>
public sealed class HandControlSkyTests : IDisposable
{
    // The buttons as the page sends them: N and S turn axis 2, W and E axis 1.
    private static readonly (string Letter, Axis Axis, int Sign)[] Pad =
        [("N", Axis.Axis2, 1), ("S", Axis.Axis2, -1), ("W", Axis.Axis1, 1), ("E", Axis.Axis1, -1)];

    private readonly SessionHarness _h = new();

    public void Dispose() => _h.Dispose();

    private (HandControlSession Session, MountDashboardViewModel View, SlotDirectory Directory) Phone(
        double latitude, double? lowest = null, AlignmentMode mode = AlignmentMode.GermanPolar)
    {
        _h.Configure(1, s => s with
        {
            Site = new ObservingSite(latitude, 0, 0),
            Limits = lowest is { } altitude ? s.Limits! with { MinimumAltitudeDegrees = altitude } : s.Limits,
            DriverSettings = new JsonObject
            {
                ["maximumRate"] = 20, ["acceleration"] = 20, ["mountType"] = mode.ToString()
            }
        });
        var directory = new SlotDirectory(_h.Slots, _h.Settings);
        var panel = directory.PhonePanel(1);
        var view = new MountDashboardViewModel(panel) { OneClick = false, SpeakRate = false };
        view.ConnectCommand.Execute(null);
        view.ErrorMessage.ShouldBeNull();
        // Slow enough that a computer stalled for some seconds does not find the mount gone over the pole.
        view.MoveRate = 1;
        return (new HandControlSession(view, panel, sweep: false), view, directory);
    }

    private MountSnapshot? Read(MountDashboardViewModel view)
    {
        _h.Slots[1].Mount.State.Refresh();
        view.Refresh();
        return view.State is { Stale: false } state ? state.Snapshot : null;
    }

    // A page drawn from a reading too old to be used greys nothing. Every case that asks for one has something past a
    // limit, so a page with nothing greyed is asked for again, with a generous limit for the whole.
    private static async Task<string> Greyed(HttpClient client)
    {
        var waited = Stopwatch.StartNew();
        while (true)
        {
            var page = await client.GetStringAsync("/hc/1");
            if (page.Contains("hc-blocked", StringComparison.Ordinal) || waited.Elapsed > TimeSpan.FromSeconds(30))
                return page;
        }
    }

    // Stands the mount with its axes here, and waits until the page has read it there.
    private MountSnapshot StandAt(MountDashboardViewModel view, double axis1, double axis2)
    {
        SessionHarness.Until(() => !_h.Slots[1].Mount.Layer.Slewing, "the mount to stop");
        _h.Slots[1].Mount.Layer.ReSyncToPark(new AxisPosition(axis1, axis2));
        MountSnapshot? read = null;
        SessionHarness.Until(() => (read = Read(view)) is not null && Math.Abs(read.Axis1.Degrees - axis1) < 0.5
                                   && Math.Abs(read.Axis2.Degrees - axis2) < 0.5,
            "a reading of the mount where it stands");
        return read!;
    }

    // Counterweight down and the telescope well up at both sites, before the pole and through it.
    [Theory]
    [InlineData(28.6, 40, PierSide.East)]
    [InlineData(28.6, 140, PierSide.West)]
    [InlineData(-34.2, 40, PierSide.East)]
    [InlineData(-34.2, 140, PierSide.West)]
    public async Task Each_letter_of_the_phone_s_pad_goes_that_way_on_the_sky(
        double latitude, double axis2, PierSide side)
    {
        var (phone, view, _) = Phone(latitude);

        foreach (var (letter, axis, sign) in Pad)
        {
            var before = StandAt(view, 90, axis2);
            before.SideOfPier.ShouldBe(side);

            await phone.Hold(axis, sign);
            var (north, west) = (0.0, 0.0);
            SessionHarness.Until(() =>
            {
                if (Read(view) is not { } now) return false;
                north = now.RaDec.DeclinationDegrees - before.RaDec.DeclinationDegrees;
                // Westward is a falling right ascension.
                var hours = now.RaDec.RightAscensionHours - before.RaDec.RightAscensionHours;
                west = (12 - (hours + 36) % 24) * 15;
                return Math.Abs(north) > 0.5 || Math.Abs(west) > 0.5;
            }, $"{letter} to move the mount");
            await phone.Release(axis);

            var went = Math.Abs(north) > Math.Abs(west) ? north > 0 ? "N" : "S" : west > 0 ? "W" : "E";
            went.ShouldBe(letter);
        }
    }

    // An altazimuth mount has no north on its axes: its buttons turn them as they did, at either site.
    [Fact]
    public async Task An_altazimuth_mount_s_pad_turns_its_axes_as_before()
    {
        var (phone, _, _) = Phone(-34.2, mode: AlignmentMode.AltAz);

        foreach (var (letter, axis, sign) in Pad)
        {
            await phone.Hold(axis, sign);
            Math.Sign(_h.Slots[1].Mount.Layer.MoveRate(axis)).ShouldBe(sign, letter);
            await phone.Release(axis);
        }
    }

    // The arrows on the mount's page carry no letters: they turn the axes, as the help's pier check relies on. South of
    // the equator before the pole, both of the phone's pairs are turned round.
    [Fact]
    public async Task The_arrows_of_the_mount_s_page_still_turn_the_axes()
    {
        var (_, view, directory) = Phone(-34.2);
        var page = new MountDashboardViewModel(directory.Panel(1)) { OneClick = false };
        page.ConnectCommand.Execute(null);
        StandAt(view, 90, 40);
        page.Refresh();

        foreach (var (letter, axis, sign) in Pad)
        {
            // As the page's arrows do: a press, with whatever turns the page puts on it.
            await page.Press([(axis, sign)]);
            Math.Sign(_h.Slots[1].Mount.Layer.MoveRate(axis)).ShouldBe(sign, letter);
            await page.Release([(axis, sign)]);
        }
    }

    // Past the horizon south of the equator, past the meridian limit there, and past the horizon north of it through
    // the pole.
    [Theory]
    [InlineData(-35, 30, 90, 10)]
    [InlineData(-35, -90, -30, -45)]
    [InlineData(51.5, 30, 90, 170)]
    public async Task The_letters_greyed_on_the_phone_are_the_ones_the_mount_refuses(
        double latitude, double lowest, double axis1, double axis2)
    {
        var (phone, view, directory) = Phone(latitude, lowest);
        await using var host = await WebUiHost.StartAsync(
            TestPort.Next(), directory, _h.Monitor, new CircuitTracker(_h.Clock));
        using var client = new HttpClient { BaseAddress = host.Address };
        var refusals = 0;

        foreach (var (letter, axis, sign) in Pad)
        {
            StandAt(view, axis1, axis2);
            var page = await Greyed(client);
            var button = Regex.Match(page, $"<button[^>]*title=\"{letter}\"[^>]*>").Value;
            view.ClearError();

            await phone.Hold(axis, sign);
            var refused =
                view.ErrorMessage?.StartsWith("The move would go further past", StringComparison.Ordinal) == true;
            // Any other error would be no answer to the question, and says why.
            if (!refused) view.ErrorMessage.ShouldBeNull(letter);
            await phone.Release(axis);

            button.ShouldContain("data-axis", Case.Sensitive, letter);
            button.Contains("hc-blocked", StringComparison.Ordinal).ShouldBe(refused, letter);
            if (refused) refusals++;
        }

        // Some of them, and never all: there is always a way back.
        refusals.ShouldBeInRange(1, 3);
    }
}
