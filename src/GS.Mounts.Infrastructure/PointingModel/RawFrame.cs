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
using GS.Mounts.Core.Pointing;

namespace GS.Mounts.Infrastructure.PointingModel;

/// <summary>
/// The raw frame of one mount (pointing model spec section 3.1): a fixed mechanical reference that survives the position counters
/// being rewritten by syncs, so that measurements from different syncs can be fitted together. Counts are unwrapped across the
/// counter's modulus; every counter write is added to an offset and taken out of the raw count. Not thread-safe: the service's
/// worker is the only thread that touches it.
/// </summary>
public sealed class RawFrame
{
    private readonly long[] _raw;
    private readonly long[] _offset;
    private readonly long[] _last;
    private readonly long[] _reference;
    private readonly long[] _steps;
    private readonly long[] _modulus;

    // The counts just before each axis's most recent write: the sync's own "stopped" reading.
    private readonly long[] _beforeWrite = [0, 0];
    private readonly bool[] _written = [false, false];

    private RawFrame(FrameState state)
    {
        FrameId = state.FrameId;
        StartReason = state.StartReason;
        StartedUtc = state.StartedUtc;
        Integrity = state.Integrity;
        Previous = state.Previous;
        _raw = [.. state.Raw];
        _offset = [.. state.Offset];
        _last = [.. state.LastCount];
        _reference = [.. state.Reference];
        _steps = [.. state.StepsPerRevolution];
        _modulus = [.. state.Modulus];
    }

    /// <summary>The frame's id.</summary>
    public Guid FrameId { get; }

    /// <summary>Why it began.</summary>
    public string StartReason { get; }

    /// <summary>When it began.</summary>
    public DateTimeOffset StartedUtc { get; }

    /// <summary>Whether the reference is known to be continuous.</summary>
    public FrameIntegrity Integrity { get; private set; }

    /// <summary>The frame this one can be undone into, or null.</summary>
    public FrameState? Previous { get; set; }

    /// <summary>The controller count last seen on an axis (0 or 1).</summary>
    public long LastCount(int axis) => _last[axis];

    /// <summary>The raw count of an axis (0 or 1): the count with every counter write taken out.</summary>
    public long RawCount(int axis) => _raw[axis];

    /// <summary>The total change counter writes have made to an axis's counts.</summary>
    public long Offset(int axis) => _offset[axis];

    /// <summary>The raw angle of an axis in degrees, from the frame's reference count, not wrapped.</summary>
    public double RawDegrees(int axis) => (_raw[axis] - _reference[axis]) * 360.0 / _steps[axis];

    /// <summary>Starts a frame at the counts now read.</summary>
    /// <param name="counts">The controller counts, axis 1 then axis 2.</param>
    /// <param name="stepsPerRevolution">Steps per revolution, axis 1 then axis 2.</param>
    /// <param name="modulus">The counter modulus of each axis, or the steps per revolution when angles are all that is read.</param>
    /// <param name="reason">Why a frame begins.</param>
    /// <param name="utc">When.</param>
    /// <param name="integrity">Its state at the start.</param>
    public static RawFrame Start(
        IReadOnlyList<long> counts, IReadOnlyList<long> stepsPerRevolution, IReadOnlyList<long> modulus, string reason,
        DateTimeOffset utc, FrameIntegrity integrity = FrameIntegrity.Valid) =>
        new(new FrameState
        {
            FrameId = Guid.NewGuid(),
            StartReason = reason,
            StartedUtc = utc,
            Integrity = integrity,
            Raw = [counts[0], counts[1]],
            LastCount = [counts[0], counts[1]],
            StepsPerRevolution = [stepsPerRevolution[0], stepsPerRevolution[1]],
            Modulus = [modulus[0], modulus[1]],
        });

    /// <summary>Restores a saved frame.</summary>
    public static RawFrame From(FrameState state) => new(state);

