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
using GS.Mounts.Abstractions;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Desktop;
using GS.Mounts.Drivers.Simulator;
using GS.Mounts.Drivers.SkyWatcher;
using GS.Mounts.Infrastructure.Sites;
using GS.Mounts.Infrastructure.Import;
using GS.Mounts.Infrastructure.Astrometry;
using GS.Mounts.Infrastructure.Link;
using GS.Mounts.Infrastructure.Logging;
using GS.Mounts.Infrastructure.Settings;
using GS.Mounts.Infrastructure.Timing;
using GS.Mounts.Infrastructure.Alerts;
using GS.Mounts.Infrastructure.Alerts.Phone;
using GS.Mounts.Infrastructure.Support;
using GS.Mounts.LocalServer.Com;
using GS.Mounts.LocalServer.Sessions;
using GS.Mounts.LocalServer.Web;

namespace GS.Mounts.LocalServer.Hosting;

/// <summary>The running server: builds the services, serves COM, and takes everything down in order.</summary>
internal static class Server
{
    /// <summary>Where settings and sites live (spec section 14).</summary>
    public static string DataFolder { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "GreenSwampMounts");

    /// <summary>Where every log goes: GS.Mounts in the Documents folder of the person running the server.</summary>
    public static string LogFolder { get; } = LogsIn(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));

    /// <summary>The log folder for a Documents folder; an account with none keeps its logs beside the settings.</summary>
    public static string LogsIn(string documents) => string.IsNullOrEmpty(documents)
        ? Path.Combine(DataFolder, "Logs")
        : Path.Combine(documents, "GS.Mounts");

    /// <summary>The version this program is: its informational version, with the build metadata the update check drops.</summary>
    private static string RunningVersion { get; } =
        typeof(Server).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
            .OfType<System.Reflection.AssemblyInformationalVersionAttribute>().FirstOrDefault()?.InformationalVersion ?? "";

    /// <summary>A build made for debugging, or run under a debugger: it never asks GitHub for a newer release.</summary>
    private static bool DeveloperBuild =>
#if DEBUG
        true;
#else
        System.Diagnostics.Debugger.IsAttached;
#endif

    // A build made in the Debug configuration, which is a version of its own. One of a release that is run under a
    // debugger is still that release.
    private const bool DebugBuild =
#if DEBUG
        true;
#else
        false;
