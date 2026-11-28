// Copyright(C) 2019-2026 Rob Morgan (robert.morgan.e@gmail.com). Licensed under the GNU GPL v3 or later.
using GS.Mounts.Abstractions.Monitoring;

namespace GS.Mounts.WebUI.ViewModels;

/// <summary>The scale of the guide pulse chart: how far each pulse's length was from what was asked.</summary>
public static class PulseScale
{
    /// <summary>The height of a bar at the scale's limit, either side of the middle.</summary>
    public const double FullHeight = 48;

    /// <summary>
    /// The error in milliseconds a full bar stands for, at least 2. A rejected pulse did not run, so its error is
    /// its whole length and would flatten all the others.
    /// </summary>
    public static double Of(IEnumerable<PulseEntry> pulses) =>
        pulses.Where(p => !p.Rejected).Select(Error).Append(2).Max();

    /// <summary>The height of a pulse's bar, no more than <see cref="FullHeight"/>.</summary>
    public static double Height(PulseEntry pulse, double scale) => Math.Min(Error(pulse) / scale, 1) * FullHeight;

    private static double Error(PulseEntry pulse) =>
        Math.Abs(pulse.ActualMilliseconds - pulse.RequestedMilliseconds);
}
