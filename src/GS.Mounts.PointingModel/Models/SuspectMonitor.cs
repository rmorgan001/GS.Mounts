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
namespace GS.Mounts.PointingModel.Models;

/// <summary>The thresholds of the Suspect flag (spec section 6.5). Like every threshold they are settings.</summary>
public sealed class SuspectSettings
{
    /// <summary>This many prediction misses in a row set the flag.</summary>
    public int MissesInARow { get; init; } = 2;

    /// <summary>The post-fit RMS must have more than this multiple of the reference RMS to set the flag.</summary>
    public double RmsFactor { get; init; } = 2;

    /// <summary>And be up by more than this many arcseconds, so that a tight model's small wobble does not count.</summary>
    public double RmsIncreaseArcsec { get; init; } = 30;

    /// <summary>The residual test needs at least this many degrees of freedom.</summary>
    public int MinDegreesOfFreedom { get; init; } = 8;

    /// <summary>This many agreeing predictions in a row, with the reference valid and the RMS back, clear the flag.</summary>
    public int ClearingPredictions { get; init; } = 2;
}

/// <summary>Why the model is Suspect.</summary>
public enum SuspectReason
{
    /// <summary>It is not.</summary>
    None,

    /// <summary>Two predictions in a row missed by more than the miss limit: the mount may have moved, or the telescope changed.</summary>
    Predictions,

    /// <summary>The post-fit RMS more than doubled.</summary>
    Residual,

    /// <summary>The reference is no longer known to be continuous.</summary>
    Integrity,

    /// <summary>The syncs fit far better as the other kind of coordinates (J2000 or today's) than as the mount is set to.</summary>
    Coordinates,
}

/// <summary>
/// The Suspect flag of one frame (spec section 6.5): set by consecutive prediction misses, a residual that has more than doubled, or an
/// unconfirmed reference; cleared once the reference is valid, the next predictions agree and the residual is back. Predictions continue
/// while it is set, because they are how it clears. Not thread safe: the service's worker is its only caller.
/// </summary>
public sealed class SuspectMonitor(SuspectSettings? settings = null)
{
    private readonly SuspectSettings _settings = settings ?? new SuspectSettings();
    private double? _latchedRms;
    private double? _rms;
    private int _misses;
    private int _agreeing;
    private bool _valid = true;

    /// <summary>Whether the flag is set.</summary>
    public bool IsSuspect => Reason != SuspectReason.None;

    /// <summary>Why it is set.</summary>
    public SuspectReason Reason { get; private set; }

    /// <summary>The post-fit RMS the last time the model was not Suspect, which the residual test compares with.</summary>
    public double? LatchedRmsArcsec => _latchedRms;

    /// <summary>One prediction of a new sync, judged against the miss limit.</summary>
    /// <param name="missed">The error was over the limit on either axis.</param>
    public void Prediction(bool missed)
    {
        if (missed)
        {
            _misses++;
            _agreeing = 0;
        }
        else
        {
            _misses = 0;
            if (IsSuspect) _agreeing++;
        }

        if (!IsSuspect && _misses >= _settings.MissesInARow) Reason = SuspectReason.Predictions;
    }

    /// <summary>A refit of the included measurements.</summary>
    /// <param name="rmsArcsec">The post-fit RMS.</param>
    /// <param name="degreesOfFreedom">The fit's degrees of freedom.</param>
    public void Fit(double rmsArcsec, int degreesOfFreedom)
    {
        _rms = rmsArcsec;
        if (!IsSuspect)
        {
            if (_latchedRms is { } l && degreesOfFreedom >= _settings.MinDegreesOfFreedom
                && rmsArcsec > _settings.RmsFactor * l && rmsArcsec - l > _settings.RmsIncreaseArcsec)
                Reason = SuspectReason.Residual;
            else
                _latchedRms = rmsArcsec;
        }

        TryClear();
    }

    /// <summary>Whether the reference is known to be continuous, reported whenever the model publishes.</summary>
    public void Integrity(bool valid)
    {
        _valid = valid;
        if (!valid && !IsSuspect) Reason = SuspectReason.Integrity;
        TryClear();
    }

    /// <summary>An uncertain reference was confirmed by two agreeing syncs (spec section 3.3): those are the predictions that clear the flag.</summary>
    public void Resolved() => _agreeing = Math.Max(_agreeing, _settings.ClearingPredictions);

    private void TryClear()
    {
        if (!IsSuspect || !_valid || _agreeing < _settings.ClearingPredictions) return;
        if (_latchedRms is { } l && _rms is { } r && r > _settings.RmsFactor * l) return;
        Reason = SuspectReason.None;
        _misses = 0;
        _agreeing = 0;
        if (_rms is { } now) _latchedRms = now;
    }
}
