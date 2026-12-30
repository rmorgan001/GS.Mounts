// Copyright(C) 2019-2026 Rob Morgan (robert.morgan.e@gmail.com). Licensed under the GNU GPL v3 or later.
using System.Text.RegularExpressions;
using GS.Mounts.Abstractions.Ui;

namespace GS.Mounts.WebUI.Tours;

/// <summary>One stop of a tour: the part of the page to light and what to say about it.</summary>
/// <param name="Selector">
/// A CSS selector for the part. A part that is not on the page (a card switched off, a mount not connected) is left out.
/// </param>
/// <param name="Key">
/// The step's name: its title is the text <c>Tour{Key}Title</c> and its words <c>Tour{Key}Body</c>.
/// </param>
/// <param name="Page">
/// The page the part is on, such as <c>mount/{slot}/setup</c>, when it is not the page the tour began on: the tour
/// goes there. Null for a part on the page the tour is shown on.
/// </param>
/// <param name="Sample">
/// The card shows an example notice, drawn in the card and labelled as an example: the list may be empty, and a made-up
/// notice must not be put in it, where the tray and the phone would take it for a real one.
/// </param>
/// <param name="Image">
/// A picture for the card, as an address under the site's root. A step with no <paramref name="Selector"/> lights no part:
/// it is a card in the middle of the dimmed page, for what is not on the page at all, such as the tray icon.
/// A drawing (<c>.svg</c>) takes the theme's colours, and is told in words by the text <c>Tour{Key}Picture</c>.
/// </param>
public sealed record TourStep(string Selector, string Key, string? Page = null, string? Image = null, bool Sample = false);

/// <summary>A tour about a subject rather than a page: it may take the reader from page to page.</summary>
/// <param name="Name">The topic's name; its words in the menu are <c>TourTopic{Name}</c>.</param>
/// <param name="Steps">What it shows, in order.</param>
public sealed record TourTopic(string Name, IReadOnlyList<TourStep> Steps);

/// <summary>The tours, and which one a page has.</summary>
public static partial class TourSteps
{
    /// <summary>The top bar and the menu, which every page has.</summary>
    public static IReadOnlyList<TourStep> Window { get; } =
    [
        new("header button.stop", "ShellStop"),
        new("header .alert-centre", "ShellAlerts"),
        new("header .theme-switch", "ShellColours"),
        new(".workspace > nav", "ShellMenu"),
        new("header .help-button", "ShellHelp")
    ];

    /// <summary>The Overview page's own parts.</summary>
    public static IReadOnlyList<TourStep> Overview { get; } =
    [
        new("table.overview", "OverviewTable"),
        new("table.overview td.health", "OverviewHealth"),
        new("table.overview td.episodes", "OverviewEpisodes"),
        new("table.overview td.overview-pointing", "OverviewPointing"),
        new(".overview-actions .wizard-button", "OverviewWizard"),
        new(".overview-actions .quick-start", "OverviewQuickStart")
    ];

    /// <summary>A mount's Main tab.</summary>
    public static IReadOnlyList<TourStep> Mount { get; } =
    [
        new(".coord-panel", "MountCoordinates"),
        new(".mount-page .toolbar", "MountConnect"),
        new(".mount-tabs", "MountTabs"),
        new("[data-card=\"actions\"]", "MountActions"),
        new("[data-card=\"hand\"]", "MountHand"),
        new("[data-card=\"gauges\"]", "MountGauges"),
        new(".panel-bar", "MountPanels"),
        new("footer.status-bar", "MountStatus")
    ];

    /// <summary>
    /// How to use the phone, in the order it must be done: the server's network door and its restart, trusting it,
    /// letting a mount in and its code, the phone's own page, and alerts. The codes are not on the pages until the
    /// server has been restarted with network access on, and a step whose part is absent is passed over.
    /// </summary>
    public static IReadOnlyList<TourStep> Phone { get; } =
    [
        new("[data-card=\"server\"]", "PhoneServer", "settings"),
        new("figure.qr[data-qr=\"trust\"]", "PhoneTrust", "settings"),
        new("[data-card=\"tabs\"]", "PhoneAccess", "mount/{slot}/setup"),
        new("[data-card=\"tabs\"] figure.qr", "PhoneCode", "mount/{slot}/setup"),
        new(".hc-status", "PhoneHandStatus", "hc/{slot}"),
        new(".hc-rates", "PhoneHandRates", "hc/{slot}"),
        new(".hc-pad-side", "PhoneHandPad", "hc/{slot}"),
        new(".hc-row", "PhoneHandPark", "hc/{slot}"),
        new(".hc-stop", "PhoneHandStop", "hc/{slot}"),
        new("[data-card=\"phone\"]", "PhoneAlerts", "settings")
    ];

