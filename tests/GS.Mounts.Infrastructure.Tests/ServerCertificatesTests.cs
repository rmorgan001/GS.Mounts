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
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Infrastructure.Tests.Fakes;
using GS.Mounts.Infrastructure.Tls;
using Microsoft.Extensions.Time.Testing;
using Shouldly;

namespace GS.Mounts.Infrastructure.Tests;

/// <summary>The HTTPS settings, and the certificate the server picks from them (stage 2 of the hand control).</summary>
public sealed class ServerCertificatesTests : IDisposable
{
    private readonly TempDirectory _folder = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 17, 21, 0, 0, TimeSpan.Zero));

    public void Dispose() => _folder.Dispose();

    private string Tls => _folder.File("tls");

    private static readonly IPAddress[] Addresses = [IPAddress.Parse("192.168.1.20"), IPAddress.Parse("203.0.113.9"), IPAddress.Parse("169.254.3.4")];

    private ServerCertificates Make(string? pfx = null, string? password = null, Action<string>? note = null) =>
        new(Tls, "OBSERVATORY-PC", _time, pfx, password, () => Addresses, note ?? (_ => { }));

    // ---- Settings ---------------------------------------------------------------------------------------

    [Fact]
    public void The_secure_port_is_5443_to_start_with_and_there_is_no_certificate_file()
    {
        var server = new ServerSettings();

        server.HttpsPort.ShouldBe(5443);
        server.CertificateFile.ShouldBeNull();
        SettingsValidator.Check(server).ShouldBeEmpty();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(65536)]
    [InlineData(5050)]
    public void The_secure_port_is_a_port_that_is_not_the_web_port(int port)
    {
        SettingsValidator.Check(new ServerSettings { HttpsPort = port }).Select(p => p.Path).ShouldContain("httpsPort");
    }

    // ---- Addresses ---------------------------------------------------------------------------------------

    [Theory]
    [InlineData("127.0.0.1", true)]
    [InlineData("10.1.2.3", true)]
    [InlineData("172.16.0.1", true)]
    [InlineData("172.31.255.255", true)]
    [InlineData("172.32.0.1", false)]
    [InlineData("192.168.0.9", true)]
    [InlineData("169.254.3.4", true)]
    [InlineData("203.0.113.9", false)]
    [InlineData("8.8.8.8", false)]
    [InlineData("::1", false)]
    public void Only_the_addresses_the_authority_may_vouch_for_are_put_in_a_certificate(string address, bool private_)
    {
        LocalCa.IsPrivate(IPAddress.Parse(address)).ShouldBe(private_);
    }

    // ---- The choice -------------------------------------------------------------------------------------

    [Fact]
    public void The_local_authority_signs_it_and_it_names_this_computer_loopback_and_the_private_addresses()
    {
        var certificate = Make().Current();

        LocalCa.NamesOf(certificate).ShouldBe(
            ["localhost", "OBSERVATORY-PC", "OBSERVATORY-PC.local", "127.0.0.1", "192.168.1.20", "169.254.3.4"], ignoreOrder: true);
        certificate.Issuer.ShouldContain("Local CA");
    }

    [Fact]
    public void The_public_half_of_the_authority_is_what_a_phone_is_given()
    {
        var made = Make();

        var given = X509CertificateLoader.LoadCertificate(made.AuthorityCertificate!);

        given.HasPrivateKey.ShouldBeFalse();
        made.Current().Issuer.ShouldBe(given.Subject);
    }

    [Fact]
    public void A_certificate_that_is_asked_for_again_is_the_same_until_the_addresses_change()
    {
        var made = Make();
        var first = made.Current().Thumbprint;

        made.Current().Thumbprint.ShouldBe(first);
    }

    [Fact]
    public void A_changed_address_gets_a_new_certificate_without_a_restart()
    {
        var addresses = new List<IPAddress> { IPAddress.Parse("192.168.1.20") };
        var made = new ServerCertificates(Tls, "OBSERVATORY-PC", _time, null, null, () => addresses, _ => { });
        var first = made.Current().Thumbprint;

        addresses[0] = IPAddress.Parse("192.168.1.99");
        _time.Advance(TimeSpan.FromMinutes(6));

        var second = made.Current();
        second.Thumbprint.ShouldNotBe(first);
        LocalCa.NamesOf(second).ShouldContain("192.168.1.99");
    }

    // ---- The user's own ---------------------------------------------------------------------------------

    private string OwnPfx(string? password)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=my.example", key, HashAlgorithmName.SHA256);
        using var own = request.CreateSelfSigned(_time.GetUtcNow().AddDays(-1), _time.GetUtcNow().AddDays(300));
        var path = _folder.File("own.pfx");
        File.WriteAllBytes(path, own.Export(X509ContentType.Pfx, password));
        return path;
    }

    [Fact]
    public void A_certificate_file_of_the_users_own_is_used_instead()
    {
        var made = Make(OwnPfx("secret"), "secret");

        made.Current().Subject.ShouldBe("CN=my.example");
        made.Current().HasPrivateKey.ShouldBeTrue();
        // The authority is not part of it, so there is none to give out.
        made.AuthorityCertificate.ShouldBeNull();
    }

    [Fact]
    public void A_certificate_file_with_no_password_is_used_too()
    {
        Make(OwnPfx(null), null).Current().Subject.ShouldBe("CN=my.example");
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("wrong password")]
    [InlineData("not a certificate")]
    public void A_certificate_file_that_cannot_be_used_is_said_so_and_the_local_authority_is_used(string case_)
    {
        var path = case_ switch
        {
            "missing" => _folder.File("nothing.pfx"),
            "wrong password" => OwnPfx("secret"),
            _ => Garbage()
        };
        var notes = new List<string>();

        var made = Make(path, case_ == "wrong password" ? "other" : null, notes.Add);

        made.Current().Issuer.ShouldContain("Local CA");
        notes.Count.ShouldBe(1);
        // The password is not in what is said.
        notes[0].ShouldNotContain("secret");
        notes[0].ShouldNotContain("other");
        made.AuthorityCertificate.ShouldNotBeNull();
    }

    private string Garbage()
    {
        var path = _folder.File("garbage.pfx");
        File.WriteAllBytes(path, [1, 2, 3]);
        return path;
    }

    [Fact]
    public void A_file_that_has_run_out_is_said_so_and_not_used()
    {
        var path = OwnPfx(null);
        _time.Advance(TimeSpan.FromDays(400));
        var notes = new List<string>();

        var made = Make(path, null, notes.Add);

        made.Current().Issuer.ShouldContain("Local CA");
        notes.ShouldHaveSingleItem().ShouldContain("run out");
    }

    [Fact]
    public void Without_a_folder_nothing_is_kept_but_the_certificate_is_still_made()
    {
        var made = new ServerCertificates(null, "OBSERVATORY-PC", _time, null, null, () => Addresses, _ => { });

        made.Current().HasPrivateKey.ShouldBeTrue();
    }
}
