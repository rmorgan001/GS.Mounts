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
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>What the Overview page shows a person who is setting up a phone: a code for each mount and one to trust this computer.</summary>
public sealed class PhoneLinksTests
{
    private const string Secure = "https://192.168.1.20:5443/hc";
    private const string Plain = "http://192.168.1.20:5050/hc";
    private const string Trust = "http://192.168.1.20:5050/ca.crt";

    [Fact]
    public void There_is_a_page_for_each_mount_that_lets_phones_in_on_the_secure_address()
    {
        var links = PhoneLinks.For(Secure, Plain, Trust, [1, 3], []);

        links.Pages.Select(p => (p.Slot, p.Url)).ShouldBe([(1, "https://192.168.1.20:5443/hc/1"), (3, "https://192.168.1.20:5443/hc/3")]);
        links.Secure.ShouldBeTrue();
        links.TrustUrl.ShouldBe(Trust);
    }

    [Fact]
    public void Without_the_secure_pages_the_plain_address_is_used_and_there_is_nothing_to_trust()
    {
        var links = PhoneLinks.For(null, Plain, null, [2], []);

        links.Pages.ShouldHaveSingleItem().Url.ShouldBe("http://192.168.1.20:5050/hc/2");
        links.Secure.ShouldBeFalse();
        links.TrustUrl.ShouldBeNull();
    }

    [Fact]
    public void Without_the_network_there_is_nothing_to_show()
    {
        var links = PhoneLinks.For(null, null, null, [1, 2], []);

        links.Pages.ShouldBeEmpty();
        links.TrustUrl.ShouldBeNull();
        links.Any.ShouldBeFalse();
    }

    [Fact]
    public void The_addresses_that_are_shut_out_are_kept_and_make_it_worth_showing()
    {
        var links = PhoneLinks.For(null, null, null, [], ["192.168.1.77"]);

        links.LockedOut.ShouldBe(["192.168.1.77"]);
        links.Any.ShouldBeTrue();
    }

    [Fact]
    public void No_link_carries_the_PIN()
    {
        var links = PhoneLinks.For(Secure, Plain, Trust, [1], []);

        links.Pages.Select(p => p.Url).Append(links.TrustUrl!).ShouldAllBe(u => !u.Contains("pin", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void A_code_is_a_picture_that_holds_the_address()
    {
        var svg = QrSvg.Of("https://192.168.1.20:5443/hc/1");

        svg.ShouldStartWith("<svg");
        svg.ShouldContain("viewBox");
        // The same address is the same picture.
        QrSvg.Of("https://192.168.1.20:5443/hc/1").ShouldBe(svg);
        QrSvg.Of("https://192.168.1.20:5443/hc/2").ShouldNotBe(svg);
    }
}
