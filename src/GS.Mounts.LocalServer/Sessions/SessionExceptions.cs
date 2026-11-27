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
namespace GS.Mounts.LocalServer.Sessions;

/// <summary>A command or read that needs a connected mount.</summary>
public class MountNotConnectedException(string message) : InvalidOperationException(message);

/// <summary>A command while the computer sleeps or the server is ending.</summary>
public sealed class MountSuspendedException(string message) : InvalidOperationException(message);

/// <summary>A slot that has no usable driver.</summary>
public sealed class SlotNotConfiguredException(string message) : MountNotConnectedException(message);
