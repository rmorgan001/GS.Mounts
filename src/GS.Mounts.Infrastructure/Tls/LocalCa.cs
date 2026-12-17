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

namespace GS.Mounts.Infrastructure.Tls;

/// <summary>
/// A private certificate authority, so that a phone that has been told to trust it can use the server's pages over HTTPS
/// without a warning. Its key is kept under Windows' own protection and never leaves this computer; only its public half
/// is given out. It is limited to this computer's names and to private network addresses, so that if its key were ever
/// taken, a certificate it signed would still be good for no other site. It is never added to the Windows certificate
/// store.
/// </summary>
public sealed class LocalCa
{
    private const string KeyFile = "ca.dat";
    private const string PublicFile = "ca.crt";
    private const string NameConstraintsOid = "2.5.29.30";

    // A range of private addresses that the authority may vouch for: 127/8, the private ranges of RFC 1918 and link-local.
    private static readonly (string Address, int Bits)[] PrivateRanges =
        [("127.0.0.0", 8), ("10.0.0.0", 8), ("172.16.0.0", 12), ("192.168.0.0", 16), ("169.254.0.0", 16)];

    private readonly X509Certificate2 _withKey;
    private readonly string _computerName;
    private readonly TimeProvider _time;

    private LocalCa(X509Certificate2 withKey, string computerName, TimeProvider time)
    {
        (_withKey, _computerName, _time) = (withKey, computerName, time);
        CertificateDer = withKey.RawData;
        Certificate = X509CertificateLoader.LoadCertificate(withKey.RawData);
    }

    /// <summary>The authority's certificate, without its private key.</summary>
    public X509Certificate2 Certificate { get; }

    /// <summary>The certificate as a phone is given it (DER).</summary>
    public byte[] CertificateDer { get; }

    /// <summary>
    /// Opens the authority kept in a folder, making it first if there is none, if it cannot be read or if it has run out.
    /// With no folder it lives only as long as the server does.
    /// </summary>
    public static LocalCa Open(string? folder, string computerName, TimeProvider time)
    {
        var path = folder is null ? null : Path.Combine(folder, KeyFile);
        if (path is not null && File.Exists(path))
        {
            try
            {
                var plain = ProtectedData.Unprotect(File.ReadAllBytes(path), null, DataProtectionScope.CurrentUser);
                var loaded = X509CertificateLoader.LoadPkcs12(plain, null, X509KeyStorageFlags.EphemeralKeySet);
                // Not for another computer's name, and not about to run out: those are made again.
                if (loaded.HasPrivateKey && loaded.Subject == SubjectOf(computerName)
                    && loaded.NotAfter.ToUniversalTime() > time.GetUtcNow().UtcDateTime.AddDays(30))
                    return new LocalCa(loaded, computerName, time);
            }
            catch (Exception e) when (e is CryptographicException or IOException or UnauthorizedAccessException)
            {
                // Kept aside, as a secret that cannot be read is: what it held may be readable some other day.
                Keep(path);
            }
        }
        var made = Make(computerName, time);
        if (folder is not null) Save(folder, made);
        return new LocalCa(made, computerName, time);
    }

    private static void Keep(string path)
    {
        try
        {
            var aside = path + ".unreadable";
            if (!File.Exists(aside)) File.Copy(path, aside);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Left as it is; the new authority is written over it.
        }
    }

    private static string SubjectOf(string computerName) => $"CN=GS.Mounts Local CA \u2013 {computerName}";

