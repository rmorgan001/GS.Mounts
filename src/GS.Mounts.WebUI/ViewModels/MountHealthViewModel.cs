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
using GS.Mounts.Abstractions.Health;
using GS.Mounts.Abstractions.Ui;

namespace GS.Mounts.WebUI.ViewModels;

/// <summary>One stretch of the last hour, as fractions of it.</summary>
public sealed record HealthSegment(double Start, double Width, OverallHealth Overall);

/// <summary>One mount's health for its dialog, read at most once a second.</summary>
public sealed class MountHealthViewModel : ObservableObject
{
    private static readonly TimeSpan Every = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan Hour = TimeSpan.FromHours(1);

    private readonly ISlotDirectory _directory;
    private readonly int _slot;
    private readonly TimeProvider _time;
    private MountHealthDetail _detail;
    private DateTimeOffset _read;

    public MountHealthViewModel(ISlotDirectory directory, int slot, TimeProvider time)
    {
        (_directory, _slot, _time) = (directory, slot, time);
        _read = time.GetUtcNow();
        _detail = directory.Health(slot);
    }

    public MountHealth Current => _detail.Current;

    /// <summary>Every check, worst first.</summary>
    public IReadOnlyList<HealthCheckResult> Checks => Current.Checks;

    /// <summary>The check that gives the colour, or null with none: green, grey, or still recovering.</summary>
    public HealthCheckResult? Cause =>
        Checks.Count > 0 && Checks[0].Status == Current.Overall switch
        {
            OverallHealth.Amber => HealthStatus.Warning,
            OverallHealth.Red => HealthStatus.Error,
            _ => (HealthStatus?)null
        }
            ? Checks[0]
            : null;

    /// <summary>The time, for how long each check has been as it is.</summary>
    public DateTime UtcNow => _time.GetUtcNow().UtcDateTime;

    /// <summary>The colours of the last hour.</summary>
    public IReadOnlyList<HealthSegment> Timeline
    {
        get
        {
            var now = UtcNow;
            var from = now - Hour;
            var history = _detail.History;
            var segments = new List<HealthSegment>();
            for (var i = 0; i < history.Count; i++)
            {
                var start = history[i].Utc > from ? history[i].Utc : from;
                var end = i + 1 < history.Count ? history[i + 1].Utc : now;
                if (end > start) segments.Add(new((start - from) / Hour, (end - start) / Hour, history[i].Overall));
            }
            return segments;
        }
    }

    /// <summary>Reads again, unless it did within the last second.</summary>
    public void Refresh()
    {
        var now = _time.GetUtcNow();
        if (now - _read < Every) return;
        _read = now;
        _detail = _directory.Health(_slot);
    }
}
