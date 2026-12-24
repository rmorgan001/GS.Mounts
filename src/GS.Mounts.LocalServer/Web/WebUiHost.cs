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
using System.Globalization;
using System.Net;
using System.Security.Cryptography.X509Certificates;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Setup;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Infrastructure.Logging;
using GS.Mounts.WebUI;
using Microsoft.AspNetCore.Components.Server.Circuits;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Hosting.StaticWebAssets;

namespace GS.Mounts.LocalServer.Web;

/// <summary>
/// The embedded web server with the user interface. It listens on this computer only, unless network access is on:
/// then phones and tablets reach the hand control pages after the PIN, and nothing else.
/// </summary>
public sealed class WebUiHost : IAsyncDisposable
{
    private static readonly TimeSpan StopTimeout = TimeSpan.FromSeconds(3);

    private readonly WebApplication _app;
    private readonly MonitorLoggerProvider _log;

    private WebUiHost(WebApplication app, MonitorLoggerProvider log, Uri address, Uri? httpsAddress)
    {
        _app = app;
        _log = log;
        Address = address;
        HttpsAddress = httpsAddress;
    }

    public Uri Address { get; }

    /// <summary>The secure address on this computer, or null when the secure pages are not served.</summary>
    public Uri? HttpsAddress { get; }

    /// <summary>Every route the server answers, as its pattern: for the tests of what the network may reach.</summary>
    internal IReadOnlyList<string> Routes =>
    [
        .. _app.Services.GetRequiredService<Microsoft.AspNetCore.Routing.EndpointDataSource>().Endpoints
            .OfType<Microsoft.AspNetCore.Routing.RouteEndpoint>().Select(e => e.RoutePattern.RawText ?? "")
    ];

