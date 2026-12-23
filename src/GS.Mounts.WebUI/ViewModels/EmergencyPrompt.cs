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
namespace GS.Mounts.WebUI.ViewModels;

/// <summary>
/// The offer to turn tracking off as well, made on a phone once Stop has stopped the mount. Nothing but its own button
/// confirms it; left alone for ten seconds it cancels itself, so a pocketed phone does not stay waiting to be tapped.
/// </summary>
public sealed class EmergencyPrompt(TimeProvider time)
{
    /// <summary>How long it waits before it cancels itself.</summary>
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private long? _opened;

    /// <summary>Whether it is on show.</summary>
    public bool IsOpen
    {
        get
        {
            if (_opened is { } at && time.GetElapsedTime(at) > Timeout) _opened = null;
            return _opened is not null;
        }
    }

    /// <summary>Opens it, or starts its ten seconds again.</summary>
    public void Open() => _opened = time.GetTimestamp();

    /// <summary>Shuts it without stopping anything.</summary>
    public void Cancel() => _opened = null;

    /// <summary>Shuts it; true if it was open, so that a tap that came after the ten seconds does nothing.</summary>
    public bool Confirm()
    {
        var was = IsOpen;
        _opened = null;
        return was;
    }
}
