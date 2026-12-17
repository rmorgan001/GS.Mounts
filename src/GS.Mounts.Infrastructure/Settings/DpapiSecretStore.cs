// Copyright(C) 2019-2026 Rob Morgan (robert.morgan.e@gmail.com). Licensed under the GNU GPL v3 or later.
using System.Security.Cryptography;
using System.Text.Json;
using GS.Mounts.Abstractions.Settings;

namespace GS.Mounts.Infrastructure.Settings;

/// <summary>
/// Secrets in <c>secrets.dat</c> beside the settings, encrypted by Windows for this user. Neither the settings export
/// nor a support snapshot reads it. With no folder they are kept in memory.
/// </summary>
public sealed class DpapiSecretStore : ISecretStore
{
    private const string FileName = "secrets.dat";

    private readonly Lock _gate = new();
    private readonly string? _path;
    private Dictionary<string, string> _secrets = [];

    /// <summary>The store of a data folder.</summary>
    public DpapiSecretStore(string? folder)
    {
        if (folder is null) return;
        _path = Path.Combine(folder, FileName);
        if (!File.Exists(_path)) return;
        // A file in use by something else for a moment is not a file that cannot be read: it is tried again.
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                var plain = ProtectedData.Unprotect(File.ReadAllBytes(_path), null, DataProtectionScope.CurrentUser);
                _secrets = JsonSerializer.Deserialize<Dictionary<string, string>>(plain) ?? [];
                return;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException && attempt < 11)
            {
                Thread.Sleep(100);
            }
            catch (Exception e) when (e is CryptographicException or IOException or UnauthorizedAccessException
                                          or JsonException)
            {
                Problem = "The saved passwords and tokens cannot be read on this computer; type them again";
                return;
            }
        }
    }

    /// <inheritdoc />
    public string? Problem { get; private set; }

    /// <inheritdoc />
    public IReadOnlyCollection<string> Names
    {
        get
        {
            lock (_gate) return [.. _secrets.Keys];
        }
    }

    /// <inheritdoc />
    public string? Get(string name)
    {
        lock (_gate) return _secrets.GetValueOrDefault(name);
    }

    /// <inheritdoc />
    public void Set(string name, string? value)
    {
        lock (_gate)
        {
            var next = new Dictionary<string, string>(_secrets);
            if (string.IsNullOrEmpty(value)) next.Remove(name);
            else next[name] = value;
            // Kept for this run even if the file cannot be written, which is then told to the caller. The problem of an
            // unreadable file stays: the secrets that were in it are still lost.
            _secrets = next;
            if (_path is null) return;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
                // What could not be read is not destroyed by the first secret typed again: it may be readable by
                // whoever can, or once whatever held it lets go.
                if (Problem is not null && File.Exists(_path) && !File.Exists(_path + ".unreadable"))
                    File.Copy(_path, _path + ".unreadable");
                var bytes = ProtectedData.Protect(
                    JsonSerializer.SerializeToUtf8Bytes(next), null, DataProtectionScope.CurrentUser);
                File.WriteAllBytes(_path + ".tmp", bytes);
                File.Move(_path + ".tmp", _path, overwrite: true);
            }
            catch
            {
                try
                {
                    File.Delete(_path + ".tmp");
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    // Left behind; nothing more can be done.
                }
                throw;
            }
        }
    }
}
