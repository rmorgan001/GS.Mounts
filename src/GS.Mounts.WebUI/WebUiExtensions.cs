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
        services.AddScoped<CircuitHandler>(scope => scope.GetRequiredService<ConnectionWatch>());
        return services;
    }

    public static WebApplication MapMountWebUi(this WebApplication app)
    {
        app.UseAntiforgery();
        app.MapStaticAssets();
        // The address the notices had when they were alerts.
        app.MapGet("/alerts", () => Results.Redirect("/notices"));
        app.MapRazorComponents<App>().AddInteractiveServerRenderMode();
        // Downloads of the settings files; there are none without the service that writes them.
        app.MapGet("/export/server", (IServiceProvider services) =>
            services.GetService<ISettingsFiles>() is { } files
                ? Download(files.ExportServer(), "gs-mounts-server-settings.json")
                : Results.NotFound());
        app.MapGet("/export/mount/{slot:int}", (int slot, IServiceProvider services) =>
            services.GetService<ISettingsFiles>() is { } files && slot is >= 1 and <= SlotSettings.SlotCount
                ? Download(files.ExportSlot(slot), $"gs-mount-{slot}-settings.json")
                : Results.NotFound());
        return app;
    }

    private static IResult Download(string json, string name) =>
        Results.File(System.Text.Encoding.UTF8.GetBytes(json), "application/json", name);
}
