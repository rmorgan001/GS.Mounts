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
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Abstractions.Settings;

namespace GS.Mounts.LocalServer.Sessions;

/// <summary>
/// The exposure sequences of a mount's two snap ports, as GSServer's Snap tab runs them: on for the timer, off,
/// wait, dither if due, and again. They run here, so closing the page does not stop them; disconnecting does.
/// A port is switched off however its sequence ends.
/// </summary>
/// <param name="setPort">Switches a port, returning once the mount has answered.</param>
/// <param name="dither">Dithers and waits to settle.</param>
/// <param name="time">Times the exposures and delays.</param>
/// <param name="log">Takes the sequence's news.</param>
public sealed class SnapSequencer(
    Action<int, bool> setPort, Func<SnapSettings, CancellationToken, Task> dither, TimeProvider time,
    Action<MonitorType, string> log) : IDisposable
{
    private static readonly TimeSpan EndTimeout = TimeSpan.FromSeconds(10);

    private sealed class Sequence
    {
        public readonly CancellationTokenSource Stop = new();
        public Task Done = Task.CompletedTask;
        // Completed when a pause ends.
        public TaskCompletionSource? Resume;
    }

    private readonly Lock _gate = new();
    private readonly Sequence?[] _running = new Sequence?[2];
    private readonly SnapPortStatus[] _status = [new(), new()];
    private bool _disposed;

    /// <summary>Both ports now.</summary>
    public SnapState Read()
    {
        lock (_gate) return new SnapState(_status[0], _status[1]);
    }

    /// <summary>
    /// Starts a port's sequence with these settings. A mount that does not take the port refuses, and the refusal is
    /// thrown.
    /// </summary>
    public void Start(int port, SnapSettings settings)
    {
        var index = Index(port);
        Sequence sequence;
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_running[index] is not null)
                throw new InvalidOperationException($"Snap port {port} is already running");
            sequence = _running[index] = new Sequence();
        }
        try
        {
            // As GSServer: switching it off shows that the mount has the port. Not under the lock, which the pages
            // take to read the ports and which must not wait for the mount.
            setPort(port, false);
        }
        catch
        {
            lock (_gate) _running[index] = null;
            throw;
        }
        lock (_gate)
        {
            var wanted = settings.Port(port);
            _status[index] = new SnapPortStatus(SnapPhase.Exposing, Loops: wanted.Loops);
            log(MonitorType.Information,
                $"Snap {port} started|{wanted.TimerSeconds} s|{wanted.Loops}|{wanted.DelaySeconds} s|{wanted.Dither}");
            sequence.Done = Task.Run(() => Run(port, sequence, settings), CancellationToken.None);
        }
    }

    /// <summary>Pauses before the next exposure, or goes on. Nothing happens to a port that is not running.</summary>
    public void Pause(int port)
    {
        var index = Index(port);
        TaskCompletionSource? resumed = null;
        lock (_gate)
        {
            if (_running[index] is not { } sequence) return;
            if (sequence.Resume is { } held)
            {
                resumed = held;
                sequence.Resume = null;
                _status[index] = _status[index] with { PauseWanted = false };
            }
            else
            {
                sequence.Resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                _status[index] = _status[index] with { PauseWanted = true };
            }
        }
        resumed?.TrySetResult();
    }

    /// <summary>Ends a port's sequence and returns once the port is off.</summary>
    public void Stop(int port)
    {
        Sequence? sequence;
        lock (_gate) sequence = _running[Index(port)];
        if (sequence is null) return;
        sequence.Stop.Cancel();
        if (!sequence.Done.Wait(EndTimeout))
            log(MonitorType.Error, $"Snap {port} did not stop in time");
    }

    /// <summary>Ends both sequences.</summary>
    public void StopAll()
    {
        Stop(1);
        Stop(2);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        lock (_gate) _disposed = true;
        StopAll();
    }

    private async Task Run(int port, Sequence sequence, SnapSettings settings)
    {
        var index = port - 1;
        var wanted = settings.Port(port);
        var token = sequence.Stop.Token;
        string? error = null;
        var on = false;
        try
        {
            for (var shot = 1; shot <= wanted.Loops; shot++)
            {
                await WaitWhilePaused(index, sequence, token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                Change(index, s => s with { Phase = SnapPhase.Exposing });
                // Set first: a switch that failed may still have reached the mount.
                on = true;
                setPort(port, true);
                await Delay(wanted.TimerSeconds, token).ConfigureAwait(false);
                setPort(port, false);
                on = false;
                Change(index, s => s with { Phase = SnapPhase.Waiting, Taken = shot });
                await Delay(wanted.DelaySeconds, token).ConfigureAwait(false);
                if (!wanted.Dither || shot % wanted.DitherEvery != 0) continue;
                Change(index, s => s with { Phase = SnapPhase.Dithering });
                try
                {
                    await dither(settings, token).ConfigureAwait(false);
                    Change(index, s => s with { Error = null });
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    // As GSServer: a dither that fails is reported and the sequence goes on.
                    log(MonitorType.Warning, $"Snap {port} dither: {e.Message}");
                    Change(index, s => s with { Error = e.Message });
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Stopped.
        }
        catch (Exception e)
        {
            error = e.Message;
            log(MonitorType.Warning, $"Snap {port}: {e.Message}");
        }
        finally
        {
            if (on)
            {
                try
                {
                    setPort(port, false);
                }
                catch (Exception e)
                {
                    error = $"The port may still be on: {e.Message}";
                    log(MonitorType.Error, $"Snap {port}: {error}");
                }
            }
            log(MonitorType.Information, $"Snap {port} ended");
            lock (_gate)
            {
                _running[index] = null;
                _status[index] = _status[index] with
                {
                    Phase = SnapPhase.Idle, PauseWanted = false, Error = error ?? _status[index].Error
                };
            }
        }
    }

    private async Task WaitWhilePaused(int index, Sequence sequence, CancellationToken token)
    {
        Task resumed;
        lock (_gate)
        {
            if (sequence.Resume is not { } held) return;
            resumed = held.Task;
            _status[index] = _status[index] with { Phase = SnapPhase.Paused };
        }
        await resumed.WaitAsync(token).ConfigureAwait(false);
    }

    private Task Delay(double seconds, CancellationToken token) =>
        Task.Delay(TimeSpan.FromSeconds(seconds), time, token);

    private void Change(int index, Func<SnapPortStatus, SnapPortStatus> change)
    {
        lock (_gate) _status[index] = change(_status[index]);
    }

    private static int Index(int port) => port is 1 or 2
        ? port - 1
        : throw new ArgumentOutOfRangeException(nameof(port), port, "Snap ports are 1 and 2");
}
