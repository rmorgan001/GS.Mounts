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
namespace GS.Mounts.LocalServer.Sessions;

/// <summary>A slot's owed guide mode in a small file of its own.</summary>
/// <param name="path">The file, or null to keep nothing.</param>
internal sealed class DecModeFile(string? path) : IDecModeNote
{
    /// <inheritdoc />
    public string? Read() =>
        path is not null && File.Exists(path) && File.ReadAllText(path).Trim() is { Length: > 0 } mode ? mode : null;

    /// <inheritdoc />
    public void Write(string? mode)
    {
        if (path is null) return;
        if (mode is null)
        {
            File.Delete(path); // no file is no error
            return;
        }
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, mode);
    }
}