    /// <summary>Where the site's own files are served from: the pages' library, not the site's root.</summary>
    public const string Assets = "_content/GS.Mounts.WebUI/";

    private const string MenuPicture = Assets + "images/tray-menu.jpg";

    /// <summary>
    /// The server's icon in the Windows tray and its menu. They are not on any page, so the steps light nothing: each is
    /// a card: the first shows the icon, the rest the menu.
    /// </summary>
    public static IReadOnlyList<TourStep> Tray { get; } =
    [
        new("", "TrayIcon", Image: Assets + "greenswamp.ico"),
        new("", "TrayMenu", Image: MenuPicture),
        new("", "TrayStop", Image: MenuPicture),
        new("", "TrayOpen", Image: MenuPicture),
        new("", "TrayExit", Image: MenuPicture)
    ];

    /// <summary>
    /// The notices: the badge in the top bar, the Notices page, the card in the settings that says how they reach you and
    /// the tray menu's entry. The steps on a page with no notices are passed over; the card on what a notice says is not
    /// tied to a part, so that it is there to read either way.
    /// </summary>
    public static IReadOnlyList<TourStep> Notices { get; } =
    [
        new("header .alert-centre .alert-badge", "NoticesBadge"),
        new(".notice-slot-tabs", "NoticesGroup", "notices"),
        new(".notice-tabs", "NoticesTabs", "notices"),
        new(".notice-search", "NoticesFilter", "notices"),
        new("", "NoticesWhat", "notices", Sample: true),
        new(".ack-all", "NoticesTidy", "notices"),
        new(".alerts-page a.export", "NoticesExport", "notices"),
        new(".notice-log-path", "NoticesLogs", "notices"),
        new("[data-card=\"alerts\"]", "NoticesDelivery", "settings"),
        new("[data-card=\"notices\"]", "NoticesMount", "mount/{slot}/setup"),
        new("", "NoticesTray", "settings", Assets + "images/tray-menu.jpg")
    ];

    private const string LogPicture = Assets + "images/log-folder.jpg";

    /// <summary>The log files and the folders beside them in Documents\GS.Mounts: each step is a card with a picture of them.</summary>
    public static IReadOnlyList<TourStep> Logs { get; } =
    [
        new("", "LogFolder", Image: LogPicture),
        new("", "LogMount", Image: LogPicture),
        new("", "LogSession", Image: LogPicture),
        new("", "LogError", Image: LogPicture),
        new("", "LogMonitor", Image: LogPicture),
        new("", "LogSettings", Image: LogPicture),
        new("", "LogSupport", Image: LogPicture)
    ];

    /// <summary>The Logs page: where its lines come from, the filters, the live view and its file, the Monitor dialog, and the lines.</summary>
    public static IReadOnlyList<TourStep> LogsPage { get; } =
    [
        new("[data-filter=\"source\"]", "LogsSource", "logs"),
        new("[data-filter=\"slot\"]", "LogsSlot", "logs"),
        new("[data-filter=\"devices\"]", "LogsDevices", "logs"),
        new("[data-filter=\"category\"]", "LogsCategory", "logs"),
        new("[data-filter=\"types\"]", "LogsTypes", "logs"),
        new("[data-live=\"view\"]", "LogsLive", "logs"),
        new("[data-live=\"file\"]", "LogsLiveFile", "logs"),
        new("button.monitor-open", "LogsMonitor", "logs"),
        new("table.log", "LogsTable", "logs")
    ];

    /// <summary>
    /// The Settings page: its cards, one by one, and the row of buttons that saves them. The gamepad's card is only on
    /// a computer that has one, and a step for a part that is not there is passed over.
    /// </summary>
    public static IReadOnlyList<TourStep> SettingsPage { get; } =
    [
        new(".cards-all", "SettingsCards", "settings"),
        new("[data-card=\"server\"]", "SettingsServer", "settings"),
        new("[data-card=\"alerts\"]", "SettingsStartup", "settings"),
        new("[data-card=\"menu\"]", "SettingsMenu", "settings"),
        new("[data-card=\"updates\"]", "SettingsUpdates", "settings"),
        new("[data-card=\"phone\"]", "SettingsPhone", "settings"),
        new("[data-card=\"gamepad\"]", "SettingsGamepad", "settings"),
        new("[data-card=\"ascom\"]", "SettingsAscom", "settings"),
        new("[data-card=\"developer\"]", "SettingsDeveloper", "settings"),
        new(".row.actions.sticky", "SettingsSave", "settings")
    ];

