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
using System.Runtime.InteropServices;
using ASCOM.DeviceInterface;

namespace GS.Mounts.LocalServer.Com;

[ComVisible(true), Guid(ComIds.Telescope1), ProgId("ASCOM.GS.Mounts.Telescope1")]
[ClassInterface(ClassInterfaceType.None), ComDefaultInterface(typeof(ITelescopeV4))]
public sealed class Telescope1(ComContext context) : TelescopeComBase(context, 1), ITelescopeV4;

[ComVisible(true), Guid(ComIds.Telescope2), ProgId("ASCOM.GS.Mounts.Telescope2")]
[ClassInterface(ClassInterfaceType.None), ComDefaultInterface(typeof(ITelescopeV4))]
public sealed class Telescope2(ComContext context) : TelescopeComBase(context, 2), ITelescopeV4;

[ComVisible(true), Guid(ComIds.Telescope3), ProgId("ASCOM.GS.Mounts.Telescope3")]
[ClassInterface(ClassInterfaceType.None), ComDefaultInterface(typeof(ITelescopeV4))]
public sealed class Telescope3(ComContext context) : TelescopeComBase(context, 3), ITelescopeV4;

[ComVisible(true), Guid(ComIds.Telescope4), ProgId("ASCOM.GS.Mounts.Telescope4")]
[ClassInterface(ClassInterfaceType.None), ComDefaultInterface(typeof(ITelescopeV4))]
public sealed class Telescope4(ComContext context) : TelescopeComBase(context, 4), ITelescopeV4;

[ComVisible(true), Guid(ComIds.Telescope5), ProgId("ASCOM.GS.Mounts.Telescope5")]
[ClassInterface(ClassInterfaceType.None), ComDefaultInterface(typeof(ITelescopeV4))]
public sealed class Telescope5(ComContext context) : TelescopeComBase(context, 5), ITelescopeV4;

[ComVisible(true), Guid(ComIds.Telescope6), ProgId("ASCOM.GS.Mounts.Telescope6")]
[ClassInterface(ClassInterfaceType.None), ComDefaultInterface(typeof(ITelescopeV4))]
public sealed class Telescope6(ComContext context) : TelescopeComBase(context, 6), ITelescopeV4;
