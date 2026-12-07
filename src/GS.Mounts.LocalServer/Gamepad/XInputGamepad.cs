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

/// <summary>
/// Xbox pads through XInput, which Windows has for them. Looking at a pad leaves nothing behind, as it does through the
/// joystick interface, and a pad is not asked after where none is. Buttons have the names the joystick interface gives
/// an Xbox pad, so that buttons assigned before still hold.
/// </summary>
public sealed class XInputGamepad : IGamepadDevice
{
    private const int Slots = 4;
    private const uint Connected = 0;
    private const long LookAgainMs = 2000;
    private const long Never = -1_000_000;

    private readonly object _lock = new();
    private long _foundAt = Never;
    private bool _missing;
    private Dictionary<string, uint> _slots = [];

    /// <inheritdoc />
    public IReadOnlyList<string> Devices()
    {
        lock (_lock)
        {
            Find();
            return [.. _slots.Keys];
        }
    }

    /// <inheritdoc />
    public IReadOnlySet<string>? Read(string? device)
    {
        uint slot;
        lock (_lock)
        {
            Find();
            if (_slots.Count == 0) return null;
            slot = device is not null && _slots.TryGetValue(device, out var named) ? named : _slots.Values.First();
        }
        if (Get(slot, out var state) != Connected)
        {
            // The pad has gone; the next look finds what is there now.
            lock (_lock) _foundAt = Never;
            return null;
        }
        return Names(state.Gamepad.Buttons);
    }

    /// <summary>The names of the buttons in an XInput button word, as the joystick interface names them on an Xbox pad.</summary>
    internal static HashSet<string> Names(ushort buttons)
    {
        var held = new HashSet<string>();
        // A, B, X, Y, the shoulders, Back, Start and the sticks' buttons are Button 1 to 10, in that order.
        ushort[] numbered = [0x1000, 0x2000, 0x4000, 0x8000, 0x0100, 0x0200, 0x0020, 0x0010, 0x0040, 0x0080];
        for (var i = 0; i < numbered.Length; i++)
            if ((buttons & numbered[i]) != 0) held.Add($"Button {i + 1}");
        if ((buttons & 0x0001) != 0) held.Add("Hat Up");
        if ((buttons & 0x0008) != 0) held.Add("Hat Right");
        if ((buttons & 0x0002) != 0) held.Add("Hat Down");
        if ((buttons & 0x0004) != 0) held.Add("Hat Left");
        return held;
    }

    // A slot with no pad is slow to ask after, so the slots are looked at now and then, and only the pads there between.
    private void Find()
    {
        if (_missing || Environment.TickCount64 - _foundAt < LookAgainMs) return;
        _foundAt = Environment.TickCount64;
        var found = new Dictionary<string, uint>();
        for (uint slot = 0; slot < Slots; slot++)
            if (Get(slot, out _) == Connected) found[$"Xbox pad {slot + 1}"] = slot;
        _slots = found;
    }

    private uint Get(uint slot, out XInputState state)
    {
        try
        {
            return XInputGetState(slot, out state);
        }
        catch (DllNotFoundException)
        {
            // Not on this Windows: no Xbox pad is read here, and the joystick interface is left to it.
            _missing = true;
            state = default;
            return 1167;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct XInputPad
    {
        public ushort Buttons;
        public byte LeftTrigger, RightTrigger;
        public short ThumbLX, ThumbLY, ThumbRX, ThumbRY;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct XInputState
    {
        public uint PacketNumber;
        public XInputPad Gamepad;
    }

    [DllImport("xinput1_4.dll")]
    private static extern uint XInputGetState(uint slot, out XInputState state);
}
