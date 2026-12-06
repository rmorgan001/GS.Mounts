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
using CommunityToolkit.Mvvm.ComponentModel;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Ui;

using System.Globalization;

namespace GS.Mounts.WebUI.ViewModels;

/// <summary>The live monitor or one log file, filtered, in the order written: the newest last.</summary>
public sealed class LogsViewModel(ILogSource source) : ObservableObject
{
    // What the link logs of its exchanges, whatever their level.
    private static readonly HashSet<string> Exchanges =
        ["SendRequest", "ReceiveResponse", "LateReply", "Drained", "LaneSlow", "LaneRecovered", "ReopenFailed"];

    /// <summary>The most entries shown at once.</summary>
    public const int Shown = 500;

    /// <summary>The slot to show, 0 for the server, or null for all.</summary>
    public int? Slot { get; set; }

    public MonitorCategory? Category { get; set; }

    public MonitorType? Level { get; set; }

    /// <summary>Only the entries around this time, five minutes either side, or null for all.</summary>
    public DateTime? Around { get; set; }

    /// <summary>How far either side of <see cref="Around"/> is shown.</summary>
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Looks at a time: the live monitor if it holds entries from then, else the newest session log that does.
    /// </summary>
    public void LookAt(DateTime utc)
    {
        Around = utc;
        File = "";
        bool Holds(IEnumerable<MonitorEntry> entries) => entries.Any(e => (e.Utc - utc).Duration() <= Window);
        try
        {
            if (!Holds(source.Live()))
                File = source.Files().OrderBy(f => !f.StartsWith("GSSessionLog", StringComparison.Ordinal))
                    .FirstOrDefault(f => Holds(source.Read(f))) ?? "";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The refresh that follows says what cannot be read.
        }
        Refresh();
    }

    /// <summary>
    /// Looks at the time a link gives, as <see cref="LookAt"/>; without one, goes back to all of the live monitor.
    /// </summary>
    public void Follow(string? at)
    {
        if (DateTime.TryParse(at, CultureInfo.InvariantCulture,
                DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var utc))
        {
            LookAt(utc);
            return;
        }
        Around = null;
        File = "";
        Refresh();
    }

    /// <summary>Only what went to and from the mounts.</summary>
    public bool TrafficOnly { get; set; }

    /// <summary>A log file's name, or empty for the live monitor.</summary>
    public string File { get; set; } = "";

    public IReadOnlyList<string> Files { get; private set; } = [];

    public bool MonitorRunning { get; private set; }

    /// <summary>How many entries pass the filters, shown or not.</summary>
    public int Matching { get; private set; }

    /// <summary>The refusal has been read.</summary>
    public void ClearError() => ErrorMessage = null;

    public string? ErrorMessage { get; private set; }

    /// <summary>Told of each refusal or failure as it happens.</summary>
    public Action<string>? Failed { get; init; }

    // A log that keeps failing is one failure.
    private string? _reported;

    public IReadOnlyList<MonitorEntry> Entries { get; private set; } = [];

    public void Refresh()
    {
        MonitorRunning = source.MonitorRunning;
        ErrorMessage = null;
        try
        {
            Files = source.Files();
            var all = File.Length == 0 ? source.Live() : source.Read(File);
            var matching = all.Where(Passes).ToList();
            Matching = matching.Count;
            Entries = [.. matching.TakeLast(Shown)];
            _reported = null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            (Matching, Entries, ErrorMessage) = (0, [], e.Message);
            if (e.Message != _reported) PageFailures.Report(Failed, _reported = e.Message);
        }
    }

    private bool Passes(MonitorEntry e) =>
        (Around is not { } at || (e.Utc - at).Duration() <= Window)
        && (Slot is null || e.Slot == Slot)
        && (Category is null || e.Category == Category)
        && (Level is null || e.Type == Level)
        && (!TrafficOnly || (e is { Device: MonitorDevice.Telescope, Category: MonitorCategory.Mount }
                             && (e.Type == MonitorType.Data || Exchanges.Contains(e.Method))));
}
