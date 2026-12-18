// Copyright(C) 2019-2026 Rob Morgan (robert.morgan.e@gmail.com). Licensed under the GNU GPL v3 or later.
using System.Text.RegularExpressions;

namespace GS.Mounts.WebUI.Tours;

/// <summary>One stop of a tour: the part of the page to light and what to say about it.</summary>
/// <param name="Selector">
/// A CSS selector for the part. A part that is not on the page (a card switched off, a mount not connected) is left out.
/// </param>
/// <param name="Key">
/// The step's name: its title is the text <c>Tour{Key}Title</c> and its words <c>Tour{Key}Body</c>.
/// </param>
public sealed record TourStep(string Selector, string Key);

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

    [GeneratedRegex(@"^/mount/\d+/?$")]
    private static partial Regex MainTab();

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

    /// <summary>Every step of every tour, for checking them.</summary>
    public static IEnumerable<TourStep> All => Window.Concat(Overview).Concat(Mount);
}
