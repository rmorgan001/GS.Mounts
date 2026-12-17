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

namespace GS.Mounts.Infrastructure.Tls;

/// <summary>
/// The certificate the secure pages are served with: one of the user's own if they gave a file that can be used, and
/// otherwise one signed by this computer's local authority, made again when the computer's addresses change. What is
/// wrong with a file is said once; it is never fatal, as the secure pages are a convenience over the plain ones.
/// </summary>
public sealed class ServerCertificates
{
    private static readonly TimeSpan Recheck = TimeSpan.FromMinutes(5);

    private readonly string _computerName;
    private readonly TimeProvider _time;
    private readonly Func<IEnumerable<IPAddress>> _addresses;
    private readonly ServerCertificate? _server;
    private readonly X509Certificate2? _own;
    private readonly object _lock = new();
    private X509Certificate2? _current;
    private DateTimeOffset _checked;

    /// <param name="folder">Where the authority and the certificate are kept, or null to keep nothing.</param>
    /// <param name="computerName">This computer's name.</param>
    /// <param name="time">The clock.</param>
    /// <param name="certificateFile">A PFX file of the user's own, or null.</param>
    /// <param name="password">Its password, or null if it has none.</param>
    /// <param name="addresses">This computer's addresses now.</param>
    /// <param name="note">Told what is wrong with the file, if anything.</param>
    public ServerCertificates(
        string? folder, string computerName, TimeProvider time, string? certificateFile, string? password,
        Func<IEnumerable<IPAddress>> addresses, Action<string> note)
    {
        (_computerName, _time, _addresses) = (computerName, time, addresses);
        if (!string.IsNullOrWhiteSpace(certificateFile)) _own = LoadOwn(certificateFile, password, time, note);
        if (_own is null)
        {
            var authority = LocalCa.Open(folder, computerName, time);
            AuthorityCertificate = authority.CertificateDer;
            _server = new ServerCertificate(authority, folder, time);
        }
    }

    /// <summary>The authority's certificate, to give to a phone, or null when the user's own certificate is used.</summary>
    public byte[]? AuthorityCertificate { get; }

    private static X509Certificate2? LoadOwn(string path, string? password, TimeProvider time, Action<string> note)
    {
        try
        {
            var loaded = X509CertificateLoader.LoadPkcs12FromFile(path, string.IsNullOrEmpty(password) ? null : password);
            if (!loaded.HasPrivateKey)
            {
                note($"The certificate file {path} has no private key, so the local certificate is used");
                return null;
            }
            if (loaded.NotAfter.ToUniversalTime() <= time.GetUtcNow().UtcDateTime)
            {
                note($"The certificate in {path} has run out, so the local certificate is used");
                return null;
            }
            return loaded;
        }
        catch (Exception e) when (e is CryptographicException or IOException or UnauthorizedAccessException)
        {
            // Not the exception's text: it may carry what was typed.
            note(e is FileNotFoundException or DirectoryNotFoundException
                ? $"The certificate file {path} was not found, so the local certificate is used"
                : $"The certificate file {path} could not be read (is the password right?), so the local certificate is used");
            return null;
        }
    }

    /// <summary>The certificate to serve now.</summary>
    public X509Certificate2 Current()
    {
        if (_own is not null) return _own;
        lock (_lock)
        {
            var now = _time.GetUtcNow();
            if (_current is not null && now - _checked < Recheck) return _current;
            var names = new[] { "localhost", _computerName, _computerName + ".local" };
            var addresses = _addresses().Prepend(IPAddress.Loopback)
                .Where(LocalCa.IsPrivate).DistinctBy(a => a.ToString()).ToArray();
            _current = _server!.Current(names, addresses);
            _checked = now;
            return _current;
        }
    }
}
