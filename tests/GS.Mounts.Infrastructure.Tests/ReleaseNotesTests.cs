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
using GS.Mounts.Abstractions.Updates;
using Shouldly;

namespace GS.Mounts.Infrastructure.Tests;

/// <summary>A release's notes, made plain text for the popover (docs/specs/update-check.md).</summary>
public sealed class ReleaseNotesTests
{
    [Fact]
    public void Markdown_is_stripped_to_plain_text()
    {
        var notes = "## Changes\n\n- **Fixed** the `park` button ([#12](https://example.com/12))\n* Added _a_ thing\n\n> quoted";

        var (text, more) = ReleaseNotes.Plain(notes);

        text.ShouldBe("Changes\n• Fixed the park button (#12)\n• Added a thing\nquoted");
        more.ShouldBeFalse();
    }

    [Fact]
    public void Only_the_first_ten_lines_are_kept_and_more_is_said_of_the_rest()
    {
        var notes = string.Join("\n", Enumerable.Range(1, 14).Select(i => $"line {i}"));

        var (text, more) = ReleaseNotes.Plain(notes);

        text.Split('\n').Length.ShouldBe(10);
        text.ShouldEndWith("line 10");
        more.ShouldBeTrue();
        ReleaseNotes.Plain(notes, lines: 20).Text.ShouldContain("line 14");
    }

    [Fact]
    public void Markup_in_the_notes_stays_as_text_and_is_never_taken_out_or_run()
    {
        var (text, _) = ReleaseNotes.Plain("<script>alert(1)</script>\r\n- fixed");

        text.ShouldBe("<script>alert(1)</script>\n• fixed");
    }

    [Fact]
    public void Nothing_is_plain_nothing()
    {
        ReleaseNotes.Plain("").Text.ShouldBe("");
        ReleaseNotes.Plain(null).More.ShouldBeFalse();
    }
}
