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
using System.Text;
using GS.Mounts.Abstractions;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;

namespace GS.Mounts.WebUI.ViewModels;

/// <summary>Which notices to show: a notice is on one list or the other.</summary>
public enum NoticeTab
{
    /// <summary>Those not yet marked read.</summary>
    Unread,
    /// <summary>Those marked read.</summary>
    Read
}

/// <summary>The order of the list.</summary>
public enum NoticeOrder
{
    /// <summary>The latest first.</summary>
    Newest,
    /// <summary>The earliest first.</summary>
    Oldest,
    /// <summary>The most serious first, the latest of those first.</summary>
    Worst
}

/// <summary>The notices of one mount, or of the server.</summary>
/// <param name="Slot">The mount's slot, or null for the server.</param>
/// <param name="Label">Its name.</param>
/// <param name="Rows">Its notices, newest first.</param>
public sealed record NoticeGroup(int? Slot, string Label, IReadOnlyList<Alert> Rows);

/// <summary>The notices, filtered, ordered and paged: the notices page.</summary>
public sealed class AlertsViewModel(IAlertService alerts)
{
    /// <summary>How many notices are drawn at first, and how many more each "Show more" adds.</summary>
    public const int PageSize = 50;

    private int? _slot;
    private AlertSeverity? _severity;
    private NoticeTab _tab;
    private string _search = "";
    private NoticeOrder _order;

    /// <summary>The slot to show, 0 for the server, or null for all.</summary>
    public int? Slot { get => _slot; set { _slot = value; Filtered(); } }

    /// <summary>The severity to show, or null for all.</summary>
    public AlertSeverity? Severity { get => _severity; set { _severity = value; Filtered(); } }

    /// <summary>The unread, or the read.</summary>
    public NoticeTab Tab { get => _tab; set { _tab = value; Filtered(); } }

    /// <summary>Words the notice must hold, in its message, details, category or mount's name; empty for all.</summary>
    public string Search { get => _search; set { _search = value; Filtered(); } }

    /// <summary>The order of the list.</summary>
    public NoticeOrder Order { get => _order; set { _order = value; Limit = PageSize; } }

    /// <summary>How many of the notices are drawn: more after "Show more", and the first page again when the list changes.</summary>
    public int Limit { get; private set; } = PageSize;

    /// <summary>The notices of the list chosen that pass the filters, in the order chosen.</summary>
    public IReadOnlyList<Alert> Shown => InOrder(alerts.All().Where(Passes));

    private IReadOnlyList<Alert> InOrder(IEnumerable<Alert> passing) =>
    [
        .. Order switch
        {
            NoticeOrder.Oldest => passing.Reverse(),
            NoticeOrder.Worst => passing.OrderByDescending(a => a.Severity),
            _ => passing
        }
    ];

    /// <summary>How many pass the filters, drawn or not.</summary>
    public int Total => alerts.All().Count(Passes);

    /// <summary>Draws the next page.</summary>
    public void ShowMore() => Limit += PageSize;

    // The notices that passed the filters when the list was last drawn, past the first page too; null before any
    // drawing, and once a filter has changed since.
    private HashSet<long>? _drawn;

    // A filter changed: the first page again, and what was drawn is no longer what the filters show.
    private void Filtered()
    {
        Limit = PageSize;
        _drawn = null;
    }

    /// <summary>
    /// The first of those shown, up to the limit, by mount in order and then the server. A mount with none is left
    /// out. Reading this is the drawing of the list: "Mark all read" then takes what passed the filters here.
    /// </summary>
    public IReadOnlyList<NoticeGroup> Groups
    {
        get
        {
            var shown = Shown;
            _drawn = [.. shown.Select(a => a.Id)];
            return
            [
                .. shown.Take(Limit).GroupBy(a => a.Slot).OrderBy(g => g.Key ?? int.MaxValue)
                    .Select(g => new NoticeGroup(g.Key, Label(g.Key), [.. g]))
            ];
        }
    }

    /// <summary>All not yet read: the menu's number.</summary>
    public int Unread => alerts.All().Count(a => a.Unread);

