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
using GS.Mounts.LocalServer.Sessions;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>PHD2's guide mode, written down on disk before it is turned off.</summary>
public sealed class DecModeFileTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "gsm-decmode-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
    }

    [Fact]
    public void The_mode_owed_is_there_for_the_next_run_and_goes_when_nothing_is()
    {
        var path = Path.Combine(_folder, "slot1.txt");

        new DecModeFile(path).Read().ShouldBeNull("nothing written yet");
        new DecModeFile(path).Write("North");
        new DecModeFile(path).Read().ShouldBe("North");
        new DecModeFile(path).Write(null);

        File.Exists(path).ShouldBeFalse();
        new DecModeFile(path).Read().ShouldBeNull();
    }

    [Fact]
    public void With_no_data_folder_nothing_is_written()
    {
        var note = new DecModeFile(null);

        note.Write("Auto");

        note.Read().ShouldBeNull();
    }
}