    /// <summary>A mount's Charts tab: what its two charts show, how to run them and where their options are.</summary>
    public static IReadOnlyList<TourStep> ChartsTab { get; } =
    [
        new(".charts-card .chart-bar .segmented", "ChartsKinds", "mount/{slot}?tab=charts"),
        new(".charts-card .chart-bar", "ChartsControls", "mount/{slot}?tab=charts"),
        new(".charts-card .chart-legend", "ChartsLegend", "mount/{slot}?tab=charts"),
        new(".charts-card .plot-area", "ChartsPlot", "mount/{slot}?tab=charts"),
        new(".charts-card .tools button.turn", "ChartsOptions", "mount/{slot}?tab=charts")
    ];

    /// <summary>A mount's Stats tab: the figures for the link to the mount and the dial that sums them up.</summary>
    public static IReadOnlyList<TourStep> StatsTab { get; } =
    [
        new("section.statistics:not(.link-health)", "StatsTable", "mount/{slot}?tab=stats"),
        new("section.link-health", "StatsHealth", "mount/{slot}?tab=stats")
    ];

    /// <summary>A mount's Snap tab: the two camera ports, how a sequence is run and watched, and where it is set up.</summary>
    public static IReadOnlyList<TourStep> SnapTab { get; } =
    [
        new(".snap-card .snap-port", "SnapPorts", "mount/{slot}?tab=snap"),
        new(".snap-card .snap-port .row", "SnapRun", "mount/{slot}?tab=snap"),
        new(".snap-card .snap-port progress", "SnapProgress", "mount/{slot}?tab=snap"),
        new(".snap-card .tools button.turn", "SnapOptions", "mount/{slot}?tab=snap")
    ];

    /// <summary>A mount's 3D Model tab: the mount drawn as it stands, what is written over it and where it is set up.</summary>
    public static IReadOnlyList<TourStep> ModelTab { get; } =
    [
        new(".model3d-card .model3d-canvas", "ModelView", "mount/{slot}?tab=model"),
        new(".model3d-card .coords, .model3d-card .coord-grid", "ModelCoords", "mount/{slot}?tab=model"),
        new(".model3d-card .mount-state, .model3d-card .grid-state", "ModelState", "mount/{slot}?tab=model"),
        new(".model3d-card button.heading", "ModelHeading", "mount/{slot}?tab=model"),
        new(".model3d-card .tools button.turn", "ModelOptions", "mount/{slot}?tab=model")
    ];

    /// <summary>A mount's PEC tab: capturing the worm's error, the curve made of it, resyncing it and playing it back.</summary>
    public static IReadOnlyList<TourStep> PecTab { get; } =
    [
        new(".pec-card .pec-warning", "PecWarning", "mount/{slot}?tab=pec"),
        new(".pec-card .pec-capture", "PecCapture", "mount/{slot}?tab=pec"),
        new(".pec-card .pec-curve-part", "PecCurve", "mount/{slot}?tab=pec"),
        new(".pec-card .pec-resync", "PecResync", "mount/{slot}?tab=pec"),
        new(".pec-card .pec-playback", "PecPlayback", "mount/{slot}?tab=pec"),
        new(".pec-card .pec-models-part", "PecModels", "mount/{slot}?tab=pec"),
        new(".pec-card .tools button.turn", "PecOptions", "mount/{slot}?tab=pec"),
        new(".pec-card .tools a.pec-help", "PecHelp", "mount/{slot}?tab=pec")
    ];

