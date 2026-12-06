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
namespace GS.Mounts.Abstractions.Gamepad;

/// <summary>What a gamepad button can be mapped to; the names are what is saved.</summary>
public enum GamepadAction
{
    /// <summary>Moves north while held.</summary>
    Up,
    /// <summary>Moves south while held.</summary>
    Down,
    /// <summary>Moves west while held.</summary>
    Left,
    /// <summary>Moves east while held.</summary>
    Right,
    /// <summary>Moves north and east while held.</summary>
    NorthEast,
    /// <summary>Moves north and west while held.</summary>
    NorthWest,
    /// <summary>Moves south and east while held.</summary>
    SouthEast,
    /// <summary>Moves south and west while held.</summary>
    SouthWest,
    /// <summary>The next faster move rate.</summary>
    SpeedUp,
    /// <summary>The next slower move rate.</summary>
    SpeedDown,
    /// <summary>Stops the mount, tracking included.</summary>
    Stop,
    /// <summary>Aborts the slew.</summary>
    Abort,
    /// <summary>Switches tracking on or off.</summary>
    Tracking,
    /// <summary>Parks the mount.</summary>
    Park,
    /// <summary>Finds home.</summary>
    Home,
    /// <summary>Tracks at the sidereal rate.</summary>
    RateSidereal,
    /// <summary>Tracks at the lunar rate.</summary>
    RateLunar,
    /// <summary>Tracks at the solar rate.</summary>
    RateSolar,
    /// <summary>Tracks at the King rate.</summary>
    RateKing,
    /// <summary>The spiral search's point before.</summary>
    SpiralIn,
    /// <summary>The spiral search's next point.</summary>
    SpiralOut,
    /// <summary>A new spiral search where the mount points.</summary>
    NewSpiral
}

/// <summary>The gamepad's usual mapping: the hat drives the four directions.</summary>
public static class GamepadDefaults
{
    /// <summary>Action name to button name.</summary>
    public static Dictionary<string, string> Buttons() => new()
    {
        [nameof(GamepadAction.Up)] = "Hat Up",
        [nameof(GamepadAction.Down)] = "Hat Down",
        [nameof(GamepadAction.Left)] = "Hat Left",
        [nameof(GamepadAction.Right)] = "Hat Right"
    };
}
