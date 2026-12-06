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
using ASCOM.DeviceInterface;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.LocalServer.Com;
using GS.Mounts.LocalServer.Hosting;
using GS.Mounts.LocalServer.Sessions;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The telescope's optics and names, as GSServer keeps them: what ASCOM applications ask a mount for.</summary>
public sealed class OpticsTests : IDisposable
{
    private readonly SessionHarness _h = new();
    private readonly ServerLifetime _lifetime;
    private readonly ComContext _context;

    public OpticsTests()
    {
        _lifetime = new ServerLifetime(_h.Clock, false, () => false, () => null, () => { });
        _context = new ComContext(_lifetime, _h.Slots, _h.Monitor, _h.Settings, _h.Clock);
    }

    public void Dispose()
    {
        _lifetime.Dispose();
        _h.Dispose();
    }

    private ITelescopeV4 Connected(Func<SlotSettings, SlotSettings> settings)
    {
        _h.Configure(1, settings);
        var telescope = new Telescope1(_context);
        telescope.Connected = true;
        return telescope;
    }

    private SlotSetupViewModel View() => new(new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers), 1);

    [Fact]
    public void The_optics_are_given_to_ASCOM_in_metres_and_square_metres()
    {
        var telescope = Connected(s => s with { Optics = new OpticsSettings { ApertureMm = 200, FocalLengthMm = 1260 } });

        telescope.ApertureDiameter.ShouldBe(0.2);
        telescope.FocalLength.ShouldBe(1.26);
        telescope.ApertureArea.ShouldBe(Math.PI * 0.1 * 0.1, 1e-9);
    }

    [Fact]
    public void An_optic_left_empty_is_still_not_implemented()
    {
        var telescope = Connected(s => s with { Optics = new OpticsSettings { FocalLengthMm = 1000 } });

        telescope.FocalLength.ShouldBe(1.0);
        Should.Throw<ASCOM.PropertyNotImplementedException>(() => _ = telescope.ApertureDiameter);
        Should.Throw<ASCOM.PropertyNotImplementedException>(() => _ = telescope.ApertureArea);
    }

    [Fact]
    public void The_names_are_the_ones_chosen_and_the_usual_ones_otherwise()
    {
        var usual = new Telescope1(_context);
        usual.Name.ShouldBe("GS Mount 1");
        usual.Description.ShouldContain("GreenSwamp Mounts");

        var named = Connected(s => s with { InstrumentName = "Backyard", InstrumentDescription = "The 8 inch" });

        (named.Name, named.Description).ShouldBe(("Backyard", "The 8 inch"));
    }

    [Theory]
    [InlineData("ApertureMm")]
    [InlineData("FocalLengthMm")]
    [InlineData("EyepieceStopMm")]
    [InlineData("CameraWidthMm")]
    [InlineData("CameraHeightMm")]
    public void A_negative_size_is_refused(string which)
    {
        var optics = which switch
        {
            "ApertureMm" => new OpticsSettings { ApertureMm = -1 },
            "FocalLengthMm" => new OpticsSettings { FocalLengthMm = -1 },
            "EyepieceStopMm" => new OpticsSettings { EyepieceStopMm = -1 },
            "CameraWidthMm" => new OpticsSettings { CameraWidthMm = -1 },
            _ => new OpticsSettings { CameraHeightMm = -1 }
        };

        SettingsValidator.Check(new SlotSettings { Slot = 1, Optics = optics })
            .ShouldContain(p => p.Path.StartsWith("optics"));
    }

    [Fact]
    public void The_setup_page_keeps_the_optics_and_names()
    {
        var view = View();
        view.ApertureMm.ShouldBe("");

        (view.ApertureMm, view.FocalLengthMm, view.EyepieceStopMm) = ("200", "1260", "27");
        (view.CameraWidthMm, view.CameraHeightMm) = ("23.5", "15.7");
        (view.InstrumentName, view.InstrumentDescription) = ("Backyard", "The 8 inch");
        view.Save().ShouldBeTrue(view.ErrorMessage);

        var saved = _h.Settings.GetSlot(1);
        saved.Optics.ShouldBe(new OpticsSettings
        {
            ApertureMm = 200, FocalLengthMm = 1260, EyepieceStopMm = 27, CameraWidthMm = 23.5, CameraHeightMm = 15.7
        });
        (saved.InstrumentName, saved.InstrumentDescription).ShouldBe(("Backyard", "The 8 inch"));
        View().FocalLengthMm.ShouldBe("1260");
    }

    [Fact]
    public void Empty_boxes_save_nothing_and_words_are_refused()
    {
        var view = View();
        view.FocalLengthMm = "long";
        view.Save().ShouldBeFalse();
        view.ErrorMessage.ShouldNotBeNull().ShouldContain("Focal length");

        view.FocalLengthMm = "";
        view.InstrumentName = "  ";
        view.Save().ShouldBeTrue(view.ErrorMessage);
        _h.Settings.GetSlot(1).Optics.ShouldBe(new OpticsSettings());
        _h.Settings.GetSlot(1).InstrumentName.ShouldBeNull();
    }

    [Fact]
    public async Task The_page_has_a_telescope_card_with_the_boxes()
    {
        _h.Configure(1);
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(
            port, new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock),
            setup: new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers));
        using var client = new HttpClient { BaseAddress = host.Address };

        var page = WebUtility.HtmlDecode(await client.GetStringAsync("/mount/1/setup"));

        var card = Regex.Match(page, "<section data-card=\"telescope\"[^>]*>(.*?)</section>", RegexOptions.Singleline).Value;
        card.ShouldContain("<h3>Telescope</h3>");
        foreach (var name in new[]
                 {
                     "apertureMm", "focalLengthMm", "eyepieceStopMm", "cameraWidthMm", "cameraHeightMm",
                     "instrumentName", "instrumentDescription"
                 })
            card.ShouldContain($"name=\"{name}\"");
    }

    [Fact]
    public void The_spiral_search_starts_from_the_saved_optics()
    {
        _h.Configure(1, s => s with
        {
            Optics = new OpticsSettings { FocalLengthMm = 900, EyepieceStopMm = 27, CameraWidthMm = 23.5, CameraHeightMm = 15.7 }
        });
        var view = new MountDashboardViewModel(new SlotDirectory(_h.Slots, _h.Settings).Panel(1));

        view.UseSavedOptics();

        (view.FocalLengthMm, view.EyepieceStopMm, view.CameraWidthMm, view.CameraHeightMm).ShouldBe((900, 27, 23.5, 15.7));
    }

    [Fact]
    public void A_figure_not_saved_leaves_the_spiral_search_s_own()
    {
        var view = new MountDashboardViewModel(new SlotDirectory(_h.Slots, _h.Settings).Panel(1));

        view.UseSavedOptics();

        view.FocalLengthMm.ShouldBe(1260);
    }
}