    /// <summary>
    /// A mount's Polar tab: the pole-star clock, what it is worked out from, turning RA to home and the card's settings,
    /// then the drift alignment's header, stages, message bar, error, plot, buttons and settings.
    /// The step for turning RA home is passed over while RA is at home.
    /// </summary>
    public static IReadOnlyList<TourStep> PolarTab { get; } =
    [
        new(".pole-clock-card .pole-reticle", "PolarDial", "mount/{slot}?tab=polar"),
        new(".pole-clock-card .pole-readout", "PolarReading", "mount/{slot}?tab=polar"),
        new(".pole-clock-card .pole-detail", "PolarDetail", "mount/{slot}?tab=polar"),
        new(".pole-clock-card .pole-site", "PolarSite", "mount/{slot}?tab=polar"),
        new(".pole-clock-card .pole-ra-home", "PolarRaHome", "mount/{slot}?tab=polar"),
        new(".pole-clock-card .tools button.turn", "PolarOptions", "mount/{slot}?tab=polar"),
        new(".drift-card .drift-header", "DriftHeader", "mount/{slot}?tab=polar"),
        new(".drift-card .drift-stages", "DriftStages", "mount/{slot}?tab=polar"),
        new(".drift-card .drift-bar", "DriftBar", "mount/{slot}?tab=polar"),
        new(".drift-card .drift-readout", "DriftReadout", "mount/{slot}?tab=polar"),
        new(".drift-card .drift-plot-wrap", "DriftPlot", "mount/{slot}?tab=polar"),
        new(".drift-card .drift-buttons", "DriftButtons", "mount/{slot}?tab=polar"),
        new(".drift-card .tools button.turn", "DriftOptions", "mount/{slot}?tab=polar")
    ];

    /// <summary>
    /// A mount's Points tab, from the top of the card down, then the button that turns it over to the models and settings.
    /// The sections are folded, so their headings are what is lit; the sky plot is passed over until there is a sync.
    /// </summary>
    public static IReadOnlyList<TourStep> PointsTab { get; } =
    [
        new(".pointing-card", "PointsCard", "mount/{slot}?tab=points"),
        new(".pointing-card .face.front .pm-fold-all", "PointsFold", "mount/{slot}?tab=points"),
        new(".pointing-card .pm-actions .pm-model-buttons", "PointsButtons", "mount/{slot}?tab=points"),
        new(".pointing-card details.pm-top", "PointsTop", "mount/{slot}?tab=points"),
        new(".pointing-card details.pm-selected", "PointsSelected", "mount/{slot}?tab=points"),
        new(".pointing-card .sky-plot", "PointsSky", "mount/{slot}?tab=points"),
        new(".pointing-card details.pm-numbers", "PointsNumbers", "mount/{slot}?tab=points"),
        new(".pointing-card details.pm-checks", "PointsChecks", "mount/{slot}?tab=points"),
        new(".pointing-card details.pm-series", "PointsSeries", "mount/{slot}?tab=points"),
        new(".pointing-card .tools button.turn", "PointsBack", "mount/{slot}?tab=points")
    ];

    /// <summary>
    /// A mount's Setup page: its cards, one by one, and the row of buttons that saves them. The page is the mount's own,
    /// and a step for a card that is not on it is passed over, as are those on the GoTo side for a mount that is not a
    /// German equatorial one.
    /// </summary>
    public static IReadOnlyList<TourStep> SetupPage { get; } =
    [
        new(".setup-all", "SetupCards", "mount/{slot}/setup"),
        new("[data-card=\"mount\"]", "SetupMount", "mount/{slot}/setup"),
        new("[data-card=\"advanced\"]", "SetupAdvanced", "mount/{slot}/setup"),
        new("[data-card=\"site\"]", "SetupSite", "mount/{slot}/setup"),
        new("[data-card=\"telescope\"]", "SetupTelescope", "mount/{slot}/setup"),
        new("[data-card=\"can\"]", "SetupCan", "mount/{slot}/setup"),
        new("[data-card=\"prompts\"]", "SetupPrompts", "mount/{slot}/setup"),
        new("[data-card=\"tabs\"]", "SetupTabs", "mount/{slot}/setup"),
        new("[data-card=\"notices\"]", "SetupNotices", "mount/{slot}/setup"),
        new("[data-card=\"voice\"]", "SetupVoice", "mount/{slot}/setup"),
        new("[data-card=\"limits\"]", "SetupLimits", "mount/{slot}/setup"),
        new("[name=\"GotoSide\"]", "SetupGotoSide", "mount/{slot}/setup"),
        new("[name=\"KeepSideMove\"]", "SetupKeepSideMove", "mount/{slot}/setup"),
        new("[name=\"TrackingMargin\"]", "SetupTrackingMargin", "mount/{slot}/setup"),
        new("[data-card=\"rates\"]", "SetupRates", "mount/{slot}/setup"),
        new("[data-card=\"moverates\"]", "SetupMoveRates", "mount/{slot}/setup"),
        new("[data-card=\"pulserates\"]", "SetupPulseRates", "mount/{slot}/setup"),
        new("[data-card=\"health\"]", "SetupHealth", "mount/{slot}/setup"),
        new("[data-card=\"watchdog\"]", "SetupWatchdog", "mount/{slot}/setup"),
        new(".row.actions.sticky", "SetupSave", "mount/{slot}/setup")
    ];

