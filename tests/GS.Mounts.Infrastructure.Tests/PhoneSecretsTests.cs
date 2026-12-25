// Copyright(C) 2019-2026 Rob Morgan (robert.morgan.e@gmail.com). Licensed under the GNU GPL v3 or later.
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Infrastructure.Settings;
using GS.Mounts.Infrastructure.Support;
using GS.Mounts.Infrastructure.Tests.Fakes;
using Shouldly;

namespace GS.Mounts.Infrastructure.Tests;

/// <summary>Where the phone alerts' tokens are kept (docs/specs/phone-alerts.md).</summary>
public sealed class PhoneSecretsTests : IDisposable
{
    private const string Token = "tk_do_not_leak_this";

    private readonly TempDirectory _folder = new();

    public void Dispose() => _folder.Dispose();

    private string Folder => _folder.File("data");

    private DpapiSecretStore Store() => new(Folder);

    [Fact]
    public void A_secret_is_read_back_by_a_new_store()
    {
        Store().Set(SecretNames.NtfyToken, Token);

        var read = Store();

        read.Get(SecretNames.NtfyToken).ShouldBe(Token);
        read.Names.ShouldBe([SecretNames.NtfyToken]);
        read.Problem.ShouldBeNull();
        read.Set(SecretNames.NtfyToken, "");
        Store().Names.ShouldBeEmpty();
    }

    [Fact]
    public void The_file_does_not_hold_the_secret_as_text()
    {
        Store().Set(SecretNames.NtfyToken, Token);

        File.ReadAllText(Path.Combine(Folder, "secrets.dat")).ShouldNotContain(Token);
    }

    [Fact]
    public void An_unreadable_file_is_a_problem_and_can_be_written_over()
    {
        Directory.CreateDirectory(Folder);
        File.WriteAllBytes(Path.Combine(Folder, "secrets.dat"), [1, 2, 3, 4]);
        var store = Store();

        store.Problem.ShouldNotBeNull();
        store.Get(SecretNames.NtfyToken).ShouldBeNull();
        store.Set(SecretNames.NtfyToken, Token);

        Store().Get(SecretNames.NtfyToken).ShouldBe(Token);
    }

    [Fact]
    public void An_unreadable_file_is_kept_aside_when_it_is_written_over()
    {
        Directory.CreateDirectory(Folder);
        File.WriteAllBytes(Path.Combine(Folder, "secrets.dat"), [1, 2, 3, 4]);

        Store().Set(SecretNames.NtfyToken, Token);

        File.ReadAllBytes(Path.Combine(Folder, "secrets.dat.unreadable")).ShouldBe([1, 2, 3, 4]);
    }

    // The file is let go when the store is seen to wait for it, not after a time. The store waits about a second: a
    // computer too busy to let go within that is given another go, which a file given up at once never passes.
    [Fact]
    public void A_file_that_is_busy_for_a_moment_is_read_not_taken_for_lost()
    {
        Store().Set(SecretNames.NtfyToken, Token);
        var path = Path.Combine(Folder, "secrets.dat");
        DpapiSecretStore? read = null;
        for (var go = 1; go <= HeldFile.Goes && read is null; go++)
        {
            var store = HeldFile.LetGoOnceWaitedFor(path, FileShare.None, Store);
            if (store.Problem is null) read = store;
        }

        read.ShouldNotBeNull("the file was taken for lost each time");
        read.Get(SecretNames.NtfyToken).ShouldBe(Token);
    }

    [Fact]
    public void The_problem_stays_after_one_secret_is_typed_again()
    {
        Directory.CreateDirectory(Folder);
        File.WriteAllBytes(Path.Combine(Folder, "secrets.dat"), [1, 2, 3, 4]);
        var store = Store();

        store.Set(SecretNames.NtfyToken, Token);

        store.Problem.ShouldNotBeNull("the other secrets are still lost");
    }