    /// <summary>
    /// How many the Unread list holds as the search and the severity list now narrow it, of the slot chosen or of all
    /// with none: the number on the Unread button.
    /// </summary>
    public int UnreadHere => alerts.All().Count(a => Open(a) && Narrowed(a));

    /// <summary>How many the Read list holds, narrowed likewise: the number on the Read button.</summary>
    public int ReadHere => alerts.All().Count(a => !Open(a) && Narrowed(a));

    /// <summary>
    /// The mount whose notices the counts below take in, or 0 for the server's: on a mount's own pages, and on the
    /// Notices page by the tab chosen there. Null for all.
    /// </summary>
    public int? CountsMount { get; set; }

    /// <summary>Unread critical notices: their badge.</summary>
    public int Criticals => Count(AlertSeverity.Critical);

    /// <summary>Unread errors: their badge.</summary>
    public int Errors => Count(AlertSeverity.Error);

    /// <summary>Unread warnings: their badge.</summary>
    public int Warnings => Count(AlertSeverity.Warning);

    /// <summary>Unread information: its badge.</summary>
    public int Infos => Count(AlertSeverity.Info);

    private int Count(AlertSeverity level) =>
        alerts.All().Count(a => a.Unread && a.Severity == level && (CountsMount is null || (a.Slot ?? 0) == CountsMount));

    /// <summary>
    /// The unread critical notices, errors, warnings and information of each mount, and of the server with 0: the
    /// numbers on the tabs, in one pass.
    /// </summary>
    public IReadOnlyDictionary<int, (int Critical, int Error, int Warning, int Info)> TabCounts()
    {
        var counts = new Dictionary<int, (int Critical, int Error, int Warning, int Info)>();
        foreach (var a in alerts.All().Where(a => a.Unread))
        {
            var (critical, error, warning, info) = counts.GetValueOrDefault(a.Slot ?? 0);
            if (a.Severity == AlertSeverity.Critical) critical++;
            else if (a.Severity == AlertSeverity.Error) error++;
            else if (a.Severity == AlertSeverity.Warning) warning++;
            else info++;
            counts[a.Slot ?? 0] = (critical, error, warning, info);
        }
        return counts;
    }

    /// <summary>The worst open alert of a slot, or null with none: its dot in the menu.</summary>
    public AlertSeverity? Worst(int slot) =>
        alerts.All().Where(a => a.Problem && a.Slot == slot).Select(a => (AlertSeverity?)a.Severity).Max();

    /// <summary>Marks one read: it goes from the Unread list to the Read one.</summary>
    public void Acknowledge(long id) => alerts.Acknowledge(id);

    /// <summary>
    /// Marks read every notice the filters showed when the list was last drawn, on its first page or past it: one the
    /// search box or the severity list hides has not been seen, and nor has one that came after the drawing.
    /// </summary>
    public void AcknowledgeAll()
    {
        // Never drawn, or the filters changed since: what they show now.
        var seen = _drawn ?? [.. alerts.All().Where(Passes).Select(a => a.Id)];
        bool Seen(Alert a) => seen.Contains(a.Id);
        alerts.AcknowledgeAll(Slot, Seen);
    }

    /// <summary>Removes those that are read and over: those of the slot chosen, or all with none.</summary>
    public void ClearRead() => alerts.ClearRead(Slot);

    // Of the slot, 0 for the server; with none, of all.
    private static bool InSlot(Alert a, int? slot) => slot is null || (a.Slot ?? 0) == slot;

    /// <summary>
    /// To be read: not yet marked read, or read and colouring its mount again. Such a one is on the Unread list, and
    /// every other on the Read list.
    /// </summary>
    public static bool Open(Alert a) => a.Unread || a.ColoursAgain;

    // Of the slot, the severity and the words asked for: what narrows both lists alike.
    private bool Narrowed(Alert a) =>
        InSlot(a, Slot) && (Severity is null || a.Severity == Severity) && Matches(a);

    private bool Passes(Alert a) => Open(a) == (Tab == NoticeTab.Unread) && Narrowed(a);

