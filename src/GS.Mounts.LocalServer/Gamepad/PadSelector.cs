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
using GS.Mounts.Abstractions.Gamepad;

namespace GS.Mounts.LocalServer.Gamepad;

/// <summary>
/// Xbox pads are read through XInput and every other pad through the joystick interface. The joystick interface lists
/// an Xbox pad too, as a Microsoft pad, so those are left out of the list while an Xbox pad is there to be read.
/// </summary>
public sealed class PadSelector(IGamepadDevice xinput, IGamepadDevice joystick) : IGamepadDevice
{
    private const string MicrosoftMaker = "(045E:";

    /// <inheritdoc />
    public IReadOnlyList<string> Devices()
    {
        var xbox = xinput.Devices();
        var others = joystick.Devices();
        return [.. xbox, .. xbox.Count > 0 ? others.Where(d => !d.Contains(MicrosoftMaker, StringComparison.Ordinal)) : others];
    }

    /// <inheritdoc />
    public IReadOnlySet<string>? Read(string? device)
    {
        var xbox = xinput.Devices();
        // A pad chosen by a name only the joystick interface has is read there.
        if (device is not null && !xbox.Contains(device) && joystick.Devices().Contains(device))
            return joystick.Read(device);
        // A name nowhere is no choice: the first Xbox pad, or the first pad of the joystick interface.
        return xbox.Count > 0 ? xinput.Read(device is not null && xbox.Contains(device) ? device : null) : joystick.Read(device);
    }
}
