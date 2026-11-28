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
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Drivers.Simulator;
using GS.Mounts.Infrastructure.Sites;
using GS.Mounts.Infrastructure.Import;
using GS.Mounts.Infrastructure.Astrometry;
using GS.Mounts.Infrastructure.Link;
using GS.Mounts.Infrastructure.Logging;
using GS.Mounts.Infrastructure.Settings;
using GS.Mounts.Infrastructure.Timing;
using GS.Mounts.LocalServer.Com;
using GS.Mounts.LocalServer.Sessions;
using GS.Mounts.LocalServer.Web;

namespace GS.Mounts.LocalServer.Hosting;

/// <summary>The running server: builds the services, serves COM, and takes everything down in order.</summary>
internal static class Server
{
    /// <summary>Where settings and logs live (spec section 14).</summary>
    public static string DataFolder { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "GreenSwampMounts");

    // The mounts are served whether or not the user interface can start.
    private static WebUiHost? StartUi(int port, SlotDirectory slots, MountMonitor monitor, CircuitTracker circuits,
        SlotSetup setup, SetupCoordinator coordinator, GsServerImport import, ServerSetup server,
        LogSource logs, Func<string> language, SiteManager sites, Abstractions.Ui.ISpeech speech,
        Action<MonitorType, string> log)
    {
        try
        {
            var host = WebUiHost.StartAsync(
                port, slots, monitor, circuits, setup, coordinator, import, server, logs, language, sites,
                new WindowPin(), new GS.Mounts.Infrastructure.Gps.SerialGpsReader(), speech).GetAwaiter().GetResult();
            log(MonitorType.Information, $"The user interface is at {host.Address}");
            return host;
        }
        catch (Exception e)
        {
            log(MonitorType.Error, $"The user interface could not start on port {port}: {e.Message}");
            return null;
        }
    }

    private static void OpenBrowser(string address) => System.Diagnostics.Process.Start(
        new System.Diagnostics.ProcessStartInfo(address) { UseShellExecute = true })?.Dispose();

    // The server runs as the person using it, so their folder is where their GSServer saved its settings.
    private static GsServerImport GsServer(SettingsService settings, MountMonitor monitor, SlotManager slots,
        IReadOnlyList<Abstractions.Drivers.IMountDriverFactory> drivers, SiteManager sites) => new(
        settings, monitor, slot => slots[slot].IsRunning,
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        [.. new[] { Environment.SpecialFolder.CommonProgramFilesX86, Environment.SpecialFolder.CommonProgramFiles }
            .Select(f => Path.Combine(Environment.GetFolderPath(f), "ASCOM", "Telescope", "GSServer"))],
        drivers, sites, slot => slots[slot].ActiveOrNull?.Layer.Slewing == true);

    /// <summary>The mounts this server can drive.</summary>
    public static IReadOnlyList<Abstractions.Drivers.IMountDriverFactory> Drivers() => [new SimulatorDriverFactory()];

    // The server works without its icon, as on a machine with nobody signed in.
    private static TrayIcon? ShowTray(
        SlotManager slots, ServerLifetime lifetime, Uri? ui, Action<MonitorType, string> log)
    {
        try
        {
            return new TrayIcon((confirm, confirmStop) =>
                new TrayMenu(slots, lifetime, confirm, OpenBrowser, ui, confirmStop));
        }
        catch (Exception e)
        {
            log(MonitorType.Warning, $"No tray icon: {e.Message} {e.InnerException?.Message}");
            return null;
        }
    }

