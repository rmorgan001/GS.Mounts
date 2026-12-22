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
using GS.Mounts.Core.Actuators;
using GS.Mounts.Core.Domain;

namespace GS.Mounts.Core.Pointing;

/// <summary>
/// The one place the pointing code writes an axis's position counter, so that the pointing model hears of every write
/// (spec section 3.1). A handler runs on the writing thread, which may hold a lock: it must only copy and queue.
/// </summary>
/// <param name="mount">Axis motion.</param>
public sealed class CounterWriter(IAxisActuator mount)
{
    /// <summary>A counter was written. Raised only when the reading before it was given.</summary>
    public Action<CounterWrite>? Written { get; set; }

    /// <summary>A write threw: the controller may or may not have been written.</summary>
    public Action<Axis>? Failed { get; set; }

    /// <summary>Whether anything listens for the counts before a write, which cost a read where the writer doesn't hold one already.</summary>
    public bool Watched => Written is not null;

    /// <summary>The counter for an angle.</summary>
    public long Steps(Axis axis, double degrees) => (long)Math.Round(degrees / 360 * mount.StepsPerRevolution(axis));

    /// <summary>Writes an axis's counter to an angle. <paramref name="beforeDegrees"/> is the angle it read just before, if known.</summary>
    public void Write(Axis axis, double degrees, double? beforeDegrees)
    {
        var steps = Steps(axis, degrees);
        try
        {
            mount.SetAxisPosition(axis, steps);
        }
        catch
        {
            Failed?.Invoke(axis);
            throw;
        }

        if (beforeDegrees is { } before) Written?.Invoke(new CounterWrite(axis, Steps(axis, before), steps));
    }
}
