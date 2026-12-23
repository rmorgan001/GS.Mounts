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

namespace GS.Mounts.LocalServer.Tests;

/// <summary>
/// "Telescope" reads as the whole set-up. The tube on top of the mount is the tube assembly, in every language.
/// </summary>
public sealed class TubeAssemblyWordingTests
{
    // Here the whole set-up is meant: it stays standing.
    private static readonly string[] WholeSetup = ["TipPmModelPier"];

    [Theory]
    [InlineData("Strings.resx", "telescope")]
    [InlineData("Strings.de-DE.resx", "teleskop")]
    [InlineData("Strings.fr-FR.resx", "télescope")]
    [InlineData("Strings.it-IT.resx", "telescopio")]
    [InlineData("Strings.zh-CN.resx", "望远镜")]
    public void The_points_text_calls_the_tube_the_tube_assembly(string file, string word)
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "GS.Mounts.sln"))) folder = folder.Parent;
        var path = Path.Combine(folder.ShouldNotBeNull().FullName, "src", "GS.Mounts.Localization", file);

        var still = XDocument.Load(path).Root!.Elements("data")
            .Select(d => (Key: (string)d.Attribute("name")!, Text: (string)d.Element("value")!))
            .Where(d => d.Key.Contains("Pm", StringComparison.Ordinal) && !WholeSetup.Contains(d.Key))
            .Where(d => d.Text.Contains(word, StringComparison.OrdinalIgnoreCase))
            .Select(d => d.Key)
            .ToList();

        still.ShouldBeEmpty();
    }
}
