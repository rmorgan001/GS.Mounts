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
using GS.Mounts.LocalServer.Web;
using Microsoft.Extensions.Time.Testing;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The PIN that guards the hand control pages from the network.</summary>
public sealed class AccessPinTests
{
    private sealed class Secrets : ISecretStore
    {
        private readonly Dictionary<string, string> _all = [];
        public string? Get(string name) => _all.GetValueOrDefault(name);
        public void Set(string name, string? value)
        {
            if (string.IsNullOrEmpty(value)) _all.Remove(name);
            else _all[name] = value;
        }
        public IReadOnlyCollection<string> Names => [.. _all.Keys];
        public string? Problem => null;
    }

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 17, 21, 0, 0, TimeSpan.Zero));
    private readonly List<string> _log = [];
    private readonly Secrets _secrets = new();

    private AccessPin Pin(string? pin = "123")
    {
        var access = new AccessPin(_secrets, _time, _log.Add);
        if (pin is not null) access.Set(pin);
        return access;
    }

    [Theory]
    [InlineData("12")]
    [InlineData("1234")]
    [InlineData("12a")]
    [InlineData("")]
    [InlineData("١٢٣")]
    public void A_PIN_is_three_ascii_digits(string pin)
    {
        AccessPin.IsValid(pin).ShouldBeFalse();
        Should.Throw<SettingsException>(() => Pin(null).Set(pin));
    }

    [Theory]
    [InlineData("000")]
    [InlineData("007")]
    [InlineData("999")]
    public void Any_three_digits_will_do(string pin) => AccessPin.IsValid(pin).ShouldBeTrue();

    [Fact]
    public void Nothing_gets_in_while_no_PIN_is_set()
    {
        var access = Pin(null);

        access.IsSet.ShouldBeFalse();
        access.Enter("10.0.0.5", "123").ShouldBe(PinResult.Wrong);
        access.Valid("1.2").ShouldBeFalse();
    }

    [Fact]
    public void The_right_PIN_is_let_in_and_a_wrong_one_is_not()
    {
        var access = Pin();

        access.Enter("10.0.0.5", "124").ShouldBe(PinResult.Wrong);
        access.Enter("10.0.0.5", "123").ShouldBe(PinResult.Ok);
    }

    [Fact]
    public void Five_wrong_PINs_shut_the_address_out_for_five_minutes_even_for_the_right_one()
    {
        var access = Pin();
        for (var i = 0; i < 4; i++) access.Enter("10.0.0.5", "000").ShouldBe(PinResult.Wrong);

        access.Enter("10.0.0.5", "000").ShouldBe(PinResult.LockedOut);
        access.Enter("10.0.0.5", "123").ShouldBe(PinResult.LockedOut);
        access.LockedOut.ShouldBe(["10.0.0.5"]);
        _time.Advance(AccessPin.LockOut - TimeSpan.FromSeconds(1));
        access.Enter("10.0.0.5", "123").ShouldBe(PinResult.LockedOut);
        _time.Advance(TimeSpan.FromSeconds(2));
        access.Enter("10.0.0.5", "123").ShouldBe(PinResult.Ok);
        access.LockedOut.ShouldBeEmpty();
    }

    [Fact]
    public void One_address_being_shut_out_does_not_shut_out_another()
    {
        var access = Pin();
        for (var i = 0; i < 5; i++) access.Enter("10.0.0.5", "000");

        access.Enter("10.0.0.6", "123").ShouldBe(PinResult.Ok);
    }

    [Fact]
    public void Wrong_PINs_from_many_addresses_shut_the_whole_network_out_for_a_while()
    {
        var access = Pin();
        // Each address tries a few times, none enough to be shut out by itself.
        for (var i = 0; i < AccessPin.NetworkAttempts; i++) access.Enter($"10.0.1.{i % 250}", "000");

        access.Enter("10.0.9.9", "123").ShouldBe(PinResult.LockedOut);
        _time.Advance(AccessPin.LockOut + TimeSpan.FromSeconds(1));
        access.Enter("10.0.9.9", "123").ShouldBe(PinResult.Ok);
    }

    [Fact]
    public void A_few_wrong_PINs_here_and_there_do_not_shut_the_network_out()
    {
        var access = Pin();
        for (var i = 0; i < 20; i++) access.Enter($"10.0.1.{i}", "000");

        access.Enter("10.0.9.9", "123").ShouldBe(PinResult.Ok);
    }

    [Fact]
    public void A_right_PIN_clears_the_count_of_wrong_ones()
    {
        var access = Pin();
        for (var i = 0; i < 4; i++) access.Enter("10.0.0.5", "000");
        access.Enter("10.0.0.5", "123").ShouldBe(PinResult.Ok);

        for (var i = 0; i < 4; i++) access.Enter("10.0.0.5", "000").ShouldBe(PinResult.Wrong);
    }

    [Fact]
    public void Every_wrong_PIN_is_logged_with_its_address_and_the_lockout_is_said()
    {
        var access = Pin();
        for (var i = 0; i < 5; i++) access.Enter("10.0.0.5", "000");

        _log.Count.ShouldBe(5);
        _log.ShouldAllBe(line => line.Contains("10.0.0.5"));
        _log[^1].ShouldContain("shut out");
    }

    [Fact]
    public void The_PIN_itself_is_never_logged()
    {
        var access = Pin();
        access.Enter("10.0.0.5", "456");

        _log.ShouldAllBe(line => !line.Contains("456") && !line.Contains("123"));
    }

    [Fact]
    public void A_cookie_is_good_for_thirty_days_and_not_longer()
    {
        var access = Pin();
        var cookie = access.Cookie();

        access.Valid(cookie).ShouldBeTrue();
        _time.Advance(TimeSpan.FromDays(29));
        access.Valid(cookie).ShouldBeTrue();
        _time.Advance(TimeSpan.FromDays(2));
        access.Valid(cookie).ShouldBeFalse();
    }

    [Fact]
    public void A_cookie_survives_a_restart_because_its_key_is_kept_with_the_PIN()
    {
        var cookie = Pin().Cookie();

        new AccessPin(_secrets, _time).Valid(cookie).ShouldBeTrue();
    }

    [Fact]
    public void Changing_the_PIN_asks_every_phone_again()
    {
        var access = Pin();
        var cookie = access.Cookie();

        access.Set("456");

        access.Valid(cookie).ShouldBeFalse();
        access.Valid(access.Cookie()).ShouldBeTrue();
    }

    [Fact]
    public void Clearing_the_PIN_lets_no_cookie_in()
    {
        var access = Pin();
        var cookie = access.Cookie();

        access.Set(null);

        access.IsSet.ShouldBeFalse();
        access.Valid(cookie).ShouldBeFalse();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("nonsense")]
    [InlineData(".")]
    [InlineData("1.2")]
    [InlineData("99999999999.ABCDEF")]
    public void A_cookie_that_was_not_made_here_is_not_let_in(string? cookie) => Pin().Valid(cookie).ShouldBeFalse();

    [Fact]
    public void A_cookie_with_its_expiry_put_forward_is_not_let_in()
    {
        var access = Pin();
        var cookie = access.Cookie();
        var dot = cookie.IndexOf('.');
        var forged = (long.Parse(cookie[..dot]) + 100000) + cookie[dot..];

        access.Valid(forged).ShouldBeFalse();
    }
}