    [Fact]
    public void A_file_that_cannot_be_replaced_still_keeps_the_secret_for_this_run()
    {
        Directory.CreateDirectory(Path.Combine(Folder, "secrets.dat"));
        var store = Store();

        Should.Throw<UnauthorizedAccessException>(() => store.Set(SecretNames.NtfyToken, Token));

        store.Get(SecretNames.NtfyToken).ShouldBe(Token);
        File.Exists(Path.Combine(Folder, "secrets.dat.tmp")).ShouldBeFalse();
    }

    [Fact]
    public void An_imported_file_naming_another_ntfy_server_drops_the_saved_token()
    {
        var settings = new SettingsService(Folder);
        var secrets = Store();
        secrets.Set(SecretNames.NtfyToken, Token);
        var files = new SettingsFiles(settings, [], _ => false, null, [], secrets);
        var same = files.ExportServer();
        files.ImportServer(same);
        secrets.Get(SecretNames.NtfyToken).ShouldBe(Token, "the same server keeps it");
        var other = same.Replace("https://ntfy.sh", "https://ntfy.example.org");

        files.ImportServer(other);

        settings.Server.PhoneAlerts.Ntfy.Server.ShouldBe("https://ntfy.example.org");
        secrets.Get(SecretNames.NtfyToken).ShouldBeNull();
    }

    [Fact]
    public void An_imported_file_s_other_server_is_never_saved_while_the_old_token_is()
    {
        var settings = new SettingsService(Folder);
        var secrets = Store();
        secrets.Set(SecretNames.NtfyToken, Token);
        var files = new SettingsFiles(settings, [], _ => false, null, [], secrets);
        // What a message sent at that moment would carry, and where to.
        var seen = new List<(string Server, string? Token)>();
        settings.ServerChanged += (_, _) =>
            seen.Add((settings.Server.PhoneAlerts.Ntfy.Server, secrets.Get(SecretNames.NtfyToken)));

        files.ImportServer(files.ExportServer().Replace("https://ntfy.sh", "https://ntfy.example.org"));

        seen.ShouldNotBeEmpty();
        seen.ShouldNotContain(("https://ntfy.example.org", Token));
    }

    [Fact]
    public void An_imported_file_that_is_refused_leaves_the_token()
    {
        var settings = new SettingsService(Folder);
        var secrets = Store();
        secrets.Set(SecretNames.NtfyToken, Token);
        var files = new SettingsFiles(settings, [], _ => false, null, [], secrets);

        Should.Throw<SettingsException>(() =>
            files.ImportServer(files.ExportServer().Replace("https://ntfy.sh", "not an address")));

        secrets.Get(SecretNames.NtfyToken).ShouldBe(Token);
    }

    [Fact]
    public void With_no_folder_secrets_are_kept_in_memory()
    {
        var store = new DpapiSecretStore(null);

        store.Set(SecretNames.NtfyToken, Token);

        store.Get(SecretNames.NtfyToken).ShouldBe(Token);
    }

    [Fact]
    public void Secrets_are_in_neither_export_nor_snapshot()
    {
        var settings = new SettingsService(Folder);
        settings.UpdateServer(settings.Server with { PhoneAlerts = new PhoneAlertSettings { On = true } });
        Store().Set(SecretNames.WebhookUrl, Token);
        var files = new SettingsFiles(settings, [], _ => false, null, []);
        using var snapshots = new SnapshotService(
            Folder, _folder.File("documents"), new SnapshotEnvironment("1", "w", "n", () => null), (_, _) => { });

        files.ExportServer().ShouldNotContain(Token);
        snapshots.Take("test").ShouldNotBeNull();

        var copied = Directory.GetFiles(_folder.File("documents"), "*", SearchOption.AllDirectories);
        copied.ShouldNotBeEmpty();
        copied.ShouldAllBe(f => Path.GetFileName(f) != "secrets.dat" && !File.ReadAllText(f).Contains(Token));
    }
}
