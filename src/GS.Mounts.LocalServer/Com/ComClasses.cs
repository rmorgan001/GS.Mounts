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

namespace GS.Mounts.LocalServer.Com;

/// <summary>One class the server serves.</summary>
public sealed record ComClass(Type Type, string ProgId, int Slot, bool IsTelescope, Func<ComContext, object> Create);

/// <summary>Everything served. The list drives both registration and the class factories.</summary>
public static class ComClasses
{
    private static ComClass Telescope<T>(int slot, Func<ComContext, T> create) where T : TelescopeComBase =>
        new(typeof(T), SlotLabel.ProgId(slot), slot, true, create);

    private static ComClass Api<T>(int slot, Func<ComContext, T> create) where T : MountApiComBase =>
        new(typeof(T), $"GS.Mounts.MountApi{slot}", slot, false, create);

    public static IReadOnlyList<ComClass> All { get; } =
    [
        Telescope(1, c => new Telescope1(c)), Telescope(2, c => new Telescope2(c)),
        Telescope(3, c => new Telescope3(c)), Telescope(4, c => new Telescope4(c)),
        Telescope(5, c => new Telescope5(c)), Telescope(6, c => new Telescope6(c)),
        Api(1, c => new MountApi1(c)), Api(2, c => new MountApi2(c)), Api(3, c => new MountApi3(c)),
        Api(4, c => new MountApi4(c)), Api(5, c => new MountApi5(c)), Api(6, c => new MountApi6(c))
    ];
}
