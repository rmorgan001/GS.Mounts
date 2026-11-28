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
namespace GS.Mounts.Core.Domain;

/// <summary>Something worth saying about a mount (GSServer's voice announcements).</summary>
public enum MountAnnouncement
{
    /// <summary>It has parked.</summary>
    Parked,
    /// <summary>It has been unparked.</summary>
    Unparked,
    /// <summary>Tracking began.</summary>
    TrackingOn,
    /// <summary>Tracking ended.</summary>
    TrackingOff,
    /// <summary>The rate is sidereal.</summary>
    Sidereal,
    /// <summary>The rate is lunar.</summary>
    Lunar,
    /// <summary>The rate is solar.</summary>
    Solar,
    /// <summary>The rate is King's.</summary>
    King,
    /// <summary>A slew to coordinates began.</summary>
    SlewCoordinates,
    /// <summary>A slew to park began.</summary>
    SlewPark,
    /// <summary>A slew home began.</summary>
    SlewHome,
    /// <summary>A slew ended where it was going.</summary>
    SlewComplete,
    /// <summary>It has arrived home.</summary>
    Home,
    /// <summary>It is on the east side of the pier.</summary>
    PierEast,
    /// <summary>It is on the west side of the pier.</summary>
    PierWest,
    /// <summary>Motion was aborted.</summary>
    Abort,
    /// <summary>It was stopped, tracking too.</summary>
    Stop,
    /// <summary>Its position was synced.</summary>
    Synced,
    /// <summary>A park position was saved.</summary>
    ParkSet,
    /// <summary>It reports a fault.</summary>
    Error
}

/// <summary>
/// Compares one mount's states as they come and says what is new. Nothing is said of the first state seen, of a held
/// direction button, or of tracking while a slew has it.
/// </summary>
public sealed class SlotNarrator
{
    private readonly Lock _gate = new();
    private MountSnapshot? _before;
    // What the slew under way is going to, until it ends or is interrupted.
    private MountAnnouncement? _going;
    private bool _tracking;

    /// <summary>The mount is out of sight: what is next seen is not a change.</summary>
    public void Forget()
    {
        lock (_gate) (_before, _going) = (null, null);
    }

    /// <summary>A stop was commanded, so the slew under way will not have completed.</summary>
    public void Interrupted()
    {
        lock (_gate) _going = null;
    }

    /// <summary>What has happened since the last state.</summary>
    public IReadOnlyList<MountAnnouncement> Next(MountSnapshot now)
    {
        lock (_gate)
        {
            var before = _before;
            _before = now;
            var goal = Goal(now.Slew);
            if (before is null)
            {
                _tracking = now.Tracking;
                _going = goal;
                return [];
            }
            var said = new List<MountAnnouncement>();
            if (goal is { } going && Goal(before.Slew) != going)
            {
                said.Add(going);
                _going = going;
            }
            // A held button, or a command to move an axis, has taken the slew over.
            if (now.Slew is SlewState.MoveAxis) _going = null;
            var still = now.Slew is SlewState.None;
            var finished = still ? _going : null;
            if (still) _going = null;
            if (now.AtPark != before.AtPark)
                said.Add(now.AtPark ? MountAnnouncement.Parked : MountAnnouncement.Unparked);
            else if (finished is { } arrived && !now.AtPark)
                said.Add(now.AtHome && arrived == MountAnnouncement.SlewHome
                    ? MountAnnouncement.Home
                    : MountAnnouncement.SlewComplete);
            if (still && now.Tracking != _tracking)
            {
                // Parking turns tracking off, which "parked" already says.
                if (!now.AtPark) said.Add(now.Tracking ? MountAnnouncement.TrackingOn : MountAnnouncement.TrackingOff);
                _tracking = now.Tracking;
            }
            if (now.TrackingRate != before.TrackingRate) said.Add(Name(now.TrackingRate));
            if (now.SideOfPier != before.SideOfPier && before.SideOfPier != PierSide.Unknown
                && now.SideOfPier != PierSide.Unknown)
                said.Add(now.SideOfPier == PierSide.East ? MountAnnouncement.PierEast : MountAnnouncement.PierWest);
            return said;
        }
    }

    // What a slew is going to; settling carries on whatever it follows, and a held button goes nowhere.
    private static MountAnnouncement? Goal(SlewState slew) => slew switch
    {
        SlewState.RaDec or SlewState.AltAz => MountAnnouncement.SlewCoordinates,
        SlewState.Park => MountAnnouncement.SlewPark,
        SlewState.Home => MountAnnouncement.SlewHome,
        _ => null
    };

    private static MountAnnouncement Name(TrackingRate rate) => rate switch
    {
        TrackingRate.Lunar => MountAnnouncement.Lunar,
        TrackingRate.Solar => MountAnnouncement.Solar,
        TrackingRate.King => MountAnnouncement.King,
        _ => MountAnnouncement.Sidereal
    };
}
