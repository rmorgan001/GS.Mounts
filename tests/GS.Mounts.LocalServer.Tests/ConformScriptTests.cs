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
using System.Text.RegularExpressions;
using GS.Mounts.Core.Pointing;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>
/// The scripts that run ConformU once for each GoTo side option. They register the server and write to this
/// computer, so they are read, not run.
/// </summary>
public sealed class ConformScriptTests
{
    private static string Read(params string[] path)
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "GS.Mounts.sln")))
            folder = folder.Parent;
        return File.ReadAllText(Path.Combine([folder.ShouldNotBeNull().FullName, .. path])).ReplaceLineEndings("\n");
    }

    private static string Verify => Read("Tools", "verify.ps1");

    private static string Conform => Read("tests", "Test-Conform.ps1");

    // What runs under -ConformSides: from its "if" at the margin to the brace that closes it there.
    private static string SidesBlock =>
        Regex.Match(Verify, @"^if \(\$ConformSides\) \{\n.*?^\}\n", RegexOptions.Multiline | RegexOptions.Singleline)
            .Value;

    private static string[] Quoted(string list) =>
        [.. Regex.Matches(list, @"'(\w+)'").Select(m => m.Groups[1].Value)];

    [Fact]
    public void The_options_the_script_runs_are_the_options_there_are()
    {
        var options = Enum.GetNames<GotoSide>();

        var run = Regex.Match(SidesBlock, @"^\s*\$sides = (.+)$", RegexOptions.Multiline).Groups[1].Value;
        Quoted(run).ShouldBe(options, ignoreOrder: true);
        SidesBlock.ShouldContain("foreach ($side in $sides) {");

        // Each is one the other script accepts, and it writes it as the server saves it.
        var accepted = Regex.Match(Conform, @"\[ValidateSet\(([^)]*)\)\]\s*\[string\]\$GotoSide = 'KeepCurrent'");
        Quoted(accepted.Groups[1].Value).ShouldBe(options, ignoreOrder: true);
        accepted.Groups[1].Value.ShouldContain("IgnoreCase = $false");
        Conform.ShouldContain("$savedSide = $GotoSide.Substring(0, 1).ToLowerInvariant() + $GotoSide.Substring(1)");
        Regex.IsMatch(Conform, @"limits = @\{[^}]*\bgotoSideNearMeridian = \$savedSide\b").ShouldBeTrue();
    }

    [Fact]
    public void Each_run_keeps_its_report_in_a_folder_of_its_own()
    {
        SidesBlock.ShouldContain("foreach ($latitude in 44, -44) {");
        SidesBlock.ShouldContain("$hemisphere = if ($latitude -gt 0) { 'N' } else { 'S' }");
        SidesBlock.ShouldContain("$name = \"GermanPolar-$side-$hemisphere\"");
        SidesBlock.ShouldContain("'-GotoSide', $side, '-Latitude', \"$latitude\", '-Out', $name");

        Conform.ShouldContain("[Alias('Out')]");
        Conform.ShouldContain("if (-not $OutName) { $OutName = $MountType }");
        Conform.ShouldContain("$out = Join-Path (Split-Path $PSScriptRoot -Parent) \"out\\conform\\$OutName\"");
        Conform.ShouldContain("site = @{ latitudeDegrees = $Latitude;");

        // The run is judged by the report in that folder, where the side of the pier may be at fault.
        SidesBlock.ShouldContain(
            "$report = Get-Content \"$out\\conform\\$name\\results.json\" -Raw | ConvertFrom-Json");
        SidesBlock.ShouldContain("@($report.Errors) + @($report.Issues)");
        SidesBlock.ShouldContain("Where-Object { (ConvertTo-Json $_ -Compress) -match 'SideOfPier' }");

        // Such a run is a failed one, a failed one is listed, and the script then ends with 1.
        SidesBlock.ShouldContain("if ($named) { throw ");
        SidesBlock.ShouldContain("$failed += $name\n");
        SidesBlock.ShouldContain("\n        exit 1\n");
    }

    [Fact]
    public void The_runs_are_made_only_when_asked_for()
    {
        Verify.ShouldContain("[switch]$ConformSides,");
        // Nothing turns it on: not -Full, not -Conform.
        Regex.IsMatch(Verify, @"\$ConformSides\s*=").ShouldBeFalse();
        Regex.IsMatch(Verify, @"^.*=.*\$ConformSides\b", RegexOptions.Multiline).ShouldBeFalse();

        SidesBlock.ShouldContain("'-GotoSide'");
        SidesBlock.ShouldContain("tests/Test-Conform.ps1");
        SidesBlock.ShouldNotContain("-Installed");
        var elsewhere = Verify.Replace(SidesBlock, "");
        elsewhere.ShouldNotContain("'-GotoSide'");
        elsewhere.ShouldNotContain("foreach ($side ");
    }
}
