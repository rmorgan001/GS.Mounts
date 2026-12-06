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
using GS.Mounts.Abstractions.Gamepad;

namespace GS.Mounts.LocalServer.Gamepad;

/// <summary>The pads Windows knows through its joystick interface, which covers game controllers of every make.</summary>
public sealed class WinmmGamepad : IGamepadDevice
{
    private const uint ReturnAll = 0xFF;
    private const uint Centred = 0xFFFF;

    /// <inheritdoc />
    public IReadOnlyList<string> Devices() =>
        [.. Present().Select(id => NameOf(id))];

    /// <inheritdoc />
    public IReadOnlySet<string>? Read(string? device)
    {
        var ids = Present().ToList();
        if (ids.Count == 0) return null;
        var id = device is null ? ids[0] : ids.Cast<int?>().FirstOrDefault(i => NameOf(i!.Value) == device) ?? ids[0];
        var info = new JoyInfoEx { Size = (uint)Marshal.SizeOf<JoyInfoEx>(), Flags = ReturnAll };
        if (joyGetPosEx((uint)id, ref info) != 0) return null;
        var held = new HashSet<string>();
        for (var bit = 0; bit < 32; bit++)
            if ((info.Buttons & (1u << bit)) != 0) held.Add($"Button {bit + 1}");
        if (info.Pov != Centred)
        {
            // Hundredths of a degree from up; a diagonal is two directions.
            var degrees = info.Pov / 100;
            if (degrees is >= 315 or <= 45) held.Add("Hat Up");
            if (degrees is >= 45 and <= 135) held.Add("Hat Right");
            if (degrees is >= 135 and <= 225) held.Add("Hat Down");
            if (degrees is >= 225 and <= 315) held.Add("Hat Left");
        }
        return held;
    }

    private static IEnumerable<int> Present()
    {
        var count = (int)joyGetNumDevs();
        for (var id = 0; id < count; id++)
        {
            var info = new JoyInfoEx { Size = (uint)Marshal.SizeOf<JoyInfoEx>(), Flags = ReturnAll };
            if (joyGetPosEx((uint)id, ref info) == 0) yield return id;
        }
    }

    private static string NameOf(int id)
    {
        var caps = new JoyCaps();
        return joyGetDevCapsW((uint)id, ref caps, (uint)Marshal.SizeOf<JoyCaps>()) == 0 && caps.Name.Length > 0
            ? caps.Name
            : $"Pad {id + 1}";
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct JoyInfoEx
    {
        public uint Size, Flags, X, Y, Z, R, U, V, Buttons, ButtonNumber, Pov, Reserved1, Reserved2;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct JoyCaps
    {
        public ushort Mid, Pid;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string Name;

        public uint Xmin, Xmax, Ymin, Ymax, Zmin, Zmax, NumButtons, PeriodMin, PeriodMax, Rmin, Rmax, Umin, Umax, Vmin,
            Vmax, Caps, MaxAxes, NumAxes, MaxButtons;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string RegKey;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string OemVxd;
    }

    [DllImport("winmm.dll")]
    private static extern uint joyGetNumDevs();

    [DllImport("winmm.dll")]
    private static extern uint joyGetPosEx(uint id, ref JoyInfoEx info);

    [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
    private static extern uint joyGetDevCapsW(uint id, ref JoyCaps caps, uint size);
}