    /// <summary>The state to save.</summary>
    public FrameState Snapshot(bool cleanExit = false) => new()
    {
        FrameId = FrameId,
        StartReason = StartReason,
        StartedUtc = StartedUtc,
        Integrity = Integrity,
        Previous = Previous,
        Raw = [.. _raw],
        Offset = [.. _offset],
        LastCount = [.. _last],
        Reference = [.. _reference],
        StepsPerRevolution = [.. _steps],
        Modulus = [.. _modulus],
        CleanExit = cleanExit,
    };

    /// <summary>Takes a read of the controller: whatever it moved since the last read is added to the raw count, across a rollover.</summary>
    public void Observe(int axis, long count)
    {
        _raw[axis] += Wrap(count - _last[axis], _modulus[axis]);
        _last[axis] = count;
    }

    /// <summary>Takes the controller count as it is without adding any motion: the controller lost power and its counters were reset.</summary>
    public void Rebase(int axis, long count) => _last[axis] = count;

    /// <summary>
    /// Takes a counter write (spec 3.1): the motion up to the write is added, then the change the write made goes to the offset,
    /// so that the raw count does not move.
    /// </summary>
    public void Write(CounterWrite write)
    {
        var axis = (int)write.Axis;
        Observe(axis, write.StepsBefore);
        _offset[axis] += Wrap(write.StepsAfter - write.StepsBefore, _modulus[axis]);
        _last[axis] = write.StepsAfter;
        _beforeWrite[axis] = write.StepsBefore;
        _written[axis] = true;
    }

    /// <summary>
    /// The raw counts at a sync, given the controller counts it read as it arrived. Valid only straight after the sync's own two
    /// writes: the raw count at the arrival is the raw count at the write plus whatever the axes moved between the two reads.
    /// </summary>
    /// <returns>False when the sync's writes were not both seen, which the frame can't recover from.</returns>
    /// <summary>
    /// A write that says where a mount just switched on already is: the raw coordinates take it, as there was nothing true in
    /// the counters to keep them by.
    /// </summary>
    public void Declare(CounterWrite write)
    {
        var axis = (int)write.Axis;
        Observe(axis, write.StepsBefore);
        _raw[axis] += Wrap(write.StepsAfter - write.StepsBefore, _modulus[axis]);
        _last[axis] = write.StepsAfter;
    }

    public bool TryRawAtSync(IReadOnlyList<long> arrival, out long[] raw)
    {
        raw = [0, 0];
        if (!_written[0] || !_written[1]) return false;
        for (var axis = 0; axis < 2; axis++)
            raw[axis] = _raw[axis] + Wrap(arrival[axis] - _beforeWrite[axis], _modulus[axis]);
        _written[0] = _written[1] = false;
        return true;
    }

    /// <summary>Whether a write of an axis (0 or 1) is waiting for its sync.</summary>
    internal bool IsWritten(int axis) => _written[axis];

    /// <summary>Forgets that writes are waiting for a sync: ones that no capture followed (a ReSync, a failed sync).</summary>
    public void ClearWrites() => _written[0] = _written[1] = false;

    /// <summary>The reference may have changed.</summary>
    public void MarkUncertain()
    {
        if (Integrity == FrameIntegrity.Valid) Integrity = FrameIntegrity.Uncertain;
    }

    /// <summary>Provisional measurements agreed with the model: the reference is continuous.</summary>
    public void MarkValid()
    {
        if (Integrity == FrameIntegrity.Uncertain) Integrity = FrameIntegrity.Valid;
    }

    /// <summary>The reference is lost.</summary>
    public void MarkInvalid() => Integrity = FrameIntegrity.Invalid;

    /// <summary>Maps a count difference into (−modulus/2, modulus/2].</summary>
    public static long Wrap(long difference, long modulus)
    {
        var r = ((difference % modulus) + modulus) % modulus;
        return r > modulus / 2 ? r - modulus : r;
    }
}
