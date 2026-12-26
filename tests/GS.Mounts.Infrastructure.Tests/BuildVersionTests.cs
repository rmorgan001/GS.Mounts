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
using GS.Mounts.Infrastructure.Support;
using Shouldly;

namespace GS.Mounts.Infrastructure.Tests;

/// <summary>A version of this program and the folder named by it (docs/specs/settings-backups.md).</summary>
public sealed class BuildVersionTests
{
    [Theory]
    [InlineData("0.1.14", 0, 1, 14, false)]
    [InlineData("0.1.14-dev", 0, 1, 14, true)]
    [InlineData("12.0.3", 12, 0, 3, false)]
    public void A_version_is_read_from_its_text(string text, int major, int minor, int patch, bool dev)
    {
        BuildVersion.TryParse(text, out var version).ShouldBeTrue();
        version.ShouldBe(new BuildVersion(major, minor, patch, dev));
        version.ToString().ShouldBe(text);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("v0.1.14")]
    [InlineData("0.1.14.0")]
    [InlineData("0.1")]
    [InlineData("0.1.14-DEV ")]
    [InlineData("0.1.14-DEV")]
    [InlineData("0.1.14 ")]
    [InlineData("0.1.14-beta")]
    [InlineData("0.-1.14")]
    [InlineData("0.+1.14")]
    [InlineData("0.1.x")]
    [InlineData("0..14")]
    [InlineData("0.1.99999999999")]
    [InlineData("0.1.014")]
    [InlineData("00.1.14")]
    [InlineData("0.01.14")]
    public void Text_that_is_not_a_version_is_none(string? text) =>
        BuildVersion.TryParse(text, out _).ShouldBeFalse();

    [Fact]
    public void Versions_are_ordered_by_their_numbers_and_a_development_build_follows_its_release()
    {
        string[] ordered = ["0.1.9", "0.1.10", "0.1.14", "0.1.14-dev", "0.1.15", "0.2.0", "1.0.0"];
        var versions = ordered.Select(Read).ToList();
        versions.OrderByDescending(v => v).Reverse().ShouldBe(versions);
    }

    [Fact]
    public void The_comparison_operators_follow_the_same_order()
    {
        var older = Read("0.1.14");
        var newer = Read("0.1.14-dev");
        var same = Read("0.1.14");

        (older < newer).ShouldBeTrue();
        (older <= newer).ShouldBeTrue();
        (newer > older).ShouldBeTrue();
        (newer >= older).ShouldBeTrue();
        (newer < older).ShouldBeFalse();
        (newer <= older).ShouldBeFalse();
        (older > newer).ShouldBeFalse();
        (older >= newer).ShouldBeFalse();
        (older <= same).ShouldBeTrue();
        (older >= same).ShouldBeTrue();
        (older < same).ShouldBeFalse();
        (older > same).ShouldBeFalse();
    }

    [Theory]
    [InlineData("GSMounts-0.1.14", "0.1.14")]
    [InlineData("gsmounts-0.1.14-dev", "0.1.14-dev")]
    public void A_folder_is_named_for_its_version(string folder, string version)
    {
        BuildVersion.TryFromFolderName(folder, out var read).ShouldBeTrue();
        read.ShouldBe(Read(version));
        read.FolderName.ShouldBe("GSMounts-" + version);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("GSMounts-0.1.14 - Copy")]
    [InlineData("0.1.14")]
    [InlineData("GSMounts-")]
    [InlineData("GSMounts0.1.14")]
    [InlineData("GSMounts-0.1.14-DEV")]
    [InlineData("GSMounts-0.1.014")]
    public void A_folder_named_otherwise_is_no_version_s(string? folder) =>
        BuildVersion.TryFromFolderName(folder, out _).ShouldBeFalse();

    [Fact]
    public void A_debug_build_is_the_development_version_of_its_number() =>
        BuildVersion.Of(new Version(0, 1, 14, 0), debugBuild: true).ToString().ShouldBe("0.1.14-dev");

    [Fact]
    public void A_release_build_is_the_version_of_its_number() =>
        BuildVersion.Of(new Version(0, 1, 14, 0), debugBuild: false).ToString().ShouldBe("0.1.14");

    [Fact]
    public void A_program_with_no_version_is_0_0_0() =>
        BuildVersion.Of(null, debugBuild: false).ToString().ShouldBe("0.0.0");

    private static BuildVersion Read(string text)
    {
        BuildVersion.TryParse(text, out var version).ShouldBeTrue();
        return version;
    }
}