    private static X509Certificate2 Make(string computerName, TimeProvider time)
    {
        var now = time.GetUtcNow();
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest(SubjectOf(computerName), key, HashAlgorithmName.SHA256);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, true, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, true));
        request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, false));
        request.CertificateExtensions.Add(NameConstraints(computerName));
        using var self = request.CreateSelfSigned(now.AddHours(-1), now.AddYears(10));
        // Reloaded, so that the key is one that can be exported and kept.
        return X509CertificateLoader.LoadPkcs12(self.Export(X509ContentType.Pfx), null, X509KeyStorageFlags.EphemeralKeySet | X509KeyStorageFlags.Exportable);
    }

    private static void Save(string folder, X509Certificate2 ca)
    {
        Directory.CreateDirectory(folder);
        var protectedKey = ProtectedData.Protect(ca.Export(X509ContentType.Pfx), null, DataProtectionScope.CurrentUser);
        Write(Path.Combine(folder, KeyFile), protectedKey);
        Write(Path.Combine(folder, PublicFile), ca.RawData);
    }

    private static void Write(string path, byte[] bytes)
    {
        File.WriteAllBytes(path + ".tmp", bytes);
        File.Move(path + ".tmp", path, overwrite: true);
    }

    // The names and addresses the authority may vouch for, as RFC 5280's name constraints, critical.
    private static X509Extension NameConstraints(string computerName)
    {
        var writer = new AsnWriter(AsnEncodingRules.DER);
        using (writer.PushSequence())
        using (writer.PushSequence(new Asn1Tag(TagClass.ContextSpecific, 0)))
        {
            foreach (var name in new[] { "localhost", computerName, computerName + ".local" })
            {
                using (writer.PushSequence())
                    writer.WriteCharacterString(UniversalTagNumber.IA5String, name, new Asn1Tag(TagClass.ContextSpecific, 2));
            }
            foreach (var (address, bits) in PrivateRanges)
            {
                var bytes = new byte[8];
                IPAddress.Parse(address).GetAddressBytes().CopyTo(bytes, 0);
                for (var i = 0; i < bits; i++) bytes[4 + i / 8] |= (byte)(0x80 >> (i % 8));
                using (writer.PushSequence())
                    writer.WriteOctetString(bytes, new Asn1Tag(TagClass.ContextSpecific, 7));
            }
        }
        return new X509Extension(new Oid(NameConstraintsOid), writer.Encode(), true);
    }

    /// <summary>
    /// A certificate for the server, signed by the authority and good for 397 days, the longest that phones accept.
    /// </summary>
    /// <param name="dnsNames">The names the server answers to.</param>
    /// <param name="addresses">The addresses it answers on.</param>
    public X509Certificate2 IssueServer(IReadOnlyCollection<string> dnsNames, IReadOnlyCollection<IPAddress> addresses)
    {
        var now = _time.GetUtcNow();
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var name = dnsNames.FirstOrDefault(n => n != "localhost") ?? _computerName;
        var request = new CertificateRequest($"CN=GS.Mounts {name}", key, HashAlgorithmName.SHA256);
        var alternative = new SubjectAlternativeNameBuilder();
        foreach (var dns in dnsNames) alternative.AddDnsName(dns);
        foreach (var address in addresses) alternative.AddIpAddress(address);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.1")], false));
        request.CertificateExtensions.Add(alternative.Build());
        request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, false));
        request.CertificateExtensions.Add(X509AuthorityKeyIdentifierExtension.CreateFromCertificate(_withKey, true, false));
        var serial = RandomNumberGenerator.GetBytes(16);
        serial[0] &= 0x7F;
        using var signed = request.Create(_withKey, now.AddHours(-1), now.AddDays(397), serial);
        using var withKey = signed.CopyWithPrivateKey(key);
        // Reloaded as a file, which is the form the operating system's TLS can use a key in.
        return X509CertificateLoader.LoadPkcs12(withKey.Export(X509ContentType.Pfx), null, X509KeyStorageFlags.Exportable);
    }

    /// <summary>Whether the authority may vouch for an address: loopback, the private ranges and link-local, in IPv4.</summary>
    public static bool IsPrivate(IPAddress address)
    {
        if (address.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork) return false;
        var bytes = address.GetAddressBytes();
        return PrivateRanges.Any(range =>
        {
            var start = IPAddress.Parse(range.Address).GetAddressBytes();
            for (var i = 0; i < range.Bits; i++)
            {
                var mask = 0x80 >> (i % 8);
                if ((bytes[i / 8] & mask) != (start[i / 8] & mask)) return false;
            }
            return true;
        });
    }

    /// <summary>The names and addresses a certificate is for, as text.</summary>
    public static IReadOnlyList<string> NamesOf(X509Certificate2 certificate)
    {
        var names = new List<string>();
        foreach (var extension in certificate.Extensions.OfType<X509SubjectAlternativeNameExtension>())
        {
            names.AddRange(extension.EnumerateDnsNames());
            names.AddRange(extension.EnumerateIPAddresses().Select(a => a.ToString()));
        }
        return names;
    }

    internal byte[] SubjectKeyIdentifier => _withKey.Extensions.OfType<X509SubjectKeyIdentifierExtension>().Single().SubjectKeyIdentifierBytes.ToArray();
}

/// <summary>
/// The server's own certificate, kept in a folder under Windows' protection and made again when it is about to run out
/// or when the names or addresses it is for have changed.
/// </summary>
public sealed class ServerCertificate(LocalCa ca, string? folder, TimeProvider time)
{
    private const string CertificateFileName = "certificate.dat";

    /// <summary>How long before it runs out a certificate is replaced.</summary>
    public static readonly TimeSpan RenewBefore = TimeSpan.FromDays(30);

    /// <summary>The certificate to serve, made if there is none that is good for these names and addresses.</summary>
    public X509Certificate2 Current(IReadOnlyCollection<string> dnsNames, IReadOnlyCollection<IPAddress> addresses)
    {
        var wanted = dnsNames.Concat(addresses.Select(a => a.ToString())).Order(StringComparer.OrdinalIgnoreCase).ToArray();
        var path = folder is null ? null : Path.Combine(folder, CertificateFileName);
        if (path is not null && File.Exists(path))
        {
            try
            {
                var plain = ProtectedData.Unprotect(File.ReadAllBytes(path), null, DataProtectionScope.CurrentUser);
                var kept = X509CertificateLoader.LoadPkcs12(plain, null, X509KeyStorageFlags.Exportable);
                if (Good(kept, wanted)) return kept;
                kept.Dispose();
            }
            catch (Exception e) when (e is CryptographicException or IOException or UnauthorizedAccessException)
            {
                // Made again.
            }
        }
        var made = ca.IssueServer(dnsNames, addresses);
        if (path is not null)
        {
            Directory.CreateDirectory(folder!);
            var bytes = ProtectedData.Protect(made.Export(X509ContentType.Pfx), null, DataProtectionScope.CurrentUser);
            File.WriteAllBytes(path + ".tmp", bytes);
            File.Move(path + ".tmp", path, overwrite: true);
        }
        return made;
    }

    // From this authority, for just these names and addresses, started, and with time left.
    private bool Good(X509Certificate2 kept, string[] wanted)
    {
        var now = time.GetUtcNow().UtcDateTime;
        var authority = kept.Extensions.OfType<X509AuthorityKeyIdentifierExtension>().SingleOrDefault()?.KeyIdentifier;
        return kept.HasPrivateKey
               && authority is { } id && id.Span.SequenceEqual(ca.SubjectKeyIdentifier)
               && kept.NotBefore.ToUniversalTime() <= now
               && kept.NotAfter.ToUniversalTime() - now > RenewBefore
               && LocalCa.NamesOf(kept).Order(StringComparer.OrdinalIgnoreCase).SequenceEqual(wanted, StringComparer.OrdinalIgnoreCase);
    }
}
