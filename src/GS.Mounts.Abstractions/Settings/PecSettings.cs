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

    /// <summary>Playback starts by itself when the mount connects, if a model is chosen.</summary>
    public bool PlayOnConnect { get; init; }

    /// <summary>
    /// These settings, counting from what the mount's step count counts from now. <see cref="Lineage"/> and
    /// <see cref="StepOffset"/> say how the mount stands, and are no one's choice: settings from a file, from another
    /// mount or from the defaults take the slot's own as they are, or a curve would be held in step at the wrong phase.
    /// </summary>
    /// <param name="standing">The slot's settings as they are saved now.</param>
    public PecSettings WithStepCountOf(PecSettings standing) =>
        this with { Lineage = standing.Lineage, StepOffset = standing.StepOffset };

    /// <summary>
    /// What Reset to defaults saves: how a curve is made and played goes back, while the curve chosen and what the step
    /// count counts from are kept.
    /// </summary>
    /// <param name="standing">The slot's settings as they are saved now.</param>
    public static PecSettings Defaults(PecSettings standing) =>
        new PecSettings { Model = standing.Model }.WithStepCountOf(standing);
}
