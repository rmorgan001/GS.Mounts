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
namespace GS.Mounts.Abstractions.Drivers;

/// <summary>A driver whose mount has snap ports, which fire a camera's shutter.</summary>
public interface ISnapPorts
{
    /// <summary>
    /// Switches snap port 1 or 2, returning once the mount has answered. A mount without that port refuses.
    /// Switching off is submitted as a stop, so that a link recovering from a fault still takes it.
    /// </summary>
    void SetSnapPort(int port, bool on);

    /// <summary>
    /// Submits the switching off of both ports without waiting for answers, for the path on which the process is
    /// ending and no sequence can reach the mount any more.
    /// </summary>
    void ReleaseSnapPorts();
}
