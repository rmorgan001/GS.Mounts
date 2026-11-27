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
    private volatile bool _parked = parked;

    /// <summary>Raised with the new state when the mount parks or unparks.</summary>
    public event EventHandler<bool>? ParkedChanged;

    /// <summary>The mount is parked.</summary>
    public bool AtPark => _parked;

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

    /// <summary>Slews to a park position and, only if it arrives there, marks the mount parked.</summary>
    public void Park(AxisPosition parkPosition, CancellationToken cancellationToken)
    {
        if (_parked) return;
        Go(parkPosition, "park", cancellationToken);
        Set(true);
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
