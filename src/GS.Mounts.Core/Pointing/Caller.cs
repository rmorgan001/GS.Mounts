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
namespace GS.Mounts.Core.Pointing;

/// <summary>
/// Who asked for what the mount is being told to do, for the log. A client of the server is named by its kind and
/// instance number, as <c>Ascom|7</c>.
/// </summary>
/// <remarks>
/// The name belongs to the thread and not to what the thread starts: a slew goes on after the call that began it, and a
/// thread of the pool serves one client after another. Whoever needs the name later reads it at the start.
/// </remarks>
public static class Caller
{
    /// <summary>Nobody named: the server itself.</summary>
    public const string Server = "Server";

    /// <summary>A person at the web page.</summary>
    public const string Page = "Page";

    /// <summary>The spiral search of the page.</summary>
    public const string Spiral = "Spiral";

    /// <summary>The drift alignment.</summary>
    public const string Drift = "Drift";

    /// <summary>A person at the PEC card, who has the mount go to its normal side before a capture.</summary>
    public const string Pec = "Pec";

    /// <summary>A person at the web page who sets the Simulator's meridian test up.</summary>
    public const string MeridianTest = "MeridianTest";

    /// <summary>A person at the phone hand control.</summary>
    public const string Phone = "Phone";

    /// <summary>A person at the gamepad.</summary>
    public const string Gamepad = "Gamepad";

    /// <summary>A run of the Gym tab.</summary>
    public const string Gym = "Gym";

    [ThreadStatic] private static string? _now;

    /// <summary>Who the present call is for.</summary>
    public static string Now => _now ?? Server;

    /// <summary>
    /// Names who the calls made on this thread are for, until disposed. Not to be held over an <c>await</c>, after
    /// which the thread may be another.
    /// </summary>
    public static IDisposable Named(string name)
    {
        var held = new Held(_now);
        _now = name;
        return held;
    }

    private sealed class Held(string? outer) : IDisposable
    {
        private readonly int _thread = Environment.CurrentManagedThreadId;
        private bool _over;

        public void Dispose()
        {
            // Let go of twice, or on another thread, it would take away a name that is not its own.
            if (_over || Environment.CurrentManagedThreadId != _thread) return;
            _over = true;
            _now = outer;
        }
    }
}