    /// <summary>The step that shows the notice of a mount stopped at the meridian limit.</summary>
    public const string LimitNotice = "MeridianNotice";

    /// <summary>The Limits card of a German mount: the only kind whose card has the GoTo side.</summary>
    private const string GermanLimits = "[data-card=\"limits\"]:has([name=\"GotoSide\"]) ";

    /// <summary>
    /// Meridian flips, and which GoTo side to pick: what a flip is, the settings on the Limits card, the dials and the
    /// button on the mount's page, the notice, and where the help says more. A part that is not on the page, as the
    /// dials of a mount that is not connected, is passed over. So are the settings, the flip angles dial and the flip
    /// button of a mount that is not German equatorial, which does no meridian flip.
    /// </summary>
    public static IReadOnlyList<TourStep> MeridianFlips { get; } =
    [
        new("", "MeridianTwoWays", Image: Assets + "images/pier-sides.svg"),
        new(GermanLimits + "[name=\"HourAngleEast\"]", "MeridianFlipAngles", "mount/{slot}/setup"),
        new("[name=\"GotoSide\"]", "MeridianGotoSide", "mount/{slot}/setup"),
        new("[name=\"TrackingMargin\"]", "MeridianMargin", "mount/{slot}/setup"),
        new(GermanLimits + "[name=\"MeridianAction\"]", "MeridianAction", "mount/{slot}/setup"),
        new("[data-gauge=\"HourAngle\"]", "MeridianDial", "mount/{slot}"),
        new("[data-gauge=\"Headroom\"]", "MeridianHeadroom", "mount/{slot}"),
        new(".flip-sop[data-flip=\"FlipSop\"]", "MeridianFlipButton", "mount/{slot}"),
        new("", LimitNotice, "notices", Sample: true),
        new("", "MeridianMore")
    ];

    /// <summary>
    /// The Sites page: the list and its buttons, then the parts of the form that Add or Edit opens. The form's steps are
    /// passed over while it is closed; the step between them, which lights nothing, says so.
    /// </summary>
    public static IReadOnlyList<TourStep> SitesPage { get; } =
    [
        new("table.sites", "SitesTable", "sites"),
        new("table.sites td .row", "SitesRow", "sites"),
        new(".sites-add", "SitesAdd", "sites"),
        new("", "SitesForm", "sites"),
        new(".site-gps", "SitesGps", "sites"),
        new(".cards.actions section", "SitesPlace", "sites"),
        new(".horizon-plot", "SitesHorizon", "sites"),
        new(".horizon-rows", "SitesHorizonRows", "sites"),
        new("label.button.file", "SitesImport", "sites"),
        new(".site-save", "SitesSave", "sites")
    ];

    /// <summary>The topics, in the order the Tour menu lists them.</summary>
    public static IReadOnlyList<TourTopic> Topics { get; } =
    [
        new("Phone", Phone), new("Tray", Tray), new("Logs", Logs), new("LogsPage", LogsPage),
        new("SettingsPage", SettingsPage), new("SetupPage", SetupPage),
        new("MeridianFlips", MeridianFlips), new("SitesPage", SitesPage), new("ChartsTab", ChartsTab),
        new("StatsTab", StatsTab), new("SnapTab", SnapTab), new("ModelTab", ModelTab), new("PecTab", PecTab),
        new("PolarTab", PolarTab), new("PointsTab", PointsTab), new("Notices", Notices)
    ];

    /// <summary>The setup wizard's steps, in order: each has a card of guidance, <c>TourWizardCoach{name}Title</c> and <c>Body</c>.</summary>
    public static IReadOnlyList<string> WizardSteps { get; } = ["Connection", "Site", "Home", "Limits", "Summary"];

