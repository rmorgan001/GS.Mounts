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
using System.ComponentModel;
using System.Runtime.InteropServices;
using GS.Mounts.Abstractions.Timing;
using Microsoft.Win32.SafeHandles;

namespace GS.Mounts.Infrastructure.Timing;

/// <summary>
/// Waits on a high-resolution waitable timer until shortly before the target, then spins (spec section 6).
/// Each waiting thread uses its own timer.
/// </summary>
public sealed partial class HighResolutionWaiter(IMountClock clock) : IHighResolutionWaiter, IDisposable
{
    private const uint CreateWaitableTimerHighResolution = 0x00000002;
    private const uint TimerAllAccess = 0x1F0003;

    private readonly ThreadLocal<TimerHandle> _timers = new(Create, trackAllValues: true);

    /// <inheritdoc />
    public bool WaitUntil(long targetTimestamp, CancellationToken cancellationToken)
    {
        var spin = clock.TimestampFrequency / 2000; // 0.5 ms
        while (true)
        {
            if (cancellationToken.IsCancellationRequested) return false;
            var remaining = targetTimestamp - clock.GetTimestamp();
            if (remaining <= spin) break;

            var timer = _timers.Value!;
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
        foreach (var timer in _timers.Values) timer.Dispose();
        _timers.Dispose();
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
