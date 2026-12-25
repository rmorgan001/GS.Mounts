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
namespace GS.Mounts.Abstractions.Settings;

/// <summary>What made a mount's step count stop counting from what it counted from.</summary>
public enum PecLineageEnding
{
    /// <summary>Not said, as in an entry that could not be read whole: no reason is claimed.</summary>
    NotKnown,
    /// <summary>The mount connected without being parked, so its step count may have started afresh.</summary>
    NotParked,
    /// <summary>The step count jumped, with no write of it through the server.</summary>
    Jumped,
    /// <summary>A ReSync set the step count afresh.</summary>
    ReSync,
    /// <summary>An auto home set the step count from the home sensor.</summary>
    AutoHome
}

/// <summary>Something a slot's step count counted from and no longer does, with what ended it.</summary>
/// <param name="Lineage">What the count counted from: a <see cref="PecSettings.Lineage"/> of its time.</param>
/// <param name="Why">What ended it.</param>
public sealed record PecLineageEnd(string Lineage, PecLineageEnding Why)
{
    /// <summary>Short, for the list of settings at the head of a log.</summary>
    public override string ToString() => $"{Lineage} {Why}";
}

/// <summary>A slot's software periodic error correction.</summary>
public sealed record PecSettings
{
    /// <summary>The smallest and largest gain.</summary>
    public const double LeastGain = 0, MostGain = 1.2;

    /// <summary>The model played back, by name; empty for none.</summary>
    public string Model { get; init; } = "";

    /// <summary>How much of the curve is corrected: 1 is all of it.</summary>
    public double Gain { get; init; } = 1;

    /// <summary>Degrees of worm phase the curve is moved by, -180 to 180: positive plays it earlier.</summary>
    public double PhaseShiftDegrees { get; init; }

    /// <summary>
    /// Seconds of one worm turn, for a mount that does not say how many steps its worm has; 0 asks the mount.
    /// </summary>
    public double WormPeriodSeconds { get; init; }

    /// <summary>PHD2's right ascension error is taken the other way round.</summary>
    public bool ReversePhd { get; init; }

    /// <summary>Worm turns a capture gathers, 1 to 5.</summary>
    public int CaptureCycles { get; init; } = 3;

    /// <summary>Harmonics of the worm fitted, 1 to 10.</summary>
    public int Harmonics { get; init; } = 5;

    /// <summary>
    /// What the mount's step count now counts from: "sensor:" and the home sensor's place after an auto home, or a new
    /// name each time the mount connects without being parked. Kept by the server; a curve made against the same is in
    /// step with the worm.
    /// </summary>
    public string Lineage { get; init; } = "";

    /// <summary>
    /// How far syncs, and other rewritings of the step count, have moved the count of the right ascension motor without
    /// the worm moving. Taken off the count wherever the worm's phase is worked out. Kept by the server.
    /// </summary>
    public long StepOffset { get; init; }

    /// <summary>The most that <see cref="LineagesEnded"/> holds: the oldest are forgotten beyond it.</summary>
    public const int MostLineagesEnded = 64;

    /// <summary>
    /// What the step count has counted from and no longer does, each with what ended it, oldest first: how a curve made
    /// against one of them is told why it is out of step, at this connection and at any later one. Kept by the server.
    /// A file from before it was kept has none, and a version that does not know it leaves it as it is.
    /// </summary>
    public IReadOnlyList<PecLineageEnd> LineagesEnded { get; init; } = [];

    /// <summary>Playback starts by itself when the mount connects, if a model is chosen.</summary>
    public bool PlayOnConnect { get; init; }

    /// <summary>
    /// These settings with the step count counting from something else, and nothing yet moved by a sync. What it
    /// counted from until now is noted with what ended it, in place of an older note of the same; a count that comes
    /// to count from something again, as an auto home brings it back to the home sensor, has that no longer noted as
    /// ended. A count that counted from nothing, or goes on counting from the same, ends nothing.
    /// </summary>
    /// <param name="lineage">What the count counts from now.</param>
    /// <param name="why">What ended the count as it was.</param>
    public PecSettings CountingFrom(string lineage, PecLineageEnding why)
    {
        var ended = (LineagesEnded ?? []).Where(e => e is not null && e.Lineage != lineage);
        if (Lineage.Length != 0 && Lineage != lineage)
            ended = ended.Where(e => e.Lineage != Lineage).Append(new PecLineageEnd(Lineage, why));
        var kept = ended.ToList();
        if (kept.Count > MostLineagesEnded) kept.RemoveRange(0, kept.Count - MostLineagesEnded);
        return this with { Lineage = lineage, StepOffset = 0, LineagesEnded = kept };
    }

    /// <summary>
    /// What ended the step count that counted from this, the last time it did; null if nothing is kept of it, as when
    /// it ended before these were kept, or so long ago that it is forgotten.
    /// </summary>
    /// <param name="lineage">What a curve's step count counted from.</param>
    public PecLineageEnding? EndedBy(string lineage) =>
        (LineagesEnded ?? []).LastOrDefault(e => e is not null && e.Lineage == lineage) is
            { Why: not PecLineageEnding.NotKnown } ended
            ? ended.Why
            : null;

    /// <summary>
    /// These settings, counting from what the mount's step count counts from now. <see cref="Lineage"/>,
    /// <see cref="StepOffset"/> and <see cref="LineagesEnded"/> say how the mount stands and has stood, and are no
    /// one's choice: settings from a file, from another mount or from the defaults take the slot's own as they are, or
    /// a curve would be held in step at the wrong phase, or told of something that happened to another mount.
    /// </summary>
    /// <param name="standing">The slot's settings as they are saved now.</param>
    public PecSettings WithStepCountOf(PecSettings standing) => this with
    {
        Lineage = standing.Lineage, StepOffset = standing.StepOffset, LineagesEnded = standing.LineagesEnded
    };

    /// <summary>
    /// What Reset to defaults saves: how a curve is made and played goes back, while the curve chosen and what the step
    /// count counts from are kept.
    /// </summary>
    /// <param name="standing">The slot's settings as they are saved now.</param>
    public static PecSettings Defaults(PecSettings standing) =>
        new PecSettings { Model = standing.Model }.WithStepCountOf(standing);
}
