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
        ShouldHold(null, true);

        note.Set("earlier");
        note.Pending.ShouldBe("earlier");
        ShouldHold("earlier", true);
        // And setting a text has not dropped it.
        Note().Confirm();
        ShouldHold("one", true);
    }

    // The set may be in place, with settings that name another server.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void While_an_intention_is_not_settled_the_token_is_to_be_removed_if_it_says_so(bool removeToken)
    {
        var note = Note();

        note.Intend("one", removeToken, Hash);

        note.RemoveNtfyToken.ShouldBe(removeToken);
        ShouldHold(null, removeToken);
    }

    [Fact]
    public void Removing_the_token_leaves_an_intention_which_marks_it_again_once_confirmed()
    {
        var note = Note();
        note.Intend("one", true, Hash);

        note.TokenRemoved().ShouldBeTrue();

        ShouldHold(null, true);
        Note().Confirm();
        ShouldHold("one", true);
        // The mark is now a settled one, and goes.
        Note().TokenRemoved();
        ShouldHold("one", false);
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
        Note().CannotBeRead.ShouldBeFalse();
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

    private FileStream Hold() => new(NoteFile, FileMode.Open, FileAccess.Read, FileShare.None);

    [Fact]
    public void A_file_held_for_a_moment_is_waited_for()
    {
        Note().Set("one");
        using (var held = Hold()) new VersionChangeNote(_data.Path, held.Dispose).Pending.ShouldBe("one");

        // One that can be read and not replaced.
        var shared = new FileStream(NoteFile, FileMode.Open, FileAccess.Read, FileShare.Read);
        using (shared) new VersionChangeNote(_data.Path, shared.Dispose).Set("two").ShouldBeTrue();
        ShouldHold("two", false);
    }

    // What is in it is not known, and what has changed since is on the disk all the same.
    [Fact]
    public void What_changes_while_the_file_is_held_outlasts_a_stop_and_the_rest_of_it_stays()
    {
        Note().Intend("earlier", true, Hash);
        Note().Confirm();
        using (Hold())
        {
            VersionChangeNote Held() => new(_data.Path, () => { });
            Held().Intend("one", false, Hash).ShouldBeTrue();
            Held().Pending.ShouldBeNull();
            Held().Confirm().ShouldBeTrue();
            Held().Pending.ShouldBe("one");
            Held().RemoveNtfyToken.ShouldBeTrue(); // the file may say so, and does
            // Not to be told without what the file holds.
            Held().Confirm().ShouldBeFalse();
            Held().Abandon().ShouldBeFalse();
            Held().Settle(Hash).ShouldBeFalse();
        }

        ShouldHold("one", true);
        Directory.GetFiles(_data.Path).ShouldBe([NoteFile]); // all in the one file again
        Note().TokenRemoved();
        ShouldHold("one", false);
    }

    [Fact]
    public void The_text_and_the_mark_go_though_the_file_is_held_and_do_not_come_back()
    {
        Note().Intend("one", true, Hash);
        Note().Confirm();
        using (Hold())
        {
            var note = new VersionChangeNote(_data.Path, () => { });
            note.Clear().ShouldBeTrue();
            note.TokenRemoved().ShouldBeTrue();
            note.RemoveNtfyToken.ShouldBeFalse();
        }

        ShouldHold(null, false);
        Directory.GetFiles(_data.Path).ShouldBeEmpty();
    }

    // It can be read, and not replaced or deleted.
    [Fact]
    public void What_cannot_be_written_to_the_file_is_kept_beside_it_and_goes_into_it_later()
    {
        Note().Set("one");
        using (new FileStream(NoteFile, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var note = new VersionChangeNote(_data.Path, () => { });
            note.Clear().ShouldBeTrue();
            note.Pending.ShouldBeNull();
            new VersionChangeNote(_data.Path, () => { }).Pending.ShouldBeNull();
            note.Set("two").ShouldBeTrue();
            new VersionChangeNote(_data.Path, () => { }).Pending.ShouldBe("two");
        }

        ShouldHold("two", false);
        Directory.GetFiles(_data.Path).ShouldBe([NoteFile]);
    }

    [Theory]
    [InlineData("s1", "one", true)]
    [InlineData("s2", "earlier", false)]
    [InlineData(null, "earlier", false)]
    public void An_intention_with_a_stamp_is_settled_by_that_and_not_by_the_hash(string? live, string said, bool token)
    {
        var note = Note();
        note.HasStamp.ShouldBeFalse();
        note.Set("earlier");
        note.Intend("one", true, Hash, "s1");
        Note().HasStamp.ShouldBeTrue();

        Note().Settle(Hash, live).ShouldBeTrue();

        ShouldHold(said, token);
    }

    [Fact]
    public void Settings_put_aside_are_to_be_told_of_until_a_text_that_names_them_is_acknowledged()
    {
        var one = Directory.CreateDirectory(_data.File(".gsmounts-kept-1a")).FullName;
        var two = Directory.CreateDirectory(_data.File(".gsmounts-kept-2b")).FullName;
        VersionChangeNote.AsideUntold(_data.Path).ShouldBe([one, two]);
        var note = Note();

        note.Set("They are in .gsmounts-kept-1a.");
        note.Clear();
        VersionChangeNote.AsideUntold(_data.Path).ShouldBe([two]);

        note.Clear("And in .gsmounts-kept-2b.");
        VersionChangeNote.AsideUntold(_data.Path).ShouldBeEmpty();
        VersionChangeNote.AsideUntold(_data.File("none")).ShouldBeEmpty();
    }

    [Fact]
    public void While_the_file_is_held_the_token_is_to_be_removed_and_nothing_is_written_over_it()
    {
        Note().Set("one");
        Note().Intend("intended", false, Hash);
        var before = File.ReadAllBytes(NoteFile);
        VersionChangeNote note;
        using (Hold())
        {
            note = new VersionChangeNote(_data.Path, () => { });

            note.CannotBeRead.ShouldBeTrue();
            note.RemoveNtfyToken.ShouldBeTrue();
            note.Pending.ShouldBeNull();
            note.Settle(Hash).ShouldBeFalse();
            note.Settle(null).ShouldBeFalse();
        }
        File.ReadAllBytes(NoteFile).ShouldBe(before);

        // The same object finds it let go at its next call.
        note.RemoveNtfyToken.ShouldBeFalse();
        note.Pending.ShouldBe("one");
        note.CannotBeRead.ShouldBeFalse();
        note.Confirm().ShouldBeTrue();
        ShouldHold("intended", false);
    }

    [Fact]
    public void The_first_change_after_the_file_is_let_go_is_made_to_what_it_holds()
    {
        Note().Intend("one", true, Hash);
        Note().Confirm();
        VersionChangeNote note;
        using (Hold()) note = new VersionChangeNote(_data.Path, () => { });

        note.Clear().ShouldBeTrue();

        ShouldHold(null, true);
    }

    [Theory]
    [InlineData("version-change.json")]
    [InlineData("version-change.json.tmp")]
    public void A_write_that_failed_is_made_again_by_the_same_call(string inTheWay)
    {
        // The mark is there, and a folder then stands where a file has to go.
        Note().Intend("one", true, Hash);
        Note().Confirm();
        var note = new VersionChangeNote(_data.Path, () => { });
        var obstacle = _data.File(inTheWay);
        if (obstacle == NoteFile) File.Delete(NoteFile);
        Directory.CreateDirectory(obstacle);
        var other = Directory.CreateDirectory(_data.File("version-change.later.json.tmp")).FullName;

        note.TokenRemoved().ShouldBeFalse();
        note.TokenRemoved().ShouldBeFalse();
        if (obstacle != NoteFile) ShouldHold("one", true); // still so on the disk

        Directory.Delete(other);
        note.TokenRemoved().ShouldBeTrue(); // beside it
        ShouldHold("one", false);
        Directory.Delete(obstacle);
        note.TokenRemoved().ShouldBeTrue();
        ShouldHold("one", false);
        Directory.GetFiles(_data.Path).ShouldBe([NoteFile]);
    }

    [Fact]
    public void A_folder_where_the_file_goes_is_no_note_and_does_not_count_as_held()
    {
        Directory.CreateDirectory(NoteFile);

        Note().CannotBeRead.ShouldBeFalse();
        ShouldHold(null, false);
    }
}
