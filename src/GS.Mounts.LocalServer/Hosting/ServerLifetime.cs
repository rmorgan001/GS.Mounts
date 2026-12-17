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
using GS.Mounts.Abstractions.Timing;

namespace GS.Mounts.LocalServer.Hosting;

/// <summary>
/// Counts served objects and locks, collects released objects, and decides when a server started by COM is no
/// longer wanted (spec section 11.5).
/// </summary>
/// <param name="clock">Clock.</param>
/// <param name="startedByCom">Started with -Embedding.</param>
/// <param name="pulseActive">A guide pulse is being timed, so a collection would be unwelcome.</param>
/// <param name="lastUiActivity">Clock timestamp of the last user interface activity, if any.</param>
/// <param name="collect">Collects garbage, which is when released COM objects are noticed.</param>
/// <param name="mountOpen">
/// A mount is open. An unused server does not end while one is: a client that was lost leaves its mount for the
/// watchdog, which closes it when it has done.
/// </param>
public sealed class ServerLifetime(
    IMountClock clock, bool startedByCom, Func<bool> pulseActive, Func<long?> lastUiActivity, Action collect,
    Func<bool>? mountOpen = null)
    : IDisposable
{
    private static readonly TimeSpan CollectEvery = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan CheckEvery = TimeSpan.FromSeconds(30);

    private readonly Lock _gate = new();
    private readonly long _started = clock.GetTimestamp();
    private int _objects;
    // Shutdown was asked for, whoever is connected.
    private bool _required;
    private int _locks;
    private long _lastId;
    private long _lastCreated;
    private Timer? _collector;
    private Timer? _checker;

    /// <summary>Set when the server should shut down.</summary>
    public ManualResetEventSlim ShutdownRequested { get; } = new();

    public int Objects
    {
        get { lock (_gate) return _objects; }
    }

    /// <summary>Begins the periodic collection and check.</summary>
    public void Start()
    {
        _collector = new Timer(_ => CollectIfQuiet(), null, CollectEvery, CollectEvery);
        _checker = new Timer(_ => CheckExit(), null, CheckEvery, CheckEvery);
    }

    /// <summary>Counts a new object and returns its instance id.</summary>
    public long ObjectCreated()
    {
        lock (_gate)
        {
            _objects++;
            _lastCreated = clock.GetTimestamp();
            return ++_lastId;
        }
    }

    public void ObjectReleased()
    {
        lock (_gate)
        {
            _objects--;
            ExitIfUnused();
        }
    }

    /// <summary>IClassFactory::LockServer.</summary>
    public void Lock(bool on)
    {
        lock (_gate)
        {
            _locks += on ? 1 : -1;
            if (!on) ExitIfUnused();
        }
    }

    /// <summary>The periodic check, so that user interface activity cannot leave the server running for ever.</summary>
    public void CheckExit()
    {
        lock (_gate)
        {
            // COM has only just started the server and its first object may be on the way.
            if (_lastId == 0 && Since(_started) < CheckEvery) return;
            ExitIfUnused();
        }
    }

    public void CollectIfQuiet()
    {
        lock (_gate)
        {
            if (_objects == 0 || Since(_lastCreated) < CollectEvery) return;
        }
        if (!pulseActive()) collect();
    }

    /// <summary>The shutdown asked for is to be followed by a new start.</summary>
    public bool RestartRequested { get; private set; }

    public void RequestRestart()
    {
        lock (_gate)
        {
            RestartRequested = true;
            RequestShutdown();
        }
    }

    public void RequestShutdown()
    {
        lock (_gate)
        {
            _required = true;
            ShutdownRequested.Set();
        }
    }

    /// <summary>
    /// Called once no more objects can be created. False, with the request withdrawn, if the server was only
    /// unused and a client has arrived since.
    /// </summary>
    public bool ConfirmShutdown()
    {
        lock (_gate)
        {
            if (_required || (_objects == 0 && _locks == 0)) return true;
            ShutdownRequested.Reset();
            return false;
        }
    }

    public void Dispose()
    {
        _collector?.Dispose();
        _checker?.Dispose();
    }

    private void ExitIfUnused()
    {
        if (!startedByCom || _objects != 0 || _locks != 0) return;
        if (mountOpen?.Invoke() == true) return;
        if (lastUiActivity() is { } active && Since(active) < CheckEvery) return;
        ShutdownRequested.Set();
    }

    private TimeSpan Since(long timestamp) => clock.GetElapsedTime(timestamp, clock.GetTimestamp());
}
