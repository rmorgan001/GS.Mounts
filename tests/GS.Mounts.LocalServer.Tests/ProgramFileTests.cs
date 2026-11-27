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
using System.Reflection.PortableExecutable;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

public sealed class ProgramFileTests
{
    // A build step calls the project a console program for a moment; the program built must not be one.
    [Fact]
    public void The_server_opens_no_console_window()
    {
        var program = Path.Combine(AppContext.BaseDirectory, "GS.Mounts.LocalServer.exe");

        using var file = new PEReader(File.OpenRead(program));

        file.PEHeaders.PEHeader!.Subsystem.ShouldBe(Subsystem.WindowsGui);
    }
}
