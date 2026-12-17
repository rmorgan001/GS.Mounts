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
using System.Formats.Asn1;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using GS.Mounts.Infrastructure.Tests.Fakes;
using GS.Mounts.Infrastructure.Tls;
using Microsoft.Extensions.Time.Testing;
using Shouldly;

namespace GS.Mounts.Infrastructure.Tests;

/// <summary>The private certificate authority that lets a phone trust this server over HTTPS (stage 2 of the hand control).</summary>
public sealed class LocalCaTests : IDisposable
{
    private readonly TempDirectory _folder = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 17, 21, 0, 0, TimeSpan.Zero));

    public void Dispose() => _folder.Dispose();

    private string Folder => _folder.File("tls");

    private LocalCa Ca(string? folder = "", string name = "OBSERVATORY-PC")
    {
        folder = folder == "" ? Folder : folder;
        return LocalCa.Open(folder, name, _time);
    }

    private static readonly IPAddress[] Lan = [IPAddress.Parse("192.168.1.20"), IPAddress.Parse("10.0.0.7")];
    private static readonly string[] Names = ["localhost", "OBSERVATORY-PC", "OBSERVATORY-PC.local"];

    // ---- The authority -----------------------------------------------------------------------------------

    [Fact]
    public void The_authority_is_named_for_the_computer_and_is_good_for_ten_years()
    {
        var ca = Ca();

        ca.Certificate.Subject.ShouldBe("CN=GS.Mounts Local CA \u2013 OBSERVATORY-PC");
        ca.Certificate.NotAfter.ToUniversalTime().ShouldBe(_time.GetUtcNow().AddYears(10).UtcDateTime, TimeSpan.FromDays(2));
        ca.Certificate.GetKeyAlgorithm().ShouldBe("1.2.840.10045.2.1");
        ca.Certificate.GetECDsaPublicKey()!.KeySize.ShouldBe(256);
        var basic = ca.Certificate.Extensions.OfType<X509BasicConstraintsExtension>().Single();
        basic.CertificateAuthority.ShouldBeTrue();
        basic.HasPathLengthConstraint.ShouldBeTrue();
        basic.PathLengthConstraint.ShouldBe(0);
        basic.Critical.ShouldBeTrue();
    }

    [Fact]
    public void What_is_handed_to_a_phone_has_no_private_key()
    {
        var ca = Ca();

        var given = X509CertificateLoader.LoadCertificate(ca.CertificateDer);

        given.HasPrivateKey.ShouldBeFalse();
        given.Thumbprint.ShouldBe(ca.Certificate.Thumbprint);
        ca.Certificate.HasPrivateKey.ShouldBeFalse();
    }

    [Fact]
    public void The_same_authority_is_there_after_a_restart_and_its_key_is_not_in_the_clear()
    {
        var first = Ca().Certificate.Thumbprint;

        var again = Ca();

        again.Certificate.Thumbprint.ShouldBe(first);
        var kept = File.ReadAllBytes(Path.Combine(Folder, "ca.dat"));
        System.Text.Encoding.ASCII.GetString(kept).ShouldNotContain("Local CA");
        // The public half is kept for the phone to fetch; it is not a secret.
        File.ReadAllBytes(Path.Combine(Folder, "ca.crt")).ShouldBe(again.CertificateDer);
    }

    [Fact]
    public void A_file_that_cannot_be_read_is_made_again_and_the_old_one_is_kept_aside()
    {
        Directory.CreateDirectory(Folder);
        File.WriteAllBytes(Path.Combine(Folder, "ca.dat"), [1, 2, 3, 4]);

        var ca = Ca();

        ca.Certificate.Subject.ShouldContain("Local CA");
        File.ReadAllBytes(Path.Combine(Folder, "ca.dat.unreadable")).ShouldBe([1, 2, 3, 4]);
    }

    [Fact]
    public void An_authority_that_has_run_out_is_made_again()
    {
        var first = Ca().Certificate.Thumbprint;
        _time.Advance(TimeSpan.FromDays(366 * 10 + 1));

        Ca().Certificate.Thumbprint.ShouldNotBe(first);
    }

    [Fact]
    public void With_no_folder_the_authority_lives_only_as_long_as_the_server()
    {
        var ca = Ca(null);

        ca.Certificate.Subject.ShouldContain("Local CA");
        Directory.Exists(Folder).ShouldBeFalse();
    }

    // ---- What it will vouch for --------------------------------------------------------------------------

    [Fact]
    public void It_vouches_only_for_this_computers_names_and_private_addresses()
    {
        var constraints = Ca().Certificate.Extensions.Single(e => e.Oid!.Value == "2.5.29.30");
        constraints.Critical.ShouldBeTrue();

        var (dns, ranges) = Decode(constraints.RawData);

        dns.ShouldBe(["localhost", "OBSERVATORY-PC", "OBSERVATORY-PC.local"], ignoreOrder: true);
        ranges.ShouldBe(
        [
            "127.0.0.0/8", "10.0.0.0/8", "172.16.0.0/12", "192.168.0.0/16", "169.254.0.0/16"
        ], ignoreOrder: true);
    }

    // NameConstraints: SEQUENCE { [0] permittedSubtrees }, each a SEQUENCE { GeneralName }.
    private static (List<string> Dns, List<string> Ranges) Decode(byte[] raw)
    {
        var dns = new List<string>();
        var ranges = new List<string>();
        var outer = new AsnReader(raw, AsnEncodingRules.DER).ReadSequence();
        var permitted = outer.ReadSequence(new Asn1Tag(TagClass.ContextSpecific, 0));
        outer.HasData.ShouldBeFalse();
        while (permitted.HasData)
        {
            var subtree = permitted.ReadSequence();
            var tag = subtree.PeekTag();
            if (tag.TagValue == 2)
                dns.Add(subtree.ReadCharacterString(UniversalTagNumber.IA5String, new Asn1Tag(TagClass.ContextSpecific, 2)));
            else
            {
                tag.TagValue.ShouldBe(7);
                var bytes = subtree.ReadOctetString(new Asn1Tag(TagClass.ContextSpecific, 7));
                bytes.Length.ShouldBe(8);
                var mask = bytes[4..].Sum(b => System.Numerics.BitOperations.PopCount(b));
                ranges.Add($"{new IPAddress(bytes[..4])}/{mask}");
            }
            subtree.HasData.ShouldBeFalse();
        }
        return (dns, ranges);
    }

    // ---- The server's certificate ------------------------------------------------------------------------

    [Fact]
    public void The_server_certificate_names_this_computer_and_every_address_and_lasts_397_days()
    {
        var ca = Ca();

        var cert = ca.IssueServer(Names, Lan);

        cert.HasPrivateKey.ShouldBeTrue();
        (cert.NotAfter.ToUniversalTime() - _time.GetUtcNow().UtcDateTime).ShouldBeInRange(
            TimeSpan.FromDays(396.9), TimeSpan.FromDays(397.1));
        var san = LocalCa.NamesOf(cert);
        san.ShouldBe(["localhost", "OBSERVATORY-PC", "OBSERVATORY-PC.local", "192.168.1.20", "10.0.0.7"], ignoreOrder: true);
        cert.Extensions.OfType<X509EnhancedKeyUsageExtension>().Single().EnhancedKeyUsages
            .Cast<Oid>().Select(o => o.Value).ShouldBe(["1.3.6.1.5.5.7.3.1"]);
        cert.Extensions.OfType<X509BasicConstraintsExtension>().Single().CertificateAuthority.ShouldBeFalse();
        cert.IssuerName.Name.ShouldBe(ca.Certificate.SubjectName.Name);
    }

    [Fact]
    public void The_server_certificate_is_accepted_by_a_phone_that_trusts_the_authority_and_by_none_that_does_not()
    {
        var ca = Ca();
        var cert = ca.IssueServer(Names, Lan);

        using var trusting = new X509Chain();
        trusting.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
        trusting.ChainPolicy.CustomTrustStore.Add(ca.Certificate);
        trusting.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        trusting.ChainPolicy.VerificationTime = _time.GetUtcNow().UtcDateTime.AddMinutes(5);
        trusting.Build(cert).ShouldBeTrue(string.Join("; ", trusting.ChainStatus.Select(s => s.StatusInformation)));

        using var strangers = new X509Chain();
        strangers.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
        strangers.ChainPolicy.CustomTrustStore.Add(Ca(null, "OTHER-PC").Certificate);
        strangers.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        strangers.ChainPolicy.VerificationTime = _time.GetUtcNow().UtcDateTime.AddMinutes(5);
        strangers.Build(cert).ShouldBeFalse();
    }

    [Fact]
    public void Every_certificate_has_a_key_of_its_own_and_a_serial_of_its_own()
    {
        var ca = Ca();

        var a = ca.IssueServer(Names, Lan);
        var b = ca.IssueServer(Names, Lan);

        a.SerialNumber.ShouldNotBe(b.SerialNumber);
        a.GetECDsaPublicKey()!.ExportSubjectPublicKeyInfo().ShouldNotBe(b.GetECDsaPublicKey()!.ExportSubjectPublicKeyInfo());
    }

    // ---- Keeping the server certificate fresh -----------------------------------------------------------

    private ServerCertificate Server(string? folder = "") =>
        new(Ca(folder), folder == "" ? Folder : folder, _time);

    [Fact]
    public void The_server_certificate_is_kept_and_used_again_while_nothing_has_changed()
    {
        var first = Server().Current(Names, Lan).Thumbprint;

        Server().Current(Names, Lan).Thumbprint.ShouldBe(first);
    }

    [Fact]
    public void An_address_that_has_come_or_gone_gets_a_new_certificate_at_once()
    {
        var first = Server().Current(Names, Lan).Thumbprint;

        var changed = Server().Current(Names, [Lan[0]]);

        changed.Thumbprint.ShouldNotBe(first);
        LocalCa.NamesOf(changed).ShouldNotContain("10.0.0.7");
    }

    [Fact]
    public void The_order_the_addresses_come_in_does_not_matter()
    {
        var first = Server().Current(Names, Lan).Thumbprint;

        Server().Current([.. Names.Reverse()], [.. Lan.Reverse()]).Thumbprint.ShouldBe(first);
    }

    [Fact]
    public void A_certificate_with_thirty_days_left_is_replaced_and_one_with_more_is_not()
    {
        var first = Server().Current(Names, Lan).Thumbprint;

        _time.Advance(TimeSpan.FromDays(366));
        Server().Current(Names, Lan).Thumbprint.ShouldBe(first);

        _time.Advance(TimeSpan.FromDays(2));
        Server().Current(Names, Lan).Thumbprint.ShouldNotBe(first);
    }

    [Fact]
    public void A_new_authority_means_a_new_server_certificate()
    {
        var first = Server().Current(Names, Lan);
        File.Delete(Path.Combine(Folder, "ca.dat"));

        var second = Server().Current(Names, Lan);

        second.Thumbprint.ShouldNotBe(first.Thumbprint);
        second.IssuerName.Name.ShouldBe(Ca().Certificate.SubjectName.Name);
    }
}
