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
using System.Text.RegularExpressions;
using GS.Mounts.WebUI.Pages;
using Microsoft.AspNetCore.Components;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

public sealed class SectionContentTests
{
    /// <summary>
    /// What the dashboard puts in the bottom line takes in the values of each drawing, so it is made anew each time. A
    /// component there that asks for a service asks five times a second, and the one that asked after the web server had
    /// stopped was logged as an error. (The title's section is given the same content each time, and is kept.)
    /// </summary>
    [Fact]
    public void The_web_server_says_it_is_closing_before_it_stops()
    {
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "GS.Mounts.sln"))) root = Path.GetDirectoryName(root)!;
        var host = File.ReadAllText(Path.Combine(root, "src", "GS.Mounts.LocalServer", "Web", "WebUiHost.cs"));

        var closing = host.IndexOf("_log.Closing();", StringComparison.Ordinal);
        closing.ShouldBeGreaterThan(0);
        closing.ShouldBeLessThan(host.IndexOf("await _app.StopAsync(timeout.Token)", StringComparison.Ordinal));
    }

    [Fact]
    public void Nothing_placed_in_a_section_asks_for_a_service()
    {
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "GS.Mounts.sln"))) root = Path.GetDirectoryName(root)!;
        var ui = typeof(TimeItems).Assembly;

        var placed = Directory.EnumerateFiles(Path.Combine(root, "src", "GS.Mounts.WebUI"), "*.razor", SearchOption.AllDirectories)
            .SelectMany(file => Regex.Matches(File.ReadAllText(file), @"<SectionContent SectionName=""@MainLayout\.StatusBar"">.*?</SectionContent>", RegexOptions.Singleline))
            .SelectMany(block => Regex.Matches(block.Value, @"<([A-Z]\w*)").Select(tag => tag.Groups[1].Value))
            .Distinct()
            .SelectMany(name => ui.GetTypes().Where(t => t.Name == name))
            .ToList();

        placed.ShouldContain(typeof(TimeItems));
        placed.Where(type => type.GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                .Any(p => p.IsDefined(typeof(InjectAttribute))))
            .Select(type => type.Name).ShouldBeEmpty();
    }
}
