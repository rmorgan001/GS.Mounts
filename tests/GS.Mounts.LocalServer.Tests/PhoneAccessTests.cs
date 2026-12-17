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
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.WebUI;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>What a page open on a phone may do inside its circuit, where no request is made for the guard to see.</summary>
public sealed class PhoneAccessTests : IDisposable
{
    private readonly SessionHarness _h = new();

    public void Dispose() => _h.Dispose();

    [Theory]
    [InlineData("127.0.0.1", false)]
    [InlineData("::1", false)]
    [InlineData("::ffff:127.0.0.1", false)]
    [InlineData("192.168.1.20", true)]
    [InlineData("fe80::1", true)]
    public void A_circuit_is_from_a_phone_unless_its_page_came_from_this_computer(string address, bool phone) =>
        PhoneAccess.FromAddress(IPAddress.Parse(address)).ShouldBe(phone);

    [Fact]
    public void A_circuit_whose_origin_was_never_seen_is_taken_for_a_phone()
    {
        PhoneAccess.FromAddress(null).ShouldBeNull();
        PhoneAccess.IsPhone(null).ShouldBeTrue();
        PhoneAccess.IsPhone(true).ShouldBeTrue();
        PhoneAccess.IsPhone(false).ShouldBeFalse();
    }

    [Theory]
    [InlineData("hc", true)]
    [InlineData("hc/", true)]
    [InlineData("hc/1", true)]
    [InlineData("hc?choose", true)]
    [InlineData("", false)]
    [InlineData("settings", false)]
    [InlineData("mount/1", false)]
    [InlineData("hcx", false)]
    [InlineData("hc/../settings", false)]
    public void A_phone_may_open_only_the_hand_control_pages(string path, bool allowed)
    {
        PhoneAccess.PageAllowed(true, path).ShouldBe(allowed);
        // This computer may open anything.
        PhoneAccess.PageAllowed(false, path).ShouldBeTrue();
    }

    [Fact]
    public void A_phone_may_open_a_mount_only_when_its_setup_says_so()
    {
        _h.Configure(2, s => s with { PhoneAccess = true });

        PhoneAccess.MountAllowed(true, _h.Settings, 1).ShouldBeFalse();
        PhoneAccess.MountAllowed(true, _h.Settings, 2).ShouldBeTrue();
        PhoneAccess.MountAllowed(true, null, 2).ShouldBeFalse();
        PhoneAccess.MountAllowed(null, _h.Settings, 1).ShouldBeFalse();
        // This computer is not asked.
        PhoneAccess.MountAllowed(false, _h.Settings, 1).ShouldBeTrue();
    }

    [Fact]
    public void A_mount_switched_off_is_off_for_a_phone_that_has_it_open()
    {
        _h.Configure(1, s => s with { PhoneAccess = true });
        PhoneAccess.MountAllowed(true, _h.Settings, 1).ShouldBeTrue();

        _h.Configure(1, s => s with { PhoneAccess = false });

        PhoneAccess.MountAllowed(true, _h.Settings, 1).ShouldBeFalse();
    }

    [Fact]
    public void The_slots_a_phone_is_listed_are_those_that_let_phones_in()
    {
        _h.Configure(1, s => s with { PhoneAccess = true });
        _h.Configure(3, s => s with { PhoneAccess = true });

        PhoneAccess.Listed(true, _h.Settings, [1, 2, 3, 4]).ShouldBe([1, 3]);
        PhoneAccess.Listed(false, _h.Settings, [1, 2, 3, 4]).ShouldBe([1, 2, 3, 4]);
    }

    [Theory]
    [InlineData("Mozilla/5.0 (iPhone; CPU iPhone OS 17_0 like Mac OS X) AppleWebKit/605", "iPhone")]
    [InlineData("Mozilla/5.0 (iPad; CPU OS 17_0 like Mac OS X)", "iPad")]
    [InlineData("Mozilla/5.0 (Linux; Android 14; Pixel 8) Chrome/120", "Android")]
    [InlineData("Mozilla/5.0 (Windows NT 10.0; Win64; x64)", "Windows")]
    [InlineData("", "device")]
    [InlineData(null, "device")]
    [InlineData("curl/8.0", "device")]
    public void The_device_is_named_shortly_for_the_log(string? agent, string expected)
    {
        PhoneAccess.DeviceOf(agent).ShouldBe(expected);
    }

    [Fact]
    public void The_log_says_the_device_and_the_address()
    {
        new CircuitOrigin { Device = "iPhone", Address = "192.168.1.40" }.Who.ShouldBe("iPhone 192.168.1.40");
        new CircuitOrigin().Who.ShouldBe("device unknown");
    }
}
