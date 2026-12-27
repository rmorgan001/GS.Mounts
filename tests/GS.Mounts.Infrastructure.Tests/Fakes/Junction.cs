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
using System.Diagnostics;
using Shouldly;

namespace GS.Mounts.Infrastructure.Tests.Fakes;

/// <summary>
/// A folder that is a link to another, of the kind that needs no rights to make. Taken away again at the end, if it is
/// still a link, and what it points at is left alone.
/// </summary>
public sealed class Junction : IDisposable
{
    private readonly string _path;

    public Junction(string path, string target)
    {
        _path = path;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var made = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{path}\" \"{target}\"")
        {
            CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true
        })!;
        made.StandardOutput.ReadToEnd();
        var problem = made.StandardError.ReadToEnd();
        made.WaitForExit();
        IsLink(path).ShouldBeTrue(problem);
    }

    /// <summary>True if there is a link at the path, whether or not what it points at is there.</summary>
    public static bool IsLink(string path) =>
        new DirectoryInfo(path) is { Attributes: var kind } && (int)kind != -1
        && kind.HasFlag(FileAttributes.ReparsePoint);

    public void Dispose()
    {
        if (IsLink(_path)) Directory.Delete(_path);
    }
}
