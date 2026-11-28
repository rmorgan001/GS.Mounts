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
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Runtime.InteropServices;
using GS.Mounts.Abstractions.Timing;
using Microsoft.Win32.SafeHandles;

namespace GS.Mounts.Infrastructure.Timing;

/// <summary>
/// Waits on a high-resolution waitable timer until shortly before the target, then spins (spec section 6).
/// Each wait has a timer to itself, taken from those not in use.
/// </summary>
public sealed partial class HighResolutionWaiter(IMountClock clock) : IHighResolutionWaiter, IDisposable
{
    private const uint CreateWaitableTimerHighResolution = 0x00000002;
    private const uint TimerAllAccess = 0x1F0003;

    private readonly ConcurrentBag<TimerHandle> _idle = [];
    private int _created;
    private volatile bool _disposed;

    /// <summary>How many timers have been made: as many as have ever waited at once.</summary>
    public int Timers => Volatile.Read(ref _created);

    /// <inheritdoc />
    public bool WaitUntil(long targetTimestamp, CancellationToken cancellationToken)
    {
        TimerHandle? timer = null;
        try
        {
            return Wait(targetTimestamp, ref timer, cancellationToken);
        }
        finally
        {
            if (timer is not null)
            {
                if (_disposed) timer.Dispose();
                else _idle.Add(timer);
            }
        }
    }

    private bool Wait(long targetTimestamp, ref TimerHandle? timer, CancellationToken cancellationToken)
    {
        var spin = clock.TimestampFrequency / 2000; // 0.5 ms
        while (true)
        {
            if (cancellationToken.IsCancellationRequested) return false;
            var remaining = targetTimestamp - clock.GetTimestamp();
            if (remaining <= spin) break;

            timer ??= Take();
            // Negative due times are relative, in 100 ns units.
            var due = -(long)((remaining - spin) * (TimeSpan.TicksPerSecond / (double)clock.TimestampFrequency));
            if (!SetWaitableTimer(timer.SafeWaitHandle, in due, 0, 0, 0, false)) throw new Win32Exception();
            if (cancellationToken.CanBeCanceled)
                WaitHandle.WaitAny([timer, cancellationToken.WaitHandle]);
            else
                timer.WaitOne();
        }

        while (clock.GetTimestamp() < targetTimestamp)
        {
            if (cancellationToken.IsCancellationRequested) return false;
            Thread.SpinWait(20);
        }
        return true;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _disposed = true;
        while (_idle.TryTake(out var timer)) timer.Dispose();
    }

    private TimerHandle Take()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_idle.TryTake(out var timer)) return timer;
        Interlocked.Increment(ref _created);
        return Create();
    }

    private static TimerHandle Create()
    {
        var handle = CreateWaitableTimerExW(0, 0, CreateWaitableTimerHighResolution, TimerAllAccess);
        if (handle.IsInvalid) throw new Win32Exception();
        return new TimerHandle(handle);
    }

    private sealed class TimerHandle : WaitHandle
    {
        public TimerHandle(SafeWaitHandle handle) => SafeWaitHandle = handle;
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial SafeWaitHandle CreateWaitableTimerExW(nint attributes, nint name, uint flags, uint access);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWaitableTimer(
        SafeWaitHandle timer, in long dueTime, int period, nint routine, nint argument,
        [MarshalAs(UnmanagedType.Bool)] bool resume);
}
