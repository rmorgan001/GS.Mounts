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
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>What the setup page offers for a slot nobody has set up.</summary>
public sealed class NewSlotDefaultTests : IDisposable
{
    private readonly SessionHarness _h = new();

    public void Dispose() => _h.Dispose();

    private SlotSetupViewModel View(int slot) =>
        new(new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers), slot);

    [Theory]
    [InlineData(2)]
    [InlineData(6)]
    public void It_offers_the_simulator_and_a_name_with_the_slots_number(int slot)
    {
        var view = View(slot);

        view.DriverId.ShouldBe("Simulator");
        view.DisplayName.ShouldBe($"Mount {slot}");
        view.DriverFields.ShouldNotBeEmpty();
    }

    // Offering is not saving: a slot is not configured until its owner saves it.
    [Fact]
    public void Nothing_is_saved_until_asked()
    {
        _ = View(3);

        _h.Settings.GetSlot(3).IsConfigured.ShouldBeFalse();
        _h.Settings.GetSlot(3).DisplayName.ShouldBe("");
    }

    [Fact]
    public void Saving_takes_what_is_offered()
    {
        var view = View(3);

        view.Save().ShouldBeTrue(view.ErrorMessage);

        var saved = _h.Settings.GetSlot(3);
        saved.DriverId.ShouldBe("Simulator");
        saved.DisplayName.ShouldBe("Mount 3");
    }

    [Fact]
    public void A_saved_name_is_shown_as_it_is()
    {
        _h.Configure(1, s => s with { DisplayName = "EQ6-R" });

        View(1).DisplayName.ShouldBe("EQ6-R");
    }
}
