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
using GS.Mounts.Infrastructure.Tests.Fakes;
using Shouldly;

namespace GS.Mounts.Infrastructure.Tests;

/// <summary>What is still to be said of a change of version, kept in a file.</summary>
public sealed class VersionChangeNoteTests : IDisposable
{
    private const string Hash = "00AB";

    private readonly TempDirectory _data = new();

    public void Dispose() => _data.Dispose();

    private VersionChangeNote Note() => new(_data.Path);

    private string NoteFile => _data.File("version-change.json");

    // As a new object reads it, which is what outlasts a stop.
    private void ShouldHold(string? message, bool removeToken)
    {
        var note = Note();
        note.Pending.ShouldBe(message);
        note.RemoveNtfyToken.ShouldBe(removeToken);
    }

    [Fact]
    public void A_second_object_reads_what_the_first_wrote()
    {
        ShouldHold(null, false);
        var note = Note();
        note.Intend("one", true, Hash).ShouldBeTrue();
        note.Confirm().ShouldBeTrue();

        note.Pending.ShouldBe("one");
        note.RemoveNtfyToken.ShouldBeTrue();
        ShouldHold("one", true);
        Directory.GetFiles(_data.Path).ShouldBe([NoteFile]); // nothing is left of writing it
    }

    [Fact]
    public void A_second_text_replaces_the_first()
    {
        Note().Set("one");
        Note().Set("two");

        ShouldHold("two", false);
    }

    [Fact]
    public void The_mark_for_the_token_outlasts_the_text_and_goes_when_the_token_is_removed()
    {
        var note = Note();
        note.Intend("one", true, Hash);
        note.Confirm();

        note.Clear().ShouldBeTrue();
        ShouldHold(null, true);
        // A later change to the same server does not take the mark away: the token is still there.
        note.Intend("two", false, Hash);
        note.Confirm();
        ShouldHold("two", true);

        note.TokenRemoved().ShouldBeTrue();
        ShouldHold("two", false);
        note.Clear();
        ShouldHold(null, false);
        File.Exists(NoteFile).ShouldBeFalse();
    }

    [Fact]
    public void An_intention_is_not_shown_and_leaves_an_earlier_text_showing()
    {
        var note = Note();
        note.Intend("one", true, Hash);
        note.Pending.ShouldBeNull();
        note.RemoveNtfyToken.ShouldBeFalse();
        ShouldHold(null, false);

        note.Set("earlier");
        note.Pending.ShouldBe("earlier");
        ShouldHold("earlier", false);
        // And setting a text has not dropped it.
        Note().Confirm();
        ShouldHold("one", true);
    }

    [Fact]
    public void An_intention_abandoned_leaves_the_note_as_it_was()
    {
        var note = Note();
        note.Set("earlier");
        var before = File.ReadAllText(NoteFile);
        note.Intend("one", true, Hash);

        Note().Abandon().ShouldBeTrue();

        File.ReadAllText(NoteFile).ShouldBe(before);
        ShouldHold("earlier", false);
        Note().Confirm(); // nothing is left to confirm
        ShouldHold("earlier", false);
    }

    [Theory]
    [InlineData("00AB", true)]
    [InlineData("00ab", true)]
    [InlineData("00AC", false)]
    [InlineData(null, false)]
    public void An_intention_is_settled_by_the_live_settings(string? live, bool made)
    {
        var note = Note();
        note.Set("earlier");
        note.Intend("one", true, Hash);

        Note().Settle(live).ShouldBeTrue();

        ShouldHold(made ? "one" : "earlier", made);
        Note().Settle(Hash); // and once only
        ShouldHold(made ? "one" : "earlier", made);
    }

    [Theory]
    [InlineData("")]
    [InlineData("{ torn")]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("""{ "message": 7 }""")]
    [InlineData("""{ "intended": {} }""")]
    public void A_file_that_cannot_be_read_is_no_note_and_is_written_over(string content)
    {
        File.WriteAllText(NoteFile, content);
        ShouldHold(null, false);
        Note().Settle(null).ShouldBeTrue();
        ShouldHold(null, false);

        Note().Set("one").ShouldBeTrue();

        ShouldHold("one", false);
    }

    [Fact]
    public void With_no_folder_nothing_is_held_and_nothing_is_written()
    {
        var note = new VersionChangeNote(null);

        note.Set("one").ShouldBeTrue();
        note.Intend("two", true, Hash).ShouldBeTrue();
        note.Confirm().ShouldBeTrue();

        note.Pending.ShouldBeNull();
        note.RemoveNtfyToken.ShouldBeFalse();
    }

    [Fact]
    public void A_file_held_for_a_moment_is_waited_for_and_one_held_for_good_is_reported()
    {
        Note().Set("one");
        var held = new FileStream(NoteFile, FileMode.Open, FileAccess.Read, FileShare.None);
        using (held)
        {
            var note = new VersionChangeNote(_data.Path, () => { });
            note.Pending.ShouldBeNull();
            note.Set("two").ShouldBeFalse();
            note.Pending.ShouldBe("two"); // held all the same

            // Let go in the pause before another try.
            new VersionChangeNote(_data.Path, held.Dispose).Pending.ShouldBe("one");
        }

        held = new FileStream(NoteFile, FileMode.Open, FileAccess.Read, FileShare.Read);
        using (held) new VersionChangeNote(_data.Path, held.Dispose).Set("three").ShouldBeTrue();
        ShouldHold("three", false);
    }
}
