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
using System.Reflection;
using Shouldly;

namespace GS.Mounts.PointingModel.Tests;

public sealed class ArchitectureTests
{
    [Fact]
    public void The_engine_references_only_the_dotnet_base_library()
    {
        var engine = typeof(Models.PointingTerm).Assembly;
        var outside = engine.GetReferencedAssemblies()
            .Select(a => a.Name!)
            .Where(n => n != "mscorlib" && n != "netstandard" && !n.StartsWith("System", StringComparison.Ordinal))
            .ToList();

        outside.ShouldBeEmpty("section 9: the engine must not depend on any GS.Mounts project, ASCOM, UI or package");
    }
}
