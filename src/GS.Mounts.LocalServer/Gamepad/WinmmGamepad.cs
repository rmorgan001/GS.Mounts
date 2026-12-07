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

    // Every call into the joystick interface leaves handles behind, and the pad is looked at thirty times a second, so
    // the pads that are present are found now and then, and only the one in use is looked at between.
    private const long LookAgainMs = 2000;
    private const long Never = -1_000_000;
    private readonly object _lock = new();
    private long _foundAt = Never;
    private Dictionary<int, string> _labels = [];
    private HashSet<int> _withButtons = [];

    /// <inheritdoc />
    public IReadOnlyList<string> Devices()
    {
        lock (_lock)
        {
            Find();
            return [.. _labels.Values];
        }
    }

    /// <inheritdoc />
    public IReadOnlySet<string>? Read(string? device)
    {
        int id;
        lock (_lock)
        {
            Find();
            if (_labels.Count == 0) return null;
            id = _labels.FirstOrDefault(l => l.Value == device, new KeyValuePair<int, string>(-1, "")).Key;
            // Without a choice, the first pad that has buttons: a pad with none cannot be assigned anything.
            if (id < 0) id = device is null ? _labels.Keys.FirstOrDefault(_withButtons.Contains, _labels.Keys.First()) : _labels.Keys.First();
        }
        var info = new JoyInfoEx { Size = (uint)Marshal.SizeOf<JoyInfoEx>(), Flags = ReturnAll };
        if (joyGetPosEx((uint)id, ref info) != 0)
        {
            // The pad has gone; the next look finds what is there now.
            lock (_lock) _foundAt = Never;
            return null;
        }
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

    private void Find()
    {
        if (Environment.TickCount64 - _foundAt < LookAgainMs) return;
        _foundAt = Environment.TickCount64;
        var found = new List<(int Id, string Name, ushort Mid, ushort Pid)>();
        var withButtons = new HashSet<int>();
        var count = (int)joyGetNumDevs();
        for (var id = 0; id < count; id++)
        {
            var info = new JoyInfoEx { Size = (uint)Marshal.SizeOf<JoyInfoEx>(), Flags = ReturnAll };
            if (joyGetPosEx((uint)id, ref info) != 0) continue;
            var caps = new JoyCaps();
            if (joyGetDevCapsW((uint)id, ref caps, (uint)Marshal.SizeOf<JoyCaps>()) != 0) caps = default;
            found.Add((id, caps.Name ?? "", caps.Mid, caps.Pid));
            if (caps.NumButtons > 0) withButtons.Add(id);
        }
        _labels = Label(found);
        _withButtons = withButtons;
    }

    /// <summary>
    /// A name for each pad that tells it from the others. Windows calls every pad "Microsoft PC-joystick driver", so
    /// the maker and product are added, and the place where two are the same.
    /// </summary>
    internal static Dictionary<int, string> Label(IReadOnlyList<(int Id, string Name, ushort Mid, ushort Pid)> pads)
    {
        var labels = pads.ToDictionary(p => p.Id, p =>
            $"{(p.Name.Length > 0 ? p.Name : $"Pad {p.Id + 1}")} ({p.Mid:X4}:{p.Pid:X4})");
        foreach (var same in labels.GroupBy(l => l.Value).Where(g => g.Count() > 1).ToList())
            foreach (var l in same) labels[l.Key] = $"{l.Value} #{l.Key + 1}";
        return labels;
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
