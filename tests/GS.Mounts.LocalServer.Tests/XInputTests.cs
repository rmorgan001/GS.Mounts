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
using GS.Mounts.Abstractions.Gamepad;
using GS.Mounts.LocalServer.Gamepad;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>
/// An Xbox pad is read through XInput, which leaves nothing behind, and named as Windows' joystick interface names it,
/// so that buttons already assigned still hold. Any other pad is still read through the joystick interface.
/// </summary>
public sealed class XInputTests
{
    private sealed class Fake(params string[] names) : IGamepadDevice
    {
        public HashSet<string> Held { get; } = [];

        public string? ReadAs { get; private set; }

        public IReadOnlyList<string> Devices() => names;

        public IReadOnlySet<string>? Read(string? device)
        {
            ReadAs = device ?? "(first)";
            return names.Length == 0 ? null : Held;
        }
    }

    [Theory]
    [InlineData(0x1000, "Button 1")]
    [InlineData(0x2000, "Button 2")]
    [InlineData(0x4000, "Button 3")]
    [InlineData(0x8000, "Button 4")]
    [InlineData(0x0100, "Button 5")]
    [InlineData(0x0200, "Button 6")]
    [InlineData(0x0020, "Button 7")]
    [InlineData(0x0010, "Button 8")]
    [InlineData(0x0040, "Button 9")]
    [InlineData(0x0080, "Button 10")]
    [InlineData(0x0001, "Hat Up")]
    [InlineData(0x0008, "Hat Right")]
    [InlineData(0x0002, "Hat Down")]
    [InlineData(0x0004, "Hat Left")]
    public void Each_button_has_the_name_the_joystick_interface_gives_it(int bit, string name) =>
        XInputGamepad.Names((ushort)bit).ShouldBe([name]);

    [Fact]
    public void Buttons_held_together_are_all_named_and_none_held_is_empty()
    {
        XInputGamepad.Names(0x1000 | 0x0100 | 0x0001).ShouldBe(["Button 1", "Button 5", "Hat Up"], ignoreOrder: true);
        XInputGamepad.Names(0).ShouldBeEmpty();
    }

    [Fact]
    public void An_xbox_pad_is_read_through_xinput_when_one_is_there()
    {
        var xinput = new Fake("Xbox pad 1");
        var winmm = new Fake("Other (1234:0001)");
        var pads = new PadSelector(xinput, winmm);

        pads.Read(null);

        xinput.ReadAs.ShouldBe("(first)");
        winmm.ReadAs.ShouldBeNull();
    }

    [Fact]
    public void Without_an_xbox_pad_the_joystick_interface_is_read()
    {
        var winmm = new Fake("Other (1234:0001)");
        var pads = new PadSelector(new Fake(), winmm);

        pads.Devices().ShouldBe(["Other (1234:0001)"]);
        pads.Read(null);

        winmm.ReadAs.ShouldBe("(first)");
    }

    [Fact]
    public void A_pad_chosen_by_name_is_read_where_it_is_listed()
    {
        var xinput = new Fake("Xbox pad 1");
        var winmm = new Fake("Other (1234:0001)");
        var pads = new PadSelector(xinput, winmm);

        pads.Read("Other (1234:0001)");

        winmm.ReadAs.ShouldBe("Other (1234:0001)");
        xinput.ReadAs.ShouldBeNull();
    }

    [Fact]
    public void A_name_that_is_nowhere_gives_the_first_xbox_pad()
    {
        var xinput = new Fake("Xbox pad 1");
        var pads = new PadSelector(xinput, new Fake("Other (1234:0001)"));

        pads.Read("Microsoft PC-joystick driver (045E:028E)");

        xinput.ReadAs.ShouldBe("(first)");
    }

    [Fact]
    public void The_same_xbox_pad_is_not_listed_twice()
    {
        var pads = new PadSelector(
            new Fake("Xbox pad 1"), new Fake("Microsoft PC-joystick driver (045E:028E)", "ASUS (0B05:4500)"));

        pads.Devices().ShouldBe(["Xbox pad 1", "ASUS (0B05:4500)"]);
    }

    [Fact]
    public void Microsoft_pads_are_all_listed_when_no_xbox_pad_is_there()
    {
        var pads = new PadSelector(new Fake(), new Fake("Microsoft PC-joystick driver (045E:028E)"));

        pads.Devices().ShouldBe(["Microsoft PC-joystick driver (045E:028E)"]);
    }
}