    /// <exception cref="IOException">The port is in use.</exception>
    public static async Task<WebUiHost> StartAsync(
        int port, ISlotDirectory slots, IMonitor monitor, CircuitTracker circuits, ISlotSetup? setup = null,
        ISetupCoordinator? coordinator = null, IGsServerImport? import = null, IServerSetup? server = null,
        ILogSource? logs = null, Func<string>? language = null,
        Abstractions.Sites.ISiteManager? sites = null, IWindowPin? pin = null, IGpsReader? gps = null,
        ISpeech? speech = null, ISettingsFiles? files = null, ISupport? support = null,
        IAlertService? alerts = null, AlertPreferences? alertPreferences = null, IComputerClock? clock = null,
        ICartesDuCiel? cartes = null, Abstractions.Gamepad.IGamepadControl? gamepad = null,
        Abstractions.Settings.ISettingsService? settings = null, IWizardDrafts? drafts = null,
        IPhoneSetup? phone = null, AccessPin? access = null, bool network = false, HttpsOptions? https = null,
        Abstractions.Updates.IUpdates? updates = null)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ApplicationName = typeof(WebUiHost).Assembly.GetName().Name,
            ContentRootPath = AppContext.BaseDirectory
        });
        // A build that has not been published finds the pages' files through a manifest.
        StaticWebAssetsLoader.UseStaticWebAssets(builder.Environment, builder.Configuration);
        builder.Logging.ClearProviders();
        var log = new MonitorLoggerProvider(monitor);
        builder.Logging.AddProvider(log);
        // Otherwise every file a page asks for is logged.
        builder.Logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning);
        // Listening on this computer is not enough: a page elsewhere can give its own name this address.
        // On the network the name is whatever the phone was given, so only the PIN and the pages it is let reach guard it.
        var onNetwork = network && access is not null;
        builder.Configuration["AllowedHosts"] = onNetwork ? "*" : "localhost;127.0.0.1;[::1]";
        // The secure pages are for phones, so they are served only with the network.
        var secure = onNetwork ? https : null;
        builder.WebHost.ConfigureKestrel(kestrel =>
        {
            kestrel.Listen(onNetwork ? IPAddress.Any : IPAddress.Loopback, port);
            // The certificate is asked for at each connection, so that one made for a changed address is used at once.
            if (secure is not null)
                kestrel.Listen(IPAddress.Any, secure.Port, listen => listen.UseHttps(
                    new Microsoft.AspNetCore.Server.Kestrel.Https.HttpsConnectionAdapterOptions
                    {
                        ServerCertificateSelector = (_, _) => secure.Certificate()
                    }));
        });
        if (access is not null) builder.Services.AddSingleton(access);
        if (access is not null) builder.Services.AddSingleton<GS.Mounts.WebUI.IPinStamp>(access);
        builder.Services.AddSingleton(monitor);
        builder.Services.AddSingleton(slots);
        // A host without them serves everything but the setup pages.
        if (setup is not null) builder.Services.AddSingleton(setup);
        if (import is not null) builder.Services.AddSingleton(import);
        if (server is not null) builder.Services.AddSingleton(server);
        if (logs is not null) builder.Services.AddSingleton(logs);
        if (sites is not null) builder.Services.AddSingleton(sites);
        if (pin is not null) builder.Services.AddSingleton(pin);
        if (gps is not null) builder.Services.AddSingleton(gps);
        if (clock is not null) builder.Services.AddSingleton(clock);
        if (cartes is not null) builder.Services.AddSingleton(cartes);
        if (gamepad is not null) builder.Services.AddSingleton(gamepad);
        if (settings is not null) builder.Services.AddSingleton(settings);
        if (drafts is not null) builder.Services.AddSingleton(drafts);
        if (phone is not null) builder.Services.AddSingleton(phone);
        if (updates is not null) builder.Services.AddSingleton(updates);
        if (speech is not null) builder.Services.AddSingleton(speech);
        if (files is not null) builder.Services.AddSingleton(files);
        if (support is not null) builder.Services.AddSingleton(support);
        if (alerts is not null) builder.Services.AddSingleton(alerts);
        if (alertPreferences is not null) builder.Services.AddSingleton(alertPreferences);
        builder.Services.AddSingleton(coordinator ?? new SetupCoordinator((_, _) => { }, TimeSpan.FromSeconds(10)));
        builder.Services.AddSingleton<CircuitHandler>(circuits);
        builder.Services.AddMountWebUi();

        var app = builder.Build();
        // First: from the network, only the hand control is served, and only after the PIN.
        if (onNetwork) app.Use(new LanGuard(access!, () => true, slot => settings?.GetSlot(slot).PhoneAccess ?? false,
            () => secure?.Port, (what, address) => UiLog.Write(monitor, 0, what, address)).Check);
        // Before anything is served: a page of another site must not reach the pages' circuits or their files.
        app.Use(OriginGuard.Check);
        if (language is not null)
        {
            // Read for each request, so that a change shows when the page is next loaded. A page keeps the
            // language it was loaded in.
            app.Use((context, next) =>
            {
                var culture = CultureInfo.GetCultureInfo(language());
                CultureInfo.CurrentCulture = culture;
                CultureInfo.CurrentUICulture = culture;
                return next(context);
            });
        }
        app.MapMountWebUi();
        // Public, as a certificate is: a phone is given it to trust this computer, before it can show a PIN page at all.
        if (secure?.Authority is { } authority)
        {
            app.MapGet(LanGuard.AuthorityPath, (HttpContext context) =>
            {
                context.Response.Headers.ContentDisposition = "attachment; filename=\"GS.Mounts-Local-CA.crt\"";
                return Results.Bytes(authority, "application/x-x509-ca-cert");
            });
        }
        try
        {
            await app.StartAsync().ConfigureAwait(false);
        }
        catch
        {
            await app.DisposeAsync().ConfigureAwait(false);
            throw;
        }
        var addresses = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses;
        // Listening on every address is not an address to open: this computer's own is.
        static Uri Own(string address)
        {
            var uri = new UriBuilder(address);
            if (uri.Host is "0.0.0.0" or "[::]" or "::") uri.Host = "127.0.0.1";
            return uri.Uri;
        }
        var secureAddress = addresses.FirstOrDefault(a => a.StartsWith("https:", StringComparison.OrdinalIgnoreCase));
        return new WebUiHost(app, log, Own(addresses.First(a => !a.StartsWith("https:", StringComparison.OrdinalIgnoreCase))),
            secureAddress is null ? null : Own(secureAddress));
    }

    public async ValueTask DisposeAsync()
    {
        // An open browser must not hold up the server's exit.
        using var timeout = new CancellationTokenSource(StopTimeout);
        _log.Closing();
        await _app.StopAsync(timeout.Token).ConfigureAwait(false);
        await _app.DisposeAsync().ConfigureAwait(false);
    }
}
