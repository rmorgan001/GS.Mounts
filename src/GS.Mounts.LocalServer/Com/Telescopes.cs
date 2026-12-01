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
using GS.Mounts.Abstractions;
using System.Runtime.InteropServices;
using ASCOM.DeviceInterface;

namespace GS.Mounts.LocalServer.Com;

[ComVisible(true), Guid(ComIds.Telescope1), ProgId(SlotLabel.ProgIdStart + "1" + SlotLabel.ProgIdEnd)]
[ClassInterface(ClassInterfaceType.None), ComDefaultInterface(typeof(ITelescopeV4))]
public sealed class Telescope1(ComContext context) : TelescopeComBase(context, 1), ITelescopeV4;

[ComVisible(true), Guid(ComIds.Telescope2), ProgId(SlotLabel.ProgIdStart + "2" + SlotLabel.ProgIdEnd)]
[ClassInterface(ClassInterfaceType.None), ComDefaultInterface(typeof(ITelescopeV4))]
public sealed class Telescope2(ComContext context) : TelescopeComBase(context, 2), ITelescopeV4;

[ComVisible(true), Guid(ComIds.Telescope3), ProgId(SlotLabel.ProgIdStart + "3" + SlotLabel.ProgIdEnd)]
[ClassInterface(ClassInterfaceType.None), ComDefaultInterface(typeof(ITelescopeV4))]
public sealed class Telescope3(ComContext context) : TelescopeComBase(context, 3), ITelescopeV4;

[ComVisible(true), Guid(ComIds.Telescope4), ProgId(SlotLabel.ProgIdStart + "4" + SlotLabel.ProgIdEnd)]
[ClassInterface(ClassInterfaceType.None), ComDefaultInterface(typeof(ITelescopeV4))]
public sealed class Telescope4(ComContext context) : TelescopeComBase(context, 4), ITelescopeV4;

[ComVisible(true), Guid(ComIds.Telescope5), ProgId(SlotLabel.ProgIdStart + "5" + SlotLabel.ProgIdEnd)]
[ClassInterface(ClassInterfaceType.None), ComDefaultInterface(typeof(ITelescopeV4))]
public sealed class Telescope5(ComContext context) : TelescopeComBase(context, 5), ITelescopeV4;

[ComVisible(true), Guid(ComIds.Telescope6), ProgId(SlotLabel.ProgIdStart + "6" + SlotLabel.ProgIdEnd)]
[ClassInterface(ClassInterfaceType.None), ComDefaultInterface(typeof(ITelescopeV4))]
public sealed class Telescope6(ComContext context) : TelescopeComBase(context, 6), ITelescopeV4;
