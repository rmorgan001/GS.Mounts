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
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>Which items the left menu shows (the Menu Items card, asked for by the owner, 2026-12-29).</summary>
public sealed class MenuItemsTests
{
    private static readonly string[] Twelve =
    [
        "overview", "mount1", "mount2", "mount3", "mount4", "mount5", "mount6", "sites", "notices", "logs", "support",
        "donation"
    ];

    public static TheoryData<string> Items => [.. Twelve];

    private static SlotOverview Row(int slot, LinkState link = LinkState.Disconnected) =>
        new(slot, "", null, null, link, 0, null, null, ControlMode.Shared);

    private static IReadOnlyList<SlotOverview> Rows() =>
        [.. Enumerable.Range(1, SlotSettings.SlotCount).Select(n => Row(n))];

    private static ServerSettings Hiding(params string[] names) => new() { HiddenMenuItems = names };

    [Fact]
    public void The_items_are_in_the_menus_order() => MenuItems.All.ShouldBe(Twelve);

    [Fact]
    public void Nothing_hidden_shows_every_item()
    {
        MenuItems.Shown(new ServerSettings(), Rows()).ShouldBe(Twelve, ignoreOrder: true);
        MenuItems.Shown(null, Rows()).ShouldBe(Twelve, ignoreOrder: true);
    }

    [Theory]
    [MemberData(nameof(Items))]
    public void Each_item_can_be_hidden(string name) =>
        MenuItems.Shown(Hiding(name), Rows()).ShouldBe(Twelve.Where(item => item != name), ignoreOrder: true);

    [Fact]
    public void Settings_and_names_not_known_hide_nothing()
    {
        MenuItems.Shown(Hiding("settings", "gallery", null!, ""), Rows()).ShouldBe(Twelve, ignoreOrder: true);
        MenuItems.IsHidden(["settings"], "settings").ShouldBeFalse();
    }

    [Fact]
    public void Letter_case_and_a_name_twice_do_not_matter()
    {
        MenuItems.IsHidden(["LOGS", "logs"], "logs").ShouldBeTrue();
        MenuItems.Shown(Hiding("LOGS", "logs"), Rows()).ShouldNotContain("logs");
        MenuItems.With(["LOGS", "logs"], "logs", true).ShouldBeEmpty();
    }

    [Theory]
    [InlineData(LinkState.Disconnected, false)]
    [InlineData(LinkState.Connected, true)]
    [InlineData(LinkState.Degraded, true)]
    [InlineData(LinkState.SerialFault, true)]
    public void A_hidden_mount_shows_while_it_is_connected(LinkState link, bool shows)
    {
        var shown = MenuItems.Shown(Hiding("mount2", "mount3"), [Row(2, link), Row(3)]);

        shown.Contains("mount2").ShouldBe(shows);
        shown.ShouldNotContain("mount3");
        shown.ShouldContain("mount1");
    }

    [Fact]
    public void Ticking_and_unticking_keeps_the_rest_as_it_was()
    {
        string[] hidden = ["gallery", null!, "logs"];

        MenuItems.With(hidden, "sites", false).ShouldBe(["gallery", null!, "logs", "sites"]);
        MenuItems.With(hidden, "logs", true).ShouldBe(["gallery", null!]);
        MenuItems.With(hidden, "logs", false).ShouldBe(hidden);
        MenuItems.With(hidden, "settings", false).ShouldBe(hidden);
    }
}
