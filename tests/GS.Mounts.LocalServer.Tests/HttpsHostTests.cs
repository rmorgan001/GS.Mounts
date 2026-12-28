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
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Net.Security;
using System.Security.Cryptography.X509Certificates;
using GS.Mounts.Infrastructure.Tls;
using GS.Mounts.LocalServer.Web;
using Microsoft.Extensions.Time.Testing;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>A test that needs a private network address of this computer's, and is skipped without one.</summary>
public sealed class PrivateLanFactAttribute : FactAttribute
{
    public PrivateLanFactAttribute()
    {
        if (HttpsHostTests.LanAddress() is null) Skip = "This computer has no private network address to try";
    }
}

/// <summary>The hand control pages over HTTPS, with the local authority a phone has been told to trust.</summary>
public sealed class HttpsHostTests : IDisposable
{
    private readonly SessionHarness _h = new();
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "gs-https-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        _h.Dispose();
        try { Directory.Delete(_folder, true); } catch (IOException) { }
    }

    private async Task<(WebUiHost Host, ServerCertificates Certificates, int Port)> Start(bool network = true, bool https = true)
    {
        _h.Configure(1, s => s with { PhoneAccess = true });
        var pin = new AccessPin(new GS.Mounts.Infrastructure.Settings.DpapiSecretStore(null), TimeProvider.System);
        pin.Set("123");
        var certificates = new ServerCertificates(
            _folder, Environment.MachineName, TimeProvider.System, null, null, () => LanAddress() is { } a ? [a] : [], _ => { });
        var port = TestPort.Next();
        var host = await WebUiHost.StartAsync(
            TestPort.Next(), new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock),
            setup: new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers), settings: _h.Settings, access: pin,
            network: network, https: https ? new HttpsOptions(port, certificates.Current, certificates.AuthorityCertificate) : null);
        return (host, certificates, port);
    }

    internal static IPAddress? LanAddress() => NetworkInterface.GetAllNetworkInterfaces()
        .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
        .SelectMany(n => n.GetIPProperties().UnicastAddresses)
        .Select(a => a.Address)
        .FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork && LocalCa.IsPrivate(a));

    // A phone that has been told to trust the authority, and no other.
    private static HttpClient Trusting(byte[] authority, bool cookies = true)
    {
        var ca = X509CertificateLoader.LoadCertificate(authority);
        var handler = new HttpClientHandler
        {
            UseCookies = cookies,
            AllowAutoRedirect = false,
            ServerCertificateCustomValidationCallback = (_, certificate, chain, errors) =>
            {
                if (certificate is null || chain is null) return false;
                chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
                chain.ChainPolicy.CustomTrustStore.Add(ca);
                chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
                // The name is checked by the handler, which reports it in errors; the chain is what is judged here.
                return chain.Build(certificate) && (errors & SslPolicyErrors.RemoteCertificateNameMismatch) == 0;
            }
        };
        return new HttpClient(handler);
    }

    [Fact]
    public async Task The_secure_pages_are_served_and_are_trusted_by_a_phone_that_has_the_authority()
    {
        var (host, certificates, port) = await Start();
        await using var _ = host;
        using var client = Trusting(certificates.AuthorityCertificate!);

        var response = await client.GetAsync($"https://localhost:{port}/ca.crt");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.MediaType.ShouldBe("application/x-x509-ca-cert");
        (await response.Content.ReadAsByteArrayAsync()).ShouldBe(certificates.AuthorityCertificate);
        host.HttpsAddress!.Port.ShouldBe(port);
    }

    [Fact]
    public async Task A_phone_that_does_not_have_the_authority_does_not_trust_the_secure_pages()
    {
        var (host, _, port) = await Start();
        await using var _ = host;
        using var strange = new HttpClient();

        await Should.ThrowAsync<HttpRequestException>(() => strange.GetAsync($"https://localhost:{port}/ca.crt"));
    }

    [PrivateLanFact]
    public async Task The_cookie_for_the_PIN_is_secure_when_it_is_given_over_the_secure_pages_and_not_when_over_the_plain()
    {
        // From this computer's own address, as a phone is: loopback is not asked for the PIN.
        var lan = LanAddress()!;
        var (host, certificates, port) = await Start();
        await using var _ = host;
        using var client = Trusting(certificates.AuthorityCertificate!, cookies: false);
        var form = () => new FormUrlEncodedContent([new("pin", "123")]);

        var secure = await client.PostAsync($"https://{lan}:{port}/hc/pin", form());
        var plain = await client.PostAsync($"http://{lan}:{host.Address.Port}/hc/pin", form());

        secure.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        secure.Headers.GetValues("Set-Cookie").Single().ToLowerInvariant().ShouldContain("secure");
        plain.Headers.GetValues("Set-Cookie").Single().ToLowerInvariant().ShouldNotContain("secure");
    }

    [Fact]
    public async Task Without_network_access_nothing_is_listening_on_the_secure_port()
    {
        var (host, certificates, port) = await Start(network: false);
        await using var _ = host;
        using var client = Trusting(certificates.AuthorityCertificate!);

        host.HttpsAddress.ShouldBeNull();
        await Should.ThrowAsync<HttpRequestException>(() => client.GetAsync($"https://localhost:{port}/ca.crt"));
    }

    [Fact]
    public async Task Without_the_secure_pages_there_is_no_authority_to_fetch()
    {
        var (host, _, _) = await Start(https: false);
        await using var _ = host;
        using var client = new HttpClient { BaseAddress = host.Address };

        (await client.GetAsync("ca.crt")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }
}
