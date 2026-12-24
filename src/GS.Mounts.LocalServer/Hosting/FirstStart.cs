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
using System.Text.Json.Nodes;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Sites;
using GS.Mounts.Core.Domain;
using GS.Mounts.Drivers.Simulator;

namespace GS.Mounts.LocalServer.Hosting;

/// <summary>What a new installation starts with (docs/specs/new-install-defaults.md).</summary>
internal static class FirstStart
{
    private const string Park = "Park Home";

    /// <summary>
    /// The folder has never held settings: not the file, nor a backup or a damaged one put aside, which may be all that
    /// loading leaves. Of the sites it holds at most sites.json itself, as a first start cut short leaves it. Asked before
    /// either is opened.
    /// </summary>
    public static bool Is(string folder)
    {
        try
        {
            return !Directory.Exists(folder)
                   || (!Directory.EnumerateFiles(folder, "settings.*").Any()
                       && Directory.EnumerateFiles(folder, "sites.*").All(f =>
                           Path.GetFileName(f).Equals("sites.json", StringComparison.OrdinalIgnoreCase)));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // What cannot be looked into cannot be called new.
            return false;
        }
    }

    private static bool IsExample(Site site) =>
        site.Name == ExampleSite.Name && site.LatitudeDeg == ExampleSite.LatitudeDeg
        && site.LongitudeDeg == ExampleSite.LongitudeDeg && site.ElevationM == ExampleSite.ElevationM;

    /// <summary>Saves the launch site, and mount 1 as a simulator that stands there.</summary>
    /// <param name="settings">The slots.</param>
    /// <param name="sites">The sites.</param>
    /// <param name="hadSites">There was a sites file already: it is finished only if it holds the launch site alone.</param>
    public static void Create(ISettingsService settings, ISiteManager sites, bool hadSites)
    {
        try
        {
            var site = !hadSites
                ? sites.Create(new SiteInput(
                    ExampleSite.Name, ExampleSite.LatitudeDeg, ExampleSite.LongitudeDeg, ExampleSite.ElevationM))
                : sites.GetAll() is [var only] && IsExample(only) ? only : null;
            if (site is null) return;
            settings.UpdateSlot(1, slot => slot with
            {
                DriverId = new SimulatorDriverFactory().DriverId,
                DisplayName = "My-Sim",
                DriverSettings = new JsonObject { ["mountType"] = nameof(AlignmentMode.GermanPolar) },
                Site = SlotSite.LinkedTo(site.Id),
                // A German mount's home position.
                Park = new ParkSettings { Positions = [new ParkPosition(Park, new AxisPosition(90, 90))], Name = Park },
                Voice = true,
                VoiceVolume = 100,
                VoiceName = "Microsoft Zira Desktop"
            });
        }
        catch (SettingsException)
        {
            // Not a reason not to start: what cannot be saved is told of when someone saves.
        }
    }
}
