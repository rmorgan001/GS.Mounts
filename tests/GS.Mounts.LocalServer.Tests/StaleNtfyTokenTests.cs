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
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Infrastructure.Support;
using GS.Mounts.LocalServer.Hosting;
using GS.Mounts.LocalServer.Web;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The saved ntfy token goes when the settings put in place name another server.</summary>
public sealed class StaleNtfyTokenTests : IDisposable
{
    private sealed class Secrets : ISecretStore
    {
        private readonly Dictionary<string, string> _all = new()
        {
            [SecretNames.NtfyToken] = "tk_old", ["other"] = "x"
        };

        public int Touched { get; private set; }
        public bool Refuses { get; set; }
        public string? Broken { get; init; }

        public string? Get(string name)
        {
            Touched++;
            return Broken is null ? _all.GetValueOrDefault(name) : null;
        }

        public void Set(string name, string? value)
        {
            Touched++;
            if (Refuses) throw new IOException("held");
            if (value is null) _all.Remove(name);
            else _all[name] = value;
        }

        public IReadOnlyCollection<string> Names
        {
            get
            {
                Touched++;
                return Broken is null ? [.. _all.Keys] : [];
            }
        }

        public string? Problem => Broken;
    }

    private static readonly VersionChangeResult Changed = new(VersionChangeKind.PutBack, NtfyServerChanged: true);

    private readonly string _folder = Directory.CreateDirectory(
        Path.Combine(Path.GetTempPath(), "gsm-token-" + Guid.NewGuid().ToString("N"))).FullName;
    private readonly List<string> _warnings = [];

    public void Dispose() => FolderCleanUp.Delete(_folder);

    private VersionChangeNote Marked()
    {
        var note = new VersionChangeNote(_folder);
        note.Intend("said", true, "00");
        note.Confirm();
        note.RemoveNtfyToken.ShouldBeTrue();
        return note;
    }

    // As the next start reads it.
    private bool StillMarked => new VersionChangeNote(_folder).RemoveNtfyToken;

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void The_token_is_removed_if_either_the_change_or_the_note_says_so(bool change, bool mark)
    {
        var note = mark ? Marked() : new VersionChangeNote(_folder);
        var secrets = new Secrets();

        StaleNtfyToken.Remove(change ? Changed : VersionChangeResult.Nothing, note, secrets, _warnings.Add);

        secrets.Names.ShouldBe(["other"]);
        StillMarked.ShouldBeFalse();
        note.Pending.ShouldBe(mark ? "said" : null);
        _warnings.ShouldHaveSingleItem().ShouldContain("was removed");

        // With none left there is nothing to say.
        StaleNtfyToken.Remove(Changed, note, secrets, _warnings.Add);
        _warnings.Count.ShouldBe(1);
    }

    // With the one file held, that the mark is cleared is kept beside it.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_mark_that_cannot_be_cleared_after_the_token_is_removed_is_warned_of(bool neither)
    {
        var note = Marked();
        if (neither) NothingBesideIt();

        using (Held())
            StaleNtfyToken.Remove(VersionChangeResult.Nothing, note, new Secrets(), _warnings.Add);

        _warnings.Count.ShouldBe(neither ? 2 : 1);
        if (neither) _warnings[1].ShouldContain(VersionChangeNote.Name);
        StillMarked.ShouldBe(neither);
    }

    // A folder is where the second file is written.
    private void NothingBesideIt() =>
        Directory.CreateDirectory(Path.Combine(_folder, "version-change.later.json.tmp"));

    // It can be read, and not replaced or deleted.
    private FileStream Held() => new(
        Path.Combine(_folder, VersionChangeNote.Name), FileMode.Open, FileAccess.Read, FileShare.Read);

    [Fact]
    public void A_token_the_user_saves_is_not_removed_at_the_next_start()
    {
        using var h = new SessionHarness();
        var note = Marked();
        var secrets = new Secrets();
        var setup = new PhoneSetup(h.Settings, secrets, [], _ => new PhoneStatus(null, null),
            tokenSaved: () => StaleNtfyToken.Saved(note, _warnings.Add));

        // Something else saved says nothing of the token.
        setup.Save(setup.Get(), new Dictionary<string, string?> { ["other"] = "y" });
        StillMarked.ShouldBeTrue();
        setup.Save(setup.Get(), new Dictionary<string, string?> { [SecretNames.NtfyToken] = "tk_new" });

        StillMarked.ShouldBeFalse();
        StaleNtfyToken.Remove(VersionChangeResult.Nothing, new VersionChangeNote(_folder), secrets, _warnings.Add);
        secrets.Get(SecretNames.NtfyToken).ShouldBe("tk_new");
        _warnings.ShouldBeEmpty();
        note.Pending.ShouldBe("said");
    }

    [Fact]
    public void A_token_saved_while_the_note_is_held_is_warned_of()
    {
        var note = Marked();
        NothingBesideIt();

        using (Held()) StaleNtfyToken.Saved(note, _warnings.Add);

        _warnings.ShouldHaveSingleItem().ShouldContain(VersionChangeNote.Name);
    }

    [Fact]
    public void With_neither_the_store_is_not_touched()
    {
        var secrets = new Secrets();

        StaleNtfyToken.Remove(
            VersionChangeResult.Nothing, new VersionChangeNote(_folder), secrets, _warnings.Add);

        secrets.Touched.ShouldBe(0);
        secrets.Get(SecretNames.NtfyToken).ShouldBe("tk_old");
        _warnings.ShouldBeEmpty();
    }

    [Fact]
    public void A_store_that_refuses_leaves_the_mark_for_the_next_start_and_is_warned_of()
    {
        var note = Marked();
        var secrets = new Secrets { Refuses = true };

        StaleNtfyToken.Remove(Changed, note, secrets, _warnings.Add);

        _warnings.ShouldHaveSingleItem().ShouldContain("held");
        StillMarked.ShouldBeTrue();

        secrets.Refuses = false;
        StaleNtfyToken.Remove(VersionChangeResult.Nothing, new VersionChangeNote(_folder), secrets, _warnings.Add);
        secrets.Names.ShouldBe(["other"]);
        StillMarked.ShouldBeFalse();
    }

    // Writing to a store that cannot be read would lose every other secret in it.
    [Fact]
    public void A_store_that_cannot_be_read_is_not_written_and_the_mark_stays()
    {
        var note = Marked();
        var secrets = new Secrets { Broken = "cannot be read", Refuses = true };

        StaleNtfyToken.Remove(Changed, note, secrets, _warnings.Add);

        _warnings.ShouldHaveSingleItem().ShouldContain("cannot be read");
        StillMarked.ShouldBeTrue();
    }
}
