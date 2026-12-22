/* Copyright(C) 2019-2026 Rob Morgan (robert.morgan.e@gmail.com). Licensed under the GNU GPL v3 or later. */
namespace GS.Mounts.PointingModel.Mathematics;

/// <summary>A measurement as the selection sees it.</summary>
/// <param name="HourAngle">Mechanical hour angle, radians.</param>
/// <param name="Declination">Mechanical declination, radians.</param>
/// <param name="Flipped">The telescope was through the pole.</param>
/// <param name="Utc">When it was taken.</param>
/// <param name="AltitudeDegrees">The target's altitude then.</param>
/// <param name="Pinned">The person chose to keep it.</param>
public sealed record SelectionCandidate(double HourAngle, double Declination, bool Flipped, DateTimeOffset Utc, double AltitudeDegrees, bool Pinned);

/// <summary>Whether a measurement may enter the fit.</summary>
public enum SelectionKind
{
    /// <summary>It may.</summary>
    Use,

    /// <summary>Within half a degree of the pole, where the hour angle means nothing.</summary>
    NearPole,

    /// <summary>Under the lowest altitude.</summary>
    BelowAltitude,

    /// <summary>A newer one was taken close by, soon after.</summary>
    Duplicate,
}

/// <summary>The limits of the selection.</summary>
public sealed class SelectionSettings
{
    /// <summary>Targets under this altitude are left out, degrees.</summary>
    public double LowestAltitudeDegrees { get; init; } = 15;

    /// <summary>The most measurements a fit takes.</summary>
    public int PointLimit { get; init; } = 100;
}

/// <summary>The exclusions that depend on where and when a sync was taken, not on how well it fits (spec sections 5.3, 7.3 and 9).</summary>
public static class MeasurementSelection
{
    private const double Deg = Math.PI / 180;
    private const double NearPoleDegrees = 0.5, DuplicateDegrees = 1;
    private static readonly TimeSpan DuplicateWindow = TimeSpan.FromMinutes(10);

    /// <summary>Judges each measurement, in the order taken.</summary>
    /// <param name="candidates">The measurements, oldest first.</param>
    /// <param name="maySupersede">For each, whether it may stand in for an older one: a suspect may not.</param>
    /// <param name="settings">The limits.</param>
    public static IReadOnlyList<SelectionKind> Judge(
        IReadOnlyList<SelectionCandidate> candidates, IReadOnlyList<bool> maySupersede, SelectionSettings settings)
    {
        var kinds = candidates.Select(c =>
            Math.Abs(Math.Cos(c.Declination)) < Math.Sin(NearPoleDegrees * Deg) ? SelectionKind.NearPole
            : c.AltitudeDegrees < settings.LowestAltitudeDegrees ? SelectionKind.BelowAltitude
            : SelectionKind.Use).ToArray();
        var usable = kinds.Select((k, i) => k == SelectionKind.Use && maySupersede[i]).ToArray();
        for (var i = 0; i < candidates.Count; i++)
        {
            if (kinds[i] != SelectionKind.Use || candidates[i].Pinned) continue;
            for (var j = i + 1; j < candidates.Count; j++)
            {
                if (!usable[j] || candidates[j].Utc - candidates[i].Utc > DuplicateWindow) continue;
                if (candidates[j].Flipped != candidates[i].Flipped || Separation(candidates[i], candidates[j]) > DuplicateDegrees * Deg) continue;
                kinds[i] = SelectionKind.Duplicate;
                break;
            }
        }

        return kinds;
    }

    /// <summary>
    /// The measurements to leave out so that no more than the limit are fitted: the oldest first, but never the most easterly or
    /// westerly on either pier side, the highest or lowest declination, or one the person chose to keep.
    /// </summary>
    /// <param name="candidates">The measurements, oldest first.</param>
    /// <param name="among">The indices of those the fit would otherwise take.</param>
    /// <param name="settings">The limits.</param>
    public static IReadOnlySet<int> OverLimit(IReadOnlyList<SelectionCandidate> candidates, IReadOnlyList<int> among, SelectionSettings settings)
    {
        var aged = new HashSet<int>();
        var over = among.Count - settings.PointLimit;
        if (over <= 0) return aged;
        var keep = new HashSet<int>();
        foreach (var side in among.GroupBy(i => candidates[i].Flipped))
        {
            keep.Add(side.MinBy(i => SkyHourAngle(candidates[i])));
            keep.Add(side.MaxBy(i => SkyHourAngle(candidates[i])));
        }

        keep.Add(among.MinBy(i => SkyDeclination(candidates[i])));
        keep.Add(among.MaxBy(i => SkyDeclination(candidates[i])));
        foreach (var i in among.OrderBy(i => candidates[i].Utc))
        {
            if (aged.Count == over) break;
            if (!keep.Contains(i) && !candidates[i].Pinned) aged.Add(i);
        }

        return aged;
    }

    /// <summary>What a low target's uncertainty is multiplied by, for the refraction and seeing near the horizon: 1 from 30° up.</summary>
    public static double SigmaFactor(double altitudeDegrees) => Math.Max(1, 0.5 / Math.Sin(Math.Clamp(altitudeDegrees, 1, 90) * Deg));

    private static double SkyHourAngle(SelectionCandidate c) => Math.IEEERemainder(c.HourAngle + (c.Flipped ? Math.PI : 0), 2 * Math.PI);

    private static double SkyDeclination(SelectionCandidate c) => c.Flipped ? Math.PI - c.Declination : c.Declination;

    private static double Separation(SelectionCandidate a, SelectionCandidate b)
    {
        var cos = Math.Sin(a.Declination) * Math.Sin(b.Declination)
                  + Math.Cos(a.Declination) * Math.Cos(b.Declination) * Math.Cos(a.HourAngle - b.HourAngle);
        return Math.Acos(Math.Clamp(cos, -1, 1));
    }
}
