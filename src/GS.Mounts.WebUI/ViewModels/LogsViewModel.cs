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
using System.Text.Json;

namespace GS.Mounts.WebUI.ViewModels;

/// <summary>The live monitor or one log file, filtered, in the order written: the newest last.</summary>
public sealed class LogsViewModel(ILogSource source) : ObservableObject
{
    /// <summary>The most entries shown at once.</summary>
    public const int Shown = 500;

    /// <summary>The slots to show, 0 for the server; none ticked shows all.</summary>
    public HashSet<int> Slots { get; } = [];

    /// <summary>The devices to show; none ticked shows all.</summary>
    public HashSet<MonitorDevice> Devices { get; } = [];

    /// <summary>The categories to show; none ticked shows all.</summary>
    public HashSet<MonitorCategory> Categories { get; } = [];

    /// <summary>The types to show; none ticked shows all.</summary>
    public HashSet<MonitorType> Types { get; } = [];

    private sealed record Choices(int[]? Slots, string[]? Devices, string[]? Categories, string[]? Types);

    /// <summary>The slots, devices, categories and types ticked, as text to keep and give back to <see cref="Restore"/>.</summary>
    public string Remember() => JsonSerializer.Serialize(new Choices(
        [.. Slots.Order()], [.. Devices.Order().Select(d => d.ToString())],
        [.. Categories.Order().Select(c => c.ToString())], [.. Types.Order().Select(t => t.ToString())]));

    /// <summary>Ticks again what <see cref="Remember"/> gave. Whatever is not understood is left unticked.</summary>
    public void Restore(string? remembered)
    {
        if (string.IsNullOrWhiteSpace(remembered)) return;
        Choices? choices;
        try
        {
            choices = JsonSerializer.Deserialize<Choices>(remembered);
        }
        catch (JsonException)
        {
            return;
        }
        if (choices is null) return;
        Slots.Clear();
        Devices.Clear();
        Categories.Clear();
        Types.Clear();
        foreach (var slot in choices.Slots ?? []) Slots.Add(slot);
        foreach (var name in choices.Devices ?? [])
            if (Enum.TryParse<MonitorDevice>(name, out var device) && MonitorSettingsViewModel.Devices.Contains(device))
                Devices.Add(device);
        foreach (var name in choices.Categories ?? [])
            if (Enum.TryParse<MonitorCategory>(name, out var category)) Categories.Add(category);
        foreach (var name in choices.Types ?? [])
            if (Enum.TryParse<MonitorType>(name, out var type)) Types.Add(type);
    }

    /// <summary>Only the entries around this time, five minutes either side, or null for all.</summary>
    public DateTime? Around { get; set; }

    /// <summary>How far either side of <see cref="Around"/> is shown.</summary>
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Looks at a time: the live monitor if it holds entries from then, else the newest session log that does. With
    /// <paramref name="session"/>, a session log that holds it comes first, and the live monitor only if none does.
    /// With <paramref name="slot"/> (0 for the server), a log holds it only if it has an entry of that slot.
    /// </summary>
    public void LookAt(DateTime utc, bool session = false, int? slot = null)
    {
        Around = utc;
        File = "";
        bool Holds(IEnumerable<MonitorEntry> entries) =>
            entries.Any(e => (slot is null || e.Slot == slot) && (e.Utc - utc).Duration() <= Window);
        try
        {
            if (session)
                File = source.Files().Where(f => f.StartsWith("GSSessionLog", StringComparison.Ordinal))
                    .FirstOrDefault(f => Holds(source.Read(f))) ?? "";
            if (File.Length == 0 && !Holds(source.Live()))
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
    public void Follow(string? at, bool session = false, int? slot = null)
    {
        if (DateTime.TryParse(at, CultureInfo.InvariantCulture,
                DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var utc))
        {
            LookAt(utc, session, slot);
            return;
        }
        Around = null;
        File = "";
        Refresh();
    }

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
        && (Slots.Count == 0 || Slots.Contains(e.Slot))
        && (Devices.Count == 0 || Devices.Contains(e.Device))
        && (Categories.Count == 0 || Categories.Contains(e.Category))
        && (Types.Count == 0 || Types.Contains(e.Type));
}