    // Every word typed, and every phrase in quotes, is somewhere in the notice, whatever its case.
    private bool Matches(Alert a)
    {
        var terms = Terms(Search);
        if (terms.Count == 0) return true;
        var text = $"{a.Message} {a.Details} {a.Category} {Label(a.Slot)}";
        return terms.All(t => text.Contains(t, StringComparison.CurrentCultureIgnoreCase));
    }

    /// <summary>
    /// What to look for: each word, and each run of words in double quotes as one. A quote left open takes the rest
    /// of the text; empty quotes ask for nothing.
    /// </summary>
    public static IReadOnlyList<string> Terms(string search)
    {
        var terms = new List<string>();
        var word = new StringBuilder();
        var quoted = false;
        void End()
        {
            if (word.ToString().Trim() is { Length: > 0 } term) terms.Add(term);
            word.Clear();
        }
        foreach (var c in search)
        {
            if (c == '"')
            {
                End();
                quoted = !quoted;
            }
            else if (c == ' ' && !quoted) End();
            else word.Append(c);
        }
        End();
        return terms;
    }

    /// <summary>
    /// How many are held of each group that has a cap of its own, critical with errors and then warnings, read or not,
    /// of a mount, or of the server with 0.
    /// </summary>
    public (int Errors, int Warnings) Held(int slot)
    {
        var all = alerts.All().Where(a => (a.Slot ?? 0) == slot).ToList();
        return (all.Count(a => a.Severity >= AlertSeverity.Error), all.Count(a => a.Severity == AlertSeverity.Warning));
    }

    /// <summary>How long ago, as the name of its words and the number in them: just now, minutes, hours or days.</summary>
    public static (string Key, int N) Ago(TimeSpan age) => age < TimeSpan.FromMinutes(1) ? ("AlertAgoNow", 0)
        : age < TimeSpan.FromHours(1) ? ("AlertAgoMinutes", (int)age.TotalMinutes)
        : age < TimeSpan.FromDays(1) ? ("AlertAgoHours", (int)age.TotalHours)
        : ("AlertAgoDays", (int)age.TotalDays);

    /// <summary>
    /// The alerts of both lists, as the slot, the search and the severity list narrow them and in the order chosen, as
    /// comma separated values: a file for someone else is not cut in two by which list is showing.
    /// </summary>
    public string Csv()
    {
        var csv = new StringBuilder(
            "Id,Severity,Slot,Category,Message,Details,FirstUtc,LastUtc,Count,Acknowledged,Resolved,ResolvedUtc\r\n");
        static string Time(DateTime? t) => t?.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture) ?? "";
        foreach (var a in InOrder(alerts.All().Where(Narrowed)))
            csv.AppendJoin(',',
                    a.Id.ToString(CultureInfo.InvariantCulture), a.Severity.ToString(), Field(Label(a.Slot)),
                    Field(a.Category), Field(a.Message), Field(a.Details ?? ""), Time(a.FirstUtc), Time(a.LastUtc),
                    a.Count.ToString(CultureInfo.InvariantCulture), a.Acknowledged.ToString(), a.Resolved.ToString(),
                    Time(a.ResolvedUtc))
                .Append("\r\n");
        return csv.ToString();
    }

    /// <summary>
    /// The mount an address names, 0 for the server; null when it names none, or names nothing that is one: an
    /// address may be typed by hand.
    /// </summary>
    public static int? SlotNamed(string? text) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var slot)
        && slot <= Abstractions.Settings.SlotSettings.SlotCount
            ? slot
            : null;

    /// <summary>"GS Mount n", or "Server".</summary>
    public static string Label(int? slot) => slot is { } n ? SlotLabel.ChooserName(n) : "Server";

    // Quoted, and never taken by a spreadsheet for a formula.
    private static string Field(string text)
    {
        if (text.Length > 0 && text[0] is '=' or '+' or '-' or '@' or '\t' or '\r') text = "'" + text;
        return "\"" + text.Replace("\"", "\"\"") + "\"";
    }
}

/// <summary>A message in the corner.</summary>
/// <param name="Alert">What it says, as the alert stands now.</param>
/// <param name="Until">When it goes by itself, or null to stay until dismissed.</param>
public sealed record Toast(Alert Alert, DateTime? Until);

