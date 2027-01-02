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
using GS.Mounts.Abstractions.Ui;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Components.Server.Circuits;
using Microsoft.Extensions.DependencyInjection;

namespace GS.Mounts.WebUI;

/// <summary>Adds the user interface to a web application. The host supplies the services it reads.</summary>
public static class WebUiExtensions
{
    public static IServiceCollection AddMountWebUi(this IServiceCollection services)
    {
        services.AddLocalization();
        services.AddRazorComponents().AddInteractiveServerComponents();
        // One per browser tab, and the same object whether asked for as a handler or by a page.
        services.AddScoped<ConnectionWatch>();
        services.AddScoped<CircuitOrigin>();
        services.AddScoped<GymKeeper>();
        // The notifications closed in that tab, so that they stay closed from page to page.
        services.AddScoped<ViewModels.ClosedNotices>();
        services.AddScoped<CircuitHandler>(scope => scope.GetRequiredService<ConnectionWatch>());
        return services;
    }

    /// <summary>What a phone reads to put the hand control on its home screen.</summary>
    public const string HandControlManifest = """
        {
          "name": "GS.Mounts hand control",
          "short_name": "Hand control",
          "start_url": "/hc",
          "scope": "/hc",
          "display": "standalone",
          "orientation": "any",
          "background_color": "#050505",
          "theme_color": "#050505",
          "icons": [
            { "src": "/_content/GS.Mounts.WebUI/hc-icon-192.png", "sizes": "192x192", "type": "image/png", "purpose": "any" },
            { "src": "/_content/GS.Mounts.WebUI/hc-icon-512.png", "sizes": "512x512", "type": "image/png", "purpose": "any" }
          ]
        }
        """;

    public static WebApplication MapMountWebUi(this WebApplication app)
    {
        app.UseAntiforgery();
        app.MapStaticAssets();
        // The address the notices had when they were alerts.
        app.MapGet("/alerts", () => Results.Redirect("/notices"));
        app.MapRazorComponents<App>().AddInteractiveServerRenderMode();
        // Asked for by a phone without its cookie, so it is public: it names the app and holds no setting.
        app.MapGet("/hc.webmanifest", () => Results.Text(HandControlManifest, "application/manifest+json"));
        // Downloads of the settings files; there are none without the service that writes them.
        app.MapGet("/export/server", (IServiceProvider services) =>
            services.GetService<ISettingsFiles>() is { } files
                ? Download(files.ExportServer(), "gs-mounts-server-settings.json")
                : Results.NotFound());
        app.MapGet("/export/mount/{slot:int}", (int slot, IServiceProvider services) =>
            services.GetService<ISettingsFiles>() is { } files && slot is >= 1 and <= SlotSettings.SlotCount
                ? Download(files.ExportSlot(slot), $"gs-mount-{slot}-settings.json")
                : Results.NotFound());
        // One of a mount's pointing models, to keep or take to another computer.
        app.MapGet("/export/pointingmodel/{slot:int}/{id:guid}", (int slot, Guid id, IServiceProvider services) =>
        {
            if (services.GetService<ISlotDirectory>() is not { } slots || slot is < 1 or > SlotSettings.SlotCount)
                return Results.NotFound();
            try
            {
                var (file, contents) = slots.Panel(slot).PointingExportModel(id);
                return Results.File(System.Text.Encoding.UTF8.GetBytes(contents), "application/json", file);
            }
            catch (InvalidOperationException e)
            {
                // Refused, as while another program holds its points log: why is all there is to show.
                return Results.Text(e.Message, statusCode: StatusCodes.Status409Conflict);
            }
            catch (Exception e) when (e is KeyNotFoundException or TimeoutException)
            {
                return Results.NotFound();
            }
        });
        // A mount's PEC model, as this server's JSON or as the EQMOD PEC file PEMPro reads.
        app.MapGet("/export/pec/{slot:int}/{name}", (int slot, string name, string? format, IServiceProvider services) =>
        {
            if (services.GetService<ISlotDirectory>() is not { } slots || slot is < 1 or > SlotSettings.SlotCount)
                return Results.NotFound();
            try
            {
                var pemPro = string.Equals(format, "pempro", StringComparison.OrdinalIgnoreCase);
                var (file, contents) = slots.Panel(slot).ExportPecModel(name, pemPro);
                return Results.File(System.Text.Encoding.UTF8.GetBytes(contents),
                    pemPro ? "text/plain" : "application/json", file);
            }
            catch (Exception e) when (e is KeyNotFoundException or NotSupportedException)
            {
                return Results.NotFound();
            }
        });
        return app;
    }

    private static IResult Download(string json, string name) =>
        Results.File(System.Text.Encoding.UTF8.GetBytes(json), "application/json", name);
}