    public static void Run(CommandLine line, IReadOnlyList<string> arguments)
    {
        using var clock = new MountClock();
        IReadOnlyList<Abstractions.Drivers.IMountDriverFactory> drivers = Drivers();
        var settings = new SettingsService(DataFolder, drivers);
        using var monitor = new MountMonitor(Path.Combine(DataFolder, "Logs"), clock, settings.Server.Logging);
        void Log(MonitorType type, string message) =>
            monitor.Log(MonitorDevice.Server, MonitorCategory.Server, type, 0, message);
        try
        {
            StartupInformation.Log(monitor, arguments);
            // What libraries and last resorts only trace is wanted in the logs.
            System.Diagnostics.Trace.Listeners.Add(new MonitorTraceListener(monitor, clock));
            // A language on the command line holds for this run, whatever is saved.
            string Language() => line.Language ?? settings.Server.Language;
            // For the tray, whose thread starts later. Numbers on the pages are set request by request.
            System.Globalization.CultureInfo.DefaultThreadCurrentUICulture =
                System.Globalization.CultureInfo.GetCultureInfo(Language());
            var sites = new SiteManager(DataFolder, settings, clock);
            foreach (var message in sites.LoadMessages) Log(MonitorType.Warning, "Sites: " + message);
            foreach (var message in settings.LoadMessages) Log(MonitorType.Warning, "Settings: " + message);
            settings.ServerChanged += (_, _) => monitor.Apply(settings.Server.Logging);
            try
            {
                PowerThrottling.OptOut();
            }
            catch (Exception e)
            {
                Log(MonitorType.Warning, $"Windows may slow this process: {e.Message}");
            }

            using var waiter = new HighResolutionWaiter(clock);
            var pulses = new PulseHistory();
            using var speech = new Voice.WindowsSpeech();
            var voice = new Voice.VoiceAnnouncer(settings, speech, monitor, Language);
            using var slots = new SlotManager(new SessionServices
            {
                Pulses = pulses,
                Settings = settings, Sites = sites, Clock = clock, Time = clock, Waiter = waiter,
                Celestial = new AscomCelestialTransform(), Monitor = monitor,
                LinkLog = new MonitorLinkLog(monitor), Claims = new TransportClaims(),
                Drivers = drivers, KeepAwake = new WindowsKeepAwake(), Voice = voice
            });
            // Ends before the mounts it looks at are closed.
            using var announcing = voice.Start(slots);
            var circuits = new CircuitTracker(clock);
            using var lifetime = new ServerLifetime(clock, line.Embedding, () => slots.AnyPulseActive,
                // The slots exist by now, and the lambda reads them only when asked.
                UiActivity.Of(slots, circuits, clock),
                // Generation 2, where long-lived wrappers end up.
                () => GC.Collect(2, GCCollectionMode.Forced, blocking: false));

            // Listening before anything can be commanded.
            using var events = new WindowsEvents();
            using var safety = new SafetyHandlers(events, slots, lifetime, monitor);
            events.Start();
            // The address is known only once the server has started, which is before anyone can ask for setup.
            Uri? address = null;
            var coordinator = new SetupCoordinator(
                (slot, session) => OpenBrowser(new Uri(address!, $"mount/{slot}/setup?session={session}").ToString()),
                TimeSpan.FromSeconds(10));
            var ui = StartUi(settings.Server.KestrelPort, new SlotDirectory(slots, settings, pulses, sites), monitor, circuits,
                new SlotSetup(slots, settings, drivers), coordinator, GsServer(settings, monitor, slots, drivers, sites),
                new ServerSetup(settings, clock, settings.Server.KestrelPort, slots: slots),
                new LogSource(monitor, Path.Combine(DataFolder, "Logs")), Language, sites, speech, Log);
            address = ui?.Address;
            using var tray = ShowTray(slots, lifetime, ui?.Address, Log);

            var context = new ComContext(lifetime, slots, monitor, settings, clock)
            {
                Sites = sites, Setup = ui is null ? null : coordinator
            };
            using (ClassFactory.RegisterAll(context))
            {
                lifetime.Start();
                ClassFactory.Resume();
                Log(MonitorType.Information, "Serving");
                while (true)
                {
                    lifetime.ShutdownRequested.Wait();
                    ClassFactory.Suspend();
                    if (lifetime.ConfirmShutdown()) break;
                    ClassFactory.Resume();
                }
                Log(MonitorType.Information, "Shutting down");
            }
            ui?.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
        catch (Exception e)
        {
            Log(MonitorType.Error, $"The server failed: {e}");
            throw;
        }
    }
}
