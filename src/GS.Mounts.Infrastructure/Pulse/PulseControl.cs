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
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Pointing;

namespace GS.Mounts.Infrastructure.Pulse;

/// <summary>The two pulse workers of a slot, as the pointing layer sees them.</summary>
public sealed class PulseControl : IPulseControl, IDisposable
{
    private static readonly TimeSpan EndTimeout = TimeSpan.FromSeconds(10);

    private readonly PulseWorker _rightAscension;
    private readonly PulseWorker _declination;

    /// <summary>Takes ownership of the workers.</summary>
    public PulseControl(PulseWorker rightAscension, PulseWorker declination)
    {
        _rightAscension = rightAscension;
        _declination = declination;
        _rightAscension.Faulted += Forward;
        _declination.Faulted += Forward;
    }

    /// <summary>
    /// A pulse could not be ended and its axis was stopped. Raised on a pool thread: the pointing layer may be
    /// waiting for the pulse thread when the fault happens.
    /// </summary>
    public event EventHandler<string>? Faulted;

    /// <inheritdoc />
    public bool IsPulsing(Axis axis) => Worker(axis).IsPulsing;

    /// <inheritdoc />
    public void Pulse(
        Axis axis, double guideRateDegreesPerSecond, int milliseconds, int backlashMilliseconds = 0,
        long receivedTicks = 0, long lockedTicks = 0) =>
        Worker(axis).Pulse(guideRateDegreesPerSecond, milliseconds, backlashMilliseconds, receivedTicks, lockedTicks);

    /// <inheritdoc />
    public void Cancel()
    {
        _rightAscension.Cancel(PulseEnd.StopAxis);
        _declination.Cancel(PulseEnd.StopAxis);
        if (!_rightAscension.Idle.Wait(EndTimeout) || !_declination.Idle.Wait(EndTimeout))
            throw new TimeoutException("A guide pulse did not end");
    }

    /// <summary>Stops any pulse and the pulse threads.</summary>
    public void Dispose()
    {
        _rightAscension.Dispose();
        _declination.Dispose();
    }

    private PulseWorker Worker(Axis axis) => axis == Axis.Axis1 ? _rightAscension : _declination;

    private void Forward(object? sender, string message) =>
        ThreadPool.QueueUserWorkItem(_ => Faulted?.Invoke(this, message));
}
