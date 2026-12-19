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

namespace GS.Mounts.Core.Pointing;

/// <summary>A request refused because the mount is parked.</summary>
public sealed class MountParkedException(string operation) : InvalidOperationException($"{operation}: the mount is parked");

/// <summary>
/// Park, unpark and home for one mount. The parked state outlives the server, so the owner saves it when
/// <see cref="ParkedChanged"/> is raised and passes it back at start.
/// </summary>
/// <param name="geometry">Axis geometry.</param>
/// <param name="position">Reads the present mount angles.</param>
/// <param name="slew">Runs a slew to completion.</param>
/// <param name="stopTracking">Turns tracking off.</param>
/// <param name="parked">The saved parked state.</param>
public sealed class MountParking(
    AxisGeometry geometry, Func<AxisPosition> position, Func<SlewGoal, CancellationToken, SlewResult> slew,
    Action stopTracking, bool parked)
{
    private readonly Lock _gate = new();
    private volatile bool _parked = parked;
    private volatile bool _slewing;
    private volatile Exception? _lastError;
    private Task? _parking;

    /// <summary>Raised with the new state when the mount parks or unparks.</summary>
    public event EventHandler<bool>? ParkedChanged;

    /// <summary>The mount is parked.</summary>
    public bool AtPark => _parked;

    /// <summary>A park is in progress. <see cref="AtPark"/> is already true when this turns false.</summary>
    public bool Slewing => _slewing;

    /// <summary>
    /// Why the last park failed, or null. Park returns before it finishes, so this is how a failure reaches
    /// a client that is watching <see cref="Slewing"/>.
    /// </summary>
    public Exception? LastParkError => _lastError;

    /// <summary>The present position, for saving as a park position.</summary>
    public AxisPosition CurrentPosition() => position();

    /// <summary>True when the mount is at the home position.</summary>
    public bool IsAtHome(AxisPosition home) => DefaultPositions.IsAtHome(geometry, position(), home);

    /// <summary>Throws if the mount is parked.</summary>
    /// <exception cref="MountParkedException">The mount is parked.</exception>
    public void RequireUnparked(string operation)
    {
        if (_parked) throw new MountParkedException(operation);
    }

    /// <summary>
    /// Starts parking and returns at once, as ITelescopeV4 requires: <see cref="Slewing"/> is true and
    /// <see cref="AtPark"/> false until the mount arrives. The mount is marked parked only if it arrives.
    /// A parked mount returns a finished task; a call during a park returns the park already running.
    /// </summary>
    public Task Park(AxisPosition parkPosition, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (_slewing) return _parking!;
            if (_parked) return Task.CompletedTask;
            _lastError = null;
            _slewing = true;
            // A slew blocks its thread for as long as it lasts, so it gets one of its own.
            return _parking = Task.Factory.StartNew(
                () => RunPark(parkPosition, cancellationToken), CancellationToken.None,
                TaskCreationOptions.LongRunning, TaskScheduler.Default);
        }
    }

    private void RunPark(AxisPosition parkPosition, CancellationToken cancellationToken)
    {
        try
        {
            Go(parkPosition, "park", cancellationToken);
            Set(true); // before Slewing is cleared
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            _lastError = e;
            throw;
        }
        finally
        {
            lock (_gate) _slewing = false;
        }
    }

    /// <summary>
    /// Unparks. Returns true if the caller should now start tracking: when that is wanted and the mount is
    /// equatorial.
    /// </summary>
    public bool Unpark(bool trackAfterwards)
    {
        if (!_parked) return false;
        Set(false);
        return trackAfterwards && geometry.Options.Mode != AlignmentMode.AltAz;
    }

    /// <summary>Slews to the home position, unless already there.</summary>
    public void FindHome(AxisPosition home, CancellationToken cancellationToken)
    {
        RequireUnparked("FindHome");
        if (!IsAtHome(home)) Go(home, "home", cancellationToken);
    }

    /// <summary>Slews to a position, tracking off, unless the mount is parked.</summary>
    public void GoTo(AxisPosition target, string name, CancellationToken cancellationToken)
    {
        RequireUnparked(name);
        Go(target, name, cancellationToken);
    }

    private void Go(AxisPosition target, string name, CancellationToken cancellationToken)
    {
        stopTracking();
        if (!slew(SlewGoal.Axes(target), cancellationToken).OnTarget)
            throw new SlewException(SlewFailure.TimedOut, $"The mount did not reach the {name} position");
    }

    private void Set(bool value)
    {
        _parked = value;
        ParkedChanged?.Invoke(this, value);
    }
}
