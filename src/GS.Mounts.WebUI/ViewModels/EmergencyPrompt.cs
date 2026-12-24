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

    /// <summary>
    /// How long the pad beneath takes no press after it has gone by itself: a finger coming down for one of its
    /// buttons just as it goes would otherwise land on whatever is under it.
    /// </summary>
    public static readonly TimeSpan Quiet = TimeSpan.FromMilliseconds(750);

    private long? _opened;
    private long? _wentByItself;

    /// <summary>Whether it is on show.</summary>
    public bool IsOpen
    {
        get
        {
            if (_opened is { } at && time.GetElapsedTime(at) > Timeout)
            {
                _opened = null;
                _wentByItself = time.GetTimestamp();
            }
            return _opened is not null;
        }
    }

    /// <summary>
    /// Whether the pad beneath is to take no press: while it is on show, and for a moment after it has gone by itself.
    /// Shut by one of its own buttons, the finger that shut it has been lifted, and the pad is the pad again at once.
    /// </summary>
    public bool PadQuiet => IsOpen || (_wentByItself is { } at && time.GetElapsedTime(at) <= Quiet);

    /// <summary>Opens it, or starts its ten seconds again.</summary>
    public void Open() => (_opened, _wentByItself) = (time.GetTimestamp(), null);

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