#endif

    /// <summary>The copies of a data folder's settings: the newest for support, and a set for each version.</summary>
    /// <param name="dataFolder">The data folder.</param>
    /// <param name="logFolder">The folder the newest is written in.</param>
    /// <param name="log">Takes what happened; true marks a failure.</param>
    internal static SnapshotService Copies(string dataFolder, string logFolder, Action<bool, string> log)
    {
        var assembly = typeof(Server).Assembly.GetName().Version;
        var environment = new SnapshotEnvironment(
            assembly?.ToString(3) ?? "", Environment.OSVersion.VersionString,
            System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription,
            StartupInformation.AscomPlatformVersion);
        return new SnapshotService(
            dataFolder, logFolder, environment, log,
            versions: new VersionFolders(
                dataFolder, environment, SettingsService.CurrentVersion, SiteManager.CurrentVersion, log),
            version: BuildVersion.Of(assembly, DebugBuild));
    }

    // The mounts are served whether or not the user interface can start.
    private static WebUiHost? StartUi(int port, SlotDirectory slots, MountMonitor monitor, CircuitTracker circuits,
        SlotSetup setup, SetupCoordinator coordinator, GsServerImport import, ServerSetup server,
        LogSource logs, Func<string> language, SiteManager sites, Abstractions.Ui.ISpeech speech,
        SettingsFiles files, Abstractions.Ui.ISupport support, IAlertService alerts, AlertPreferences preferences,
        Action<string, AlertSeverity, string, string> warn, Abstractions.Gamepad.IGamepadControl gamepad,
        Abstractions.Settings.ISettingsService settings, Abstractions.Ui.IWizardDrafts drafts,
        Abstractions.Ui.IPhoneSetup phone, AccessPin access, HttpsOptions? https, Abstractions.Updates.IUpdates updates)
    {
        try
        {
            var host = WebUiHost.StartAsync(
                port, slots, monitor, circuits, setup, coordinator, import, server, logs, language, sites,
                new WindowPin(), new GS.Mounts.Infrastructure.Gps.SerialGpsReader(), speech,
                files, support, alerts, preferences, new WindowsComputerClock(monitor),
                new GS.Mounts.Infrastructure.Cdc.TcpCartesDuCiel(monitor), gamepad, settings, drafts, phone,
                access, settings.Server.LanEnabled, https, updates).GetAwaiter().GetResult();
            monitor.Log(MonitorDevice.Server, MonitorCategory.Server, MonitorType.Information, 0,
                $"The user interface is at {host.Address}");
            return host;
        }
        catch (Exception e)
        {
            warn(AlertCatalog.ServerUi, AlertSeverity.Error, "Server",
                $"The user interface could not start on port {port}: {e.Message}");
            return null;
        }
    }

    // The secure pages are for phones, so they come with the network. Whatever stops them is said, and the plain pages go on.
    private static HttpsOptions? SecurePages(
        Abstractions.Settings.ISettingsService settings, Abstractions.Settings.ISecretStore secrets, DataLocation location,
        MountMonitor monitor)
    {
        if (!settings.Server.LanEnabled || !settings.Server.HttpsEnabled) return null;
        void Say(string text) => monitor.Log(MonitorDevice.Server, MonitorCategory.Server, MonitorType.Warning, 0, text);
        try
        {
            var certificates = new GS.Mounts.Infrastructure.Tls.ServerCertificates(
                location.SimulateAll || location.DataFolder is null ? null : Path.Combine(location.DataFolder, "Tls"),
                Environment.MachineName, TimeProvider.System, settings.Server.CertificateFile,
                secrets.Get(Abstractions.Settings.SecretNames.CertificatePassword),
                () => System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces()
                    .Where(n => n.OperationalStatus == System.Net.NetworkInformation.OperationalStatus.Up)
                    .SelectMany(n => n.GetIPProperties().UnicastAddresses.Select(a => a.Address)),
                Say);
            // Made now, so that anything wrong with it is said at the start and not at the first phone.
            certificates.Current();
            return new HttpsOptions(settings.Server.HttpsPort, certificates.Current, certificates.AuthorityCertificate);
        }
        // ArgumentException: a certificate asked for outside its authority's own dates, as after the clock was put back.
        catch (Exception e) when (e is System.Security.Cryptography.CryptographicException or IOException
                                      or UnauthorizedAccessException or ArgumentException)
        {
            Say($"The secure pages could not be set up: {e.Message}");
            return null;
        }
    }

    // The desktop window sits beside the server when installed. Without it (a build run from source), the browser is used.
    private static void OpenWindow(string address)
    {
        var window = Path.Combine(AppContext.BaseDirectory, "GS.Mounts.Desktop.exe");
        if (!File.Exists(window))
        {
            OpenBrowser(address);
            return;
        }

        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(window) { ArgumentList = { address } })?.Dispose();
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            OpenBrowser(address);
        }
    }

    // The desktop window is open already, whether or not its pages have reached the server yet.
    private static bool DesktopRunning()
    {
        // Only this person's window counts: another signed-in user's does not show these pages to this one.
        using var self = System.Diagnostics.Process.GetCurrentProcess();
        var found = System.Diagnostics.Process.GetProcessesByName("GS.Mounts.Desktop");
        try
        {
            return found.Any(p => p.SessionId == self.SessionId);
        }
        finally
        {
            foreach (var p in found) p.Dispose();
        }
    }

    private static void OpenInBrowser(string? browser, string address)
    {
        if (browser is null) OpenBrowser(address);
        else Browsers.Open(browser, address);
    }

    private static void OpenBrowser(string address) => System.Diagnostics.Process.Start(
        new System.Diagnostics.ProcessStartInfo(address) { UseShellExecute = true })?.Dispose();

    // The server runs as the person using it, so their folder is where their GSServer saved its settings.
    private static GsServerImport GsServer(SettingsService settings, MountMonitor monitor, SlotManager slots,
        IReadOnlyList<Abstractions.Drivers.IMountDriverFactory> drivers, SiteManager sites,
        SettingsFiles files) => new(
        settings, monitor, slot => slots[slot].IsRunning,
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        [.. new[] { Environment.SpecialFolder.CommonProgramFilesX86, Environment.SpecialFolder.CommonProgramFiles }
            .Select(f => Path.Combine(Environment.GetFolderPath(f), "ASCOM", "Telescope", "GSServer"))],
        drivers, sites, slot => slots[slot].ActiveOrNull?.Layer.Slewing == true, files.ReadSlotOnto);

    /// <summary>The mounts this server can drive.</summary>
    public static IReadOnlyList<Abstractions.Drivers.IMountDriverFactory> Drivers() => [new SimulatorDriverFactory(), new SkyWatcherDriverFactory()];

    // The server works without its icon, as on a machine with nobody signed in.
    private static TrayIcon? ShowTray(
        SlotManager slots, ServerLifetime lifetime, Uri? ui, Abstractions.Ui.ISupport support,
        DeveloperMenu developer, IAlertService alerts, Abstractions.Settings.ISettingsService settings,
        Action<string, AlertSeverity, string, string> warn)
    {
        try
        {
            return new TrayIcon((confirm, confirmStop) =>
                new TrayMenu(slots, lifetime, confirm, OpenWindow, ui, confirmStop, support, developer, alerts, OpenInBrowser),
                support.SupportDataPath is not null,
                new TrayNotices(alerts, () => settings.Server.NotifyErrors, fromStart: true), alerts);
        }
        catch (Exception e)
        {
            warn(AlertCatalog.ServerTray, AlertSeverity.Warning, "Server", $"No tray icon: {e.Message} {e.InnerException?.Message}");
            return null;
        }
    }

    // Runs something as its block is left.
    private sealed class Last(Action action) : IDisposable
    {
        public void Dispose() => action();
    }

    /// <summary>Runs until asked to end. True if it is to be started again.</summary>
    public static bool Run(CommandLine line, IReadOnlyList<string> arguments)
    {
        using var clock = new MountClock();
        IReadOnlyList<Abstractions.Drivers.IMountDriverFactory> drivers = Drivers();
        var location = DataLocation.Resolve(line, DataFolder, LogFolder);
        // Snapshots can be taken while loading, before there is a monitor to log to.
        var early = new List<(bool Failed, string Message)>();
        Action<bool, string> snapshotNews = (failed, message) =>
        {
            lock (early) early.Add((failed, message));
        };
        using var data = ServerData.Open(
            location, drivers, folder => Copies(folder, LogFolder, (failed, message) => snapshotNews(failed, message)),
            clock);
        foreach (var warning in data.Change.Warnings ?? []) snapshotNews(true, warning);
        if (data.Note.CannotBeRead)
            snapshotNews(true, $"{VersionChangeNote.Name} is held by another program. What it says of a change of "
                               + "version is not known, and a saved ntfy token may be removed, as it may be for "
                               + "another ntfy server.");
        var settings = data.Settings;
        using var monitor = new MountMonitor(location.LogFolder, clock, settings.Server.Logging,
            settings.Server.LogRetentionDays);
        // Each mount's session log begins by saying that GS.Mounts wrote it and which mount it is.
        // Then every setting of that mount (or of the server, for slot 0), as GSServer logs its settings.
        monitor.SessionHeader = slot => [.. StartupInformation.Header(typeof(Server).Assembly, slot),
            .. SettingsLines.Of(slot == 0 ? settings.Server : settings.GetSlot(slot))];
        // A setting changed by a save is logged as it is set, to its mount's session log.
        using var settingChanges = new SettingsChangeLog(settings, monitor);
        void Log(MonitorType type, string message) =>
            monitor.Log(MonitorDevice.Server, MonitorCategory.Server, type, 0, message);
        using var alerts = new AlertService(
            monitor, file: AlertService.FileFor(location.DataFolder, location.SimulateAll));
        // Every error anything logs becomes an alert.
        monitor.Alerted += (_, entry) => alerts.LogError(entry);
        if (monitor.Unusable is { } unusable)
        {
            alerts.Raise(AlertCatalog.ServerLogs, AlertSeverity.Error, null, "Server", unusable, lasting: false);
            System.Diagnostics.Trace.TraceError(unusable);
        }
        void Warn(string key, AlertSeverity severity, string category, string message) =>
            alerts.Raise(key, severity, null, category, message);
        lock (early)
        {
            snapshotNews = new SnapshotAlert(data.Snapshots, alerts, Log).Tell;
            foreach (var (failed, message) in early) snapshotNews(failed, message);
        }
        var cleanly = false;
        try
        {
            StartupInformation.Identify(monitor, typeof(Server).Assembly);
            StartupInformation.Log(monitor, arguments);
            if (location.SupportPath is { } support)
                Warn(AlertCatalog.SupportData, AlertSeverity.Warning, "Support", $"Using support data from {support}");
            if (location.Error is { } refused)
            {
                Warn(AlertCatalog.SupportDataInvalid, AlertSeverity.Error, "Support", refused);
                // Nothing is written to disk, so this is the only other place it can be seen.
                System.Diagnostics.Trace.TraceError(refused);
            }
            if (location.SimulateAll)
                Warn(AlertCatalog.SimulateAll, AlertSeverity.Warning, "Support",
                    "Every configured mount runs on the simulator, and no settings are saved");
            // What libraries and last resorts only trace is wanted in the logs.
            System.Diagnostics.Trace.Listeners.Add(new MonitorTraceListener(monitor, clock));
            // A language on the command line holds for this run, whatever is saved.
            string Language() => line.Language ?? settings.Server.Language;
            // For the tray, whose thread starts later. Numbers on the pages are set request by request.
            System.Globalization.CultureInfo.DefaultThreadCurrentUICulture =
                System.Globalization.CultureInfo.GetCultureInfo(Language());
            var sites = data.Sites;
            data.RaiseLoadWarnings(alerts);
            using var versionNotice = VersionChangeAlert.Watch(alerts, data.Note, data.Change.Message);
            data.Settings.ParkForgotten += (slot, why) => alerts.Raise(AlertCatalog.ParkForgotten(slot),
                AlertSeverity.Warning, slot, "Settings",
                $"{SlotLabel.ChooserName(slot)} is no longer marked parked, as {why}. Check where it stands before moving it",
                lasting: false);
            settings.ServerChanged += (_, _) => monitor.Apply(settings.Server.Logging);
            // The monitor log and the live view's file grow large, so a notice stands for as long as each is on, from the
            // start or once it is ticked.
            var noticed = (monitorLog: false, liveFile: false);
            void FollowLogFiles()
            {
                var logging = settings.Server.Logging;
                if (logging.LogMonitor != noticed.monitorLog)
                {
                    noticed.monitorLog = logging.LogMonitor;
                    if (logging.LogMonitor)
                        Warn(AlertCatalog.MonitorLog, AlertSeverity.Warning, "Logs",
                            "Monitor log is on, so its files grow large. Switch it off with the Monitor button on the Logs page when it is no longer needed");
                    else alerts.Resolve(AlertCatalog.MonitorLog);
                }
                if (logging.LiveToFile == noticed.liveFile) return;
                noticed.liveFile = logging.LiveToFile;
                if (logging.LiveToFile)
                    Warn(AlertCatalog.LiveViewFile, AlertSeverity.Warning, "Logs",
                        "Live view to file is on, so the live view log files grow large. Switch it off with the Live view to file box at the top of the Logs page when it is no longer needed");
                else alerts.Resolve(AlertCatalog.LiveViewFile);
            }
            FollowLogFiles();
            settings.ServerChanged += (_, _) => FollowLogFiles();
            // The sign-in entry follows the setting, and is made right again at each start (the program may have moved).
            void FollowStartWithWindows()
            {
                try
                {
                    WindowsStartup.Apply(settings.Server.StartWithWindows);
                }
                catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException or IOException)
                {
                    monitor.Log(MonitorDevice.Server, MonitorCategory.Server, MonitorType.Warning, 0,
                        $"Start with Windows could not be set: {e.Message}");
                }
            }
            FollowStartWithWindows();
            settings.ServerChanged += (_, _) => FollowStartWithWindows();
            try
            {
                PowerThrottling.OptOut();
            }
            catch (Exception e)
            {
                Warn(AlertCatalog.ServerThrottling, AlertSeverity.Warning, "Server", $"Windows may slow this process: {e.Message}");
            }

            // The computer's account, as GSServer writes at each start. Asking Windows takes a while.
            if (location.LogFolder is { } logs)
                _ = Task.Run(() =>
                {
                    try
                    {
                        EnvironmentFile.Write(logs, arguments);
                    }
                    catch (Exception e)
                    {
                        var unwritten = $"The environment file could not be written: {e.Message}";
                        Log(MonitorType.Warning, unwritten);
                        alerts.Note(AlertCatalog.ServerEnvironment, AlertSeverity.Warning, null, "Support", unwritten);
                    }
                });
            // After loading and any upgrade, and out of the way of starting.
            if (data.Snapshots is { } starting) _ = Task.Run(() => starting.Take("startup"));
            // Declared before the mounts, so that it runs after they have closed and saved where they stand.
            using var closing = new Last(() =>
            {
                if (cleanly) data.Snapshots?.Take("shutdown");
            });

            using var waiter = new HighResolutionWaiter(clock);
            // One for the server: it writes the process part of the once-a-minute Summary line.
            using var processSampler = new Infrastructure.Diagnostics.ProcessSampler(
                clock, Infrastructure.Diagnostics.ProcessSampler.Read, Environment.ProcessorCount,
                line => monitor.Log(MonitorDevice.Server, MonitorCategory.Server, MonitorType.Information, 0, line,
                    "Summary")).Start();
            var pulses = new PulseHistory();
            using var clockSync = new Health.WindowsClockSync();
            using var speech = new Voice.WindowsSpeech();
            var voice = new Voice.VoiceAnnouncer(settings, speech, monitor, Language, alerts, new Voice.ConsoleBeeper());
            // Listening before anything can be commanded.
            using var events = new WindowsEvents();
            // Ends after the mounts, so that what closing them raises is still sent. With the mounts all simulated
            // nothing is written, the secrets included.
            var secrets = new DpapiSecretStore(location.SimulateAll ? null : location.DataFolder);
            // Before anything that could send with it is made.
            StaleNtfyToken.Remove(data.Change, data.Note, secrets, line => Log(MonitorType.Warning, line));
            // A run that stages someone's mounts, or all simulated ones, tells no phone of them.
            var staged = location.SimulateAll || location.SupportPath is not null;
            PhoneAlertSettings PhoneSettings() => Phone.PhoneRules.Staged(settings.Server.PhoneAlerts, staged);
            using var phoneHttp = HttpSender.NewClient();
            Abstractions.Monitoring.IAlertSender[] senders =
            [
                new NtfySender(phoneHttp, PhoneSettings, secrets), new PushoverSender(phoneHttp, PhoneSettings, secrets),
                new WebhookSender(phoneHttp, PhoneSettings, secrets)
            ];
            SlotManager? mounts = null;
            using var phone = new Phone.PhoneAlerts(
                alerts,
                new Phone.PhoneRules(PhoneSettings, slot => mounts?[slot].IsRunning == true, Phone.PhoneText.Group,
                    alerts.LastSaved, slot => mounts?[slot].ActiveOrNull?.Layer.Tracking == true),
                senders, TimeProvider.System, events);
            using var slots = new SlotManager(new SessionServices
            {
                Pulses = pulses, Process = processSampler,
                Settings = settings, Sites = sites, Clock = clock, Time = clock, Waiter = waiter,
                Celestial = new AscomCelestialTransform(), Monitor = monitor,
                LinkLog = new MonitorLinkLog(monitor), Claims = new TransportClaims(),
                Drivers = drivers, KeepAwake = new WindowsKeepAwake(), Voice = voice, Alerts = alerts,
                ClockSync = clockSync, SerialPorts = System.IO.Ports.SerialPort.GetPortNames,
                HealthText = new Health.HealthText(Language),
                Episodes = new Infrastructure.Health.HealthEpisodeLog(clock),
                PecFolder = location.DataFolder is { } dataFolder ? Path.Combine(dataFolder, "Pec") : null,
                PointingModelFolder = location.DataFolder is { } pointingFolder ? Path.Combine(pointingFolder, "PointingModels") : null,
                DriftFolder = location.DataFolder is { } driftFolder ? Path.Combine(driftFolder, "Drift") : null,
                // Not in the backup sets: a cable check carried to another computer would not be of its cables.
                GymFolder = location.DataFolder is { } gymFolder ? Path.Combine(gymFolder, "Gym") : null
            });
            mounts = slots;
            using var watching = new AlertWatcher(slots, settings, sites, alerts, clockSync).Start();
            // Ends before the mounts it looks at are closed.
            using var announcing = voice.Start(slots);
            var circuits = new CircuitTracker(clock, monitor);
            using var lifetime = new ServerLifetime(clock, line.Embedding, () => slots.AnyPulseActive,
                // The slots exist by now, and the lambda reads them only when asked.
                UiActivity.Of(slots, circuits, clock),
                // Generation 2, where long-lived wrappers end up.
                () => GC.Collect(2, GCCollectionMode.Forced, blocking: false),
                // A mount kept for the watchdog after its client was lost is not closed by the server ending.
                () => slots.AnyOpen);

            // For the update check only, which follows a redirect itself and only to GitHub.
            using var http = Infrastructure.Updates.UpdateChecker.NewClient();
            using var safety = new SafetyHandlers(events, slots, lifetime, monitor, alerts,
                alert => phone.SendNow(alert, TimeSpan.FromSeconds(3)));
            events.Start();
            // The address is known only once the server has started, which is before anyone can ask for setup.
            Uri? address = null;
            var coordinator = new SetupCoordinator(
                (slot, session) => OpenBrowser(new Uri(address!, $"mount/{slot}/setup?session={session}").ToString()),
                TimeSpan.FromSeconds(10));
            // Kept in the usual folder in every mode, as the settings may be the ones overridden.
            var choices = new SupportChoices(DataFolder);
            var supportTools = new SupportTools(
                data.Snapshots, location.LogFolder ?? "", location.SupportPath, location.SimulateAll,
                folder => System.Diagnostics.Process.Start(
                    new System.Diagnostics.ProcessStartInfo(folder) { UseShellExecute = true })?.Dispose(),
                choices);
            var files = new SettingsFiles(
                settings, [.. drivers.Select(d => d.DriverId)], slot => slots[slot].IsRunning, sites, [.. drivers], secrets, monitor);
            sites.Monitor = monitor;
            var slotDirectory = new SlotDirectory(slots, settings, pulses, sites, monitor);
            using var gamepad = new Gamepad.GamepadController(
                settings, slotDirectory, new Gamepad.PadSelector(new Gamepad.XInputGamepad(), new Gamepad.WinmmGamepad()), monitor);
            using var looking = new Gamepad.GamepadLoop(gamepad);
            var access = new AccessPin(secrets, TimeProvider.System,
                line => monitor.Log(MonitorDevice.Server, MonitorCategory.Server, MonitorType.Warning, 0, line));
            var https = SecurePages(settings, secrets, location, monitor);
            // Asks GitHub once a day for a newer release, 30 seconds after the pages are up; the cache sits beside the
            // settings. A build made for debugging never asks.
            using var updates = new Infrastructure.Updates.UpdateChecker(
                http, () => settings.Server.Updates, RunningVersion, DeveloperBuild,
                location.SimulateAll ? null : location.DataFolder, TimeProvider.System,
                line => monitor.Log(MonitorDevice.Server, MonitorCategory.Server, MonitorType.Information, 0, line),
                monitor);
            var ui = StartUi(settings.Server.KestrelPort, slotDirectory, monitor, circuits,
                new SlotSetup(slots, settings, drivers, monitor: monitor), coordinator, GsServer(settings, monitor, slots, drivers, sites, files),
                new ServerSetup(settings, clock, settings.Server.KestrelPort, slots: slots, pin: access,
                    network: settings.Server.LanEnabled, httpsPort: https is null ? null : settings.Server.HttpsPort,
                    authority: https?.Authority is not null, secrets: secrets, monitor: monitor),
                new LogSource(monitor, location.LogFolder ?? ""), Language, sites, speech,
                files, supportTools, alerts,
                new AlertPreferences(
                    () => settings.Server.ToastWarnings, slot => settings.GetSlot(slot).PageNotices,
                    () => settings.Server.MarkReadOnClose, level => settings.Server.ClosesAfter(level)),
                Warn, gamepad, settings,
                new WizardDrafts(location.DataFolder ?? DataFolder, () => DateTime.UtcNow),
                new PhoneSetup(settings, secrets, senders, phone.Status, monitor, phone.Unblock, staged ? null : alerts,
                    () => StaleNtfyToken.Saved(data.Note, line => Log(MonitorType.Warning, line))),
                access, https, updates);
            address = ui?.Address;
            // Off the thread that saved: a change of the update settings is followed at once.
            settings.ServerChanged += (_, _) => _ = Task.Run(updates.SettingsChangedAsync);
            if (ui is not null) updates.Start();
            // A person starting the server gets what they chose, unless the window is open already; a client starting it
            // over COM, or Windows at sign-in, gets nothing.
            if (ui is not null && !line.Embedding && !line.OpenNothing && !DesktopRunning())
            {
                switch (settings.Server.OpenOnStartup)
                {
                    case OpenChoice.Desktop: OpenWindow(ui.Address.ToString()); break;
                    case OpenChoice.Browser: OpenBrowser(ui.Address.ToString()); break;
                }
            }

            // A mount connected by a client while nothing is on the pages: the person's choice opens them.
            if (ui is not null)
            {
                var pages = ui.Address.ToString();
                var onConnect = new OpenOnConnect(
                    () => settings.Server.OpenOnFirstConnect, () => circuits.AnyOpen,
                    DesktopRunning,
                    () => OpenWindow(pages), () => OpenBrowser(pages), TimeProvider.System);
                foreach (var session in slots.Sessions)
                {
                    session.MountConnected += _ =>
                    {
                        try
                        {
                            onConnect.MountConnected();
                        }
                        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
                        {
                            Log(MonitorType.Warning, $"The pages could not be opened: {e.Message}");
                        }
                    };
                }
            }

            var developer = new DeveloperMenu(choices, location.Overridden || location.SimulateAll);
            using var tray = ShowTray(slots, lifetime, ui?.Address, supportTools, developer, alerts, settings, Warn);

            var context = new ComContext(lifetime, slots, monitor, settings, clock, new WindowsProcessTable())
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
                // GSServer's entry for it, by which the Tools site lists the shutdown.
                monitor.Log(MonitorDevice.Server, MonitorCategory.Server, MonitorType.Information, 0,
                    "GS.Mounts: Shutdown", "Main");
            }
            // The window showing these pages goes with the server; one that is to start again keeps it.
            if (ui is not null && !lifetime.RestartRequested) ServerWindow.Tell(ui.Address);
            ui?.DisposeAsync().AsTask().GetAwaiter().GetResult();
            cleanly = true;
            return lifetime.RestartRequested;
        }
        catch (Exception e)
        {
            Log(MonitorType.Error, $"The server failed: {e}");
            throw;
        }
    }
}
