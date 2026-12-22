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
using System.Xml.Linq;
using Shouldly;

namespace GS.Mounts.Core.Tests;

/// <summary>Holds the solution to the layout and dependency rules of spec section 4.</summary>
public sealed class SolutionLayoutTests
{
    private const string Prefix = "GS.Mounts.";
    private static readonly string Root = FindRoot();
    private static readonly string[] DriverReferences = ["Abstractions", "Api.Contracts", "Core"];

    private static readonly Dictionary<string, string[]> Sources = new()
    {
        ["Core"] = [],
        ["Abstractions"] = ["Core"],
        ["Infrastructure"] = ["Abstractions", "Core", "PointingModel"],
        ["Localization"] = [],
        ["Drivers.Simulator"] = DriverReferences,
        ["Drivers.SkyWatcher"] = DriverReferences,
        ["Drivers.Celestron"] = DriverReferences,
        ["WebUI"] = ["Abstractions", "Core", "Localization"],
        ["Api.Contracts"] = [],
        // The native window; the server only builds it beside itself in Debug (no assembly reference).
        ["Desktop"] = [],
        ["LocalServer"] =
        [
            "Abstractions", "Api.Contracts", "Core", "Desktop", "Drivers.Celestron", "Drivers.Simulator",
            "Drivers.SkyWatcher", "Infrastructure", "Localization", "WebUI"
        ]
    };

    private static readonly Dictionary<string, string[]> Tests = new()
    {
        ["Core.Tests"] = ["Core"],
        ["Infrastructure.Tests"] = ["Infrastructure"],
        ["Drivers.Tests"] = ["Drivers.Celestron", "Drivers.Simulator", "Drivers.SkyWatcher", "Infrastructure", "PointingModel"],
        // Added to the spec's three (decided 2026-11-27).
        ["LocalServer.Tests"] = ["LocalServer"]
    };

    public static TheoryData<string> SourceNames => new(Sources.Keys);
    public static TheoryData<string> TestNames => new(Tests.Keys);

    [Theory, MemberData(nameof(SourceNames))]
    public void Source_project_references_exactly_what_the_spec_allows(string name) =>
        ProjectReferences("src", name).ShouldBe(Sources[name]);

    [Theory, MemberData(nameof(TestNames))]
    public void Test_project_references_the_projects_it_covers(string name) =>
        ProjectReferences("tests", name).ShouldBe(Tests[name]);

    [Theory]
    [InlineData("Core")]
    [InlineData("Abstractions")]
    public void Core_layers_stay_free_of_hosting_serial_and_logging(string name) =>
        Dependencies(name).ShouldNotContain(d =>
            d.StartsWith("Microsoft.AspNetCore") || d.StartsWith("System.IO.Ports") || d.StartsWith("Serilog"));

    [Theory]
    [InlineData("Core")]
    [InlineData("Abstractions")]
    public void Public_types_must_carry_XML_documentation(string name) =>
        Load("src", name).Descendants("GenerateDocumentationFile").Select(e => e.Value).ShouldBe(["true"]);

    [Fact]
    public void WebUI_stays_free_of_serial_ports() =>
        Dependencies("WebUI").ShouldNotContain(d => d.StartsWith("System.IO.Ports"));

    [Fact]
    public void Api_contracts_target_netstandard() =>
        Load("src", "Api.Contracts").Descendants("TargetFramework").Single().Value.ShouldBe("netstandard2.0");

    [Fact]
    public void Server_is_published_as_the_spec_requires()
    {
        var project = Load("src", "LocalServer");
        // The project's own properties; a build step may set one for a moment.
        string Property(string name) => project.Root!.Elements("PropertyGroup").Elements(name).Single().Value;

        Property("OutputType").ShouldBe("WinExe");
        Property("RuntimeIdentifier").ShouldBe("win-x64");
        Property("SelfContained").ShouldBe("true");
        Property("PublishTrimmed").ShouldBe("false");
        Property("PublishAot").ShouldBe("false");
        Property("PublishSingleFile").ShouldBe("false");
    }

    [Fact]
    public void Solution_lists_every_project()
    {
        var solution = File.ReadAllText(Path.Combine(Root, "GS.Mounts.sln"));

        foreach (var name in Sources.Keys.Concat(Tests.Keys))
            solution.ShouldContain($"{Prefix}{name}.csproj");
    }

    private static XDocument Load(string folder, string name) =>
        XDocument.Load(Path.Combine(Root, folder, Prefix + name, Prefix + name + ".csproj"));

    private static string[] ProjectReferences(string folder, string name) =>
        Load(folder, name).Descendants("ProjectReference")
            .Select(r => Path.GetFileNameWithoutExtension(r.Attribute("Include")!.Value.Replace('\\', '/'))[Prefix.Length..])
            .Order(StringComparer.Ordinal)
            .ToArray();

    private static IEnumerable<string> Dependencies(string name) =>
        Load("src", name).Descendants()
            .Where(e => e.Name.LocalName is "PackageReference" or "FrameworkReference")
            .Select(e => e.Attribute("Include")!.Value);

    private static string FindRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "global.json")))
                return dir.FullName;
        throw new InvalidOperationException("Repository root not found");
    }
}