    /// <summary>The part of the wizard's page that holds the step, which the guide rings.</summary>
    public const string WizardCard = ".cards.wizard > section";

    [GeneratedRegex(@"^/mount/\d+/?$")]
    private static partial Regex MainTab();

    [GeneratedRegex(@"^/mount/(\d+)(/|$)")]
    private static partial Regex MountPath();

    /// <summary>The mount a page is about, or the first when it is about none.</summary>
    public static int SlotOf(string path) =>
        int.TryParse(MountPath().Match("/" + path.Trim('/')).Groups[1].Value, out var slot) && slot > 0 ? slot : 1;

    /// <summary>A step's page for a mount, in the form compares; null when it is on the page it began on.</summary>
    public static string? PageOf(TourStep step, int slot) =>
        step.Page is null ? null : Place(step.Page.Replace("{slot}", slot.ToString(System.Globalization.CultureInfo.InvariantCulture)));

    /// <summary>
    /// Where a page is, for comparing: its path as <see cref="Normal"/> gives it, and the tab of a mount's page when it
    /// has one other than the main. The tabs share a path, and a tour must tell one from another.
    /// </summary>
    public static string Place(string pathAndQuery)
    {
        var tab = Regex.Match(pathAndQuery, @"[?&]tab=([^&#]*)").Groups[1].Value.ToLowerInvariant();
        return tab.Length == 0 || tab == "main" ? Normal(pathAndQuery) : Normal(pathAndQuery) + "?tab=" + tab;
    }

    /// <summary>The hand control pages, which have a layout of their own: no top bar, no menu, no Tour button.</summary>
    public static bool IsHandControl(string page) => Normal(page).Split('/')[0] == "hc";

    /// <summary>A page's path without its query or slashes, in lower case, so that two spellings of one page compare equal.</summary>
    public static string Normal(string path)
    {
        var query = path.IndexOf('?');
        return (query < 0 ? path : path[..query]).Trim('/').ToLowerInvariant();
    }

    /// <summary>
    /// The tour for a page: its name, which is also what is remembered of having been offered it, and its steps. The
    /// Overview page starts with the window; a mount's Main tab has its own; any other page has the window alone.
    /// </summary>
    /// <param name="path">The page's path, such as <c>/mount/1</c>.</param>
    /// <param name="query">The page's query string, with or without its <c>?</c>.</param>
    public static (string Name, IReadOnlyList<TourStep> Steps) For(string path, string query)
    {
        path = "/" + path.Trim('/');
        if (path == "/") return ("overview", [.. Window, .. Overview]);
        // The other tabs show other things: they have the window's tour until they have their own.
        var tab = Regex.Match(query ?? "", @"[?&]tab=([^&]*)").Groups[1].Value;
        return MainTab().IsMatch(path) && (tab.Length == 0 || tab == "main") ? ("mount", Mount) : ("window", Window);
    }

    /// <summary>Points at one item of the left menu, by its name in <see cref="MenuItems"/>.</summary>
    public static string MenuSelector(string name) => $".workspace > nav [data-menu=\"{name}\"]";

    /// <summary>
    /// The steps without those that point at an item the menu does not show. A step that points at a page stays, and so
    /// does one that points at Settings, which always shows.
    /// </summary>
    /// <param name="steps">A tour's steps.</param>
    /// <param name="shown">The items the menu shows, as <see cref="MenuItems.Shown"/> gives them.</param>
    public static IReadOnlyList<TourStep> InMenu(IReadOnlyList<TourStep> steps, IReadOnlySet<string> shown) =>
        [.. steps.Where(step => MenuPart().Match(step.Selector) is not { Success: true } item
                                || item.Groups[1].Value is MenuItems.Settings || shown.Contains(item.Groups[1].Value))];

    [GeneratedRegex("""\[data-menu="([^"]+)"\]""")]
    private static partial Regex MenuPart();

    /// <summary>
    /// A topic about a tab of a mount's page, which the page shows only while the mount is connected: with no mount
    /// connected there is nothing to light, so the tour says so instead of passing every step over.
    /// </summary>
    public static bool NeedsMount(TourTopic topic) => topic.Steps.Any(s => s.Page?.Contains("?tab=", StringComparison.Ordinal) == true);

    /// <summary>Every step of every tour, for checking them.</summary>
    public static IEnumerable<TourStep> All => Window.Concat(Overview).Concat(Mount).Concat(Topics.SelectMany(t => t.Steps));
}