/// <summary>
/// The messages in the corner of one page: critical alerts stay until dismissed, errors go after 15 seconds, and
/// warnings show only if chosen. Three show at once. A repeat updates its message's count and makes no new one.
/// <para>
/// That of a change of version is unlike the others: it is raised before any page is open, and it says that the
/// settings are not those the user last had. While it is open it shows on every page, first, whatever is chosen, until
/// it is closed or marked read.
/// </para>
/// </summary>
public sealed class ToastsViewModel(IAlertService alerts, TimeProvider? time = null)
{
    /// <summary>The most shown at once.</summary>
    public const int Most = 3;

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    // How bad each alert was when last looked at: a new one, or one grown worse, is news. Those there when the page
    // opened are not, but for one that is always shown.
    private readonly Dictionary<long, AlertSeverity> _seen =
        alerts.All().Where(a => !Always(a)).ToDictionary(a => a.Id, a => a.Severity);
    private readonly List<Toast> _toasts = [];

    /// <summary>Show warnings too.</summary>
    public bool Warnings { get; set; }

    /// <summary>Which levels the page in view shows. A message of another level is kept for a page that does.</summary>
    public Func<AlertSeverity, bool> Shows { get; set; } = _ => true;

    /// <summary>The seconds a message of a level stays 0 for until it is closed.</summary>
    public Func<AlertSeverity, int> ClosesAfter { get; set; } = new ServerSettings().ClosesAfter;

    private static bool Always(Alert alert) => alert.Key == AlertCatalog.SettingsVersionChange && alert.Open;

    private IEnumerable<Toast> Here => _toasts.Where(t => Always(t.Alert) || Shows(t.Alert.Severity));

    /// <summary>The messages to show: that of a change of version, and then the newest first.</summary>
    public IReadOnlyList<Toast> Shown => [.. Here.Reverse().OrderByDescending(t => Always(t.Alert)).Take(Most)];

    /// <summary>How many more wait behind those shown.</summary>
    public int More => Math.Max(0, Here.Count() - Most);

    /// <summary>Takes up new alerts, and drops messages whose time or reason has passed.</summary>
    public void Refresh()
    {
        var now = _time.GetUtcNow().UtcDateTime;
        var all = alerts.All();
        for (var i = _toasts.Count - 1; i >= 0; i--)
        {
            var current = all.FirstOrDefault(a => a.Id == _toasts[i].Alert.Id);
            if (current is null || current.Acknowledged || _toasts[i].Until <= now) _toasts.RemoveAt(i);
            else _toasts[i] = _toasts[i] with { Alert = current };
        }
        foreach (var alert in all.OrderBy(a => a.Id))
        {
            var known = _seen.TryGetValue(alert.Id, out var before);
            _seen[alert.Id] = alert.Severity;
            if (known && alert.Severity <= before) continue;
            if (alert.Acknowledged || alert.Quiet || alert.Severity == AlertSeverity.Info
                || (alert.Severity == AlertSeverity.Warning && !Warnings && !Always(alert))) continue;
            // In place of any message of it already showing. That of a change of version stays, whatever is set.
            var seconds = Always(alert) ? 0 : ClosesAfter(alert.Severity);
            _toasts.RemoveAll(t => t.Alert.Id == alert.Id);
            _toasts.Add(new Toast(alert, seconds > 0 ? now.AddSeconds(seconds) : null));
        }
        foreach (var gone in _seen.Keys.Except(all.Select(a => a.Id)).ToList()) _seen.Remove(gone);
    }

    /// <summary>
    /// Takes one down. Who closes a message has read it, so its alert is marked read, unless the owner has chosen that
    /// closing only takes a message off the page. Left unread, that of a change of version shows again in the next
    /// window and at the next start: it is raised at every start until it is read.
    /// </summary>
    /// <param name="id">The alert's number.</param>
    /// <param name="read">Closing a notice on a page marks it read.</param>
    public void Dismiss(long id, bool read)
    {
        var showing = _toasts.RemoveAll(t => t.Alert.Id == id) > 0;
        if (showing && read) alerts.Acknowledge(id);
    }
}
