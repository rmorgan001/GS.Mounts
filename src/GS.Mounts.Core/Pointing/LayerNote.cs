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

/// <summary>How much a note matters; each is one of the monitor's types.</summary>
public enum NoteLevel
{
    /// <summary>Written to the session log.</summary>
    Information,
    /// <summary>Detail, seen while the monitor runs.</summary>
    Data,
    /// <summary>Something to look at.</summary>
    Warning
}

/// <summary>
/// Something the pointing layer did, for the log: GSServer's method name and message for the same event.
/// </summary>
/// <param name="Method">GSServer's method name.</param>
/// <param name="Message">GSServer's message, its columns separated by <c>|</c>.</param>
/// <param name="Level">Which entries it is.</param>
/// <param name="OfMount">GSServer files it under the mount, not the server.</param>
public sealed record LayerNote(
    string Method, string Message, NoteLevel Level = NoteLevel.Information, bool OfMount = false);
