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
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using GS.Mounts.Abstractions.Settings;

namespace GS.Mounts.LocalServer.Web;

/// <summary>What entering a PIN came to.</summary>
public enum PinResult
{
    /// <summary>The PIN was right.</summary>
    Ok,

    /// <summary>The PIN was wrong.</summary>
    Wrong,

    /// <summary>Too many wrong PINs came from this address, and it is shut out for a while.</summary>
    LockedOut
}

/// <summary>
/// The three digits that guard the hand control pages from the network. They stop accidents and curious neighbours; they
/// are not strong security. A right PIN is answered with a cookie that is good for 30 days, signed with a key that is
/// made again whenever the PIN changes, so every phone is then asked again.
/// </summary>
public sealed class AccessPin(ISecretStore secrets, TimeProvider time, Action<string>? log = null) : GS.Mounts.WebUI.IPinStamp
{
    /// <summary>Wrong PINs from one address before it is shut out.</summary>
    public const int Attempts = 5;

    /// <summary>Wrong PINs from all addresses together, within one lockout time, before every address is shut out.</summary>
    public const int NetworkAttempts = 50;

    /// <summary>
    /// Wrong PINs from all addresses together within a day before no PIN is taken for a day, or until the PIN is
    /// typed again at the server: the guess too slow for the five-minute count. Phones already let in are not affected.
    /// </summary>
    public const int DayAttempts = 100;

    /// <summary>
    /// Wrong PINs from one address within a day before that address is shut out for a day, or until the PIN is typed
    /// again at the server: one device that keeps guessing shuts itself out long before it shuts out every phone.
    /// </summary>
    public const int AddressDayAttempts = 20;

    /// <summary>How long an address is shut out.</summary>
    public static readonly TimeSpan LockOut = TimeSpan.FromMinutes(5);

    /// <summary>How long a phone is remembered.</summary>
    public static readonly TimeSpan Remembered = TimeSpan.FromDays(30);

    /// <summary>The name of the cookie.</summary>
    public const string CookieName = "gs-hc";

    private readonly Lock _gate = new();
    private readonly Dictionary<string, (int Wrong, DateTimeOffset? Until)> _tries = [];
    private readonly Queue<DateTimeOffset> _wrongs = [];
    private DateTimeOffset? _networkUntil;
    private readonly Queue<DateTimeOffset> _today = [];
    private DateTimeOffset? _dayUntil;
    private readonly Dictionary<string, (Queue<DateTimeOffset> Wrong, DateTimeOffset? Until)> _addressDays = [];

    /// <inheritdoc />
    public string Stamp => Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(secrets.Get(SecretNames.AccessKey) ?? "")))[..16];

    /// <summary>Whether a PIN has been set.</summary>
    public bool IsSet => !string.IsNullOrEmpty(secrets.Get(SecretNames.AccessPin));

    /// <summary>The addresses that are shut out now.</summary>
    public IReadOnlyList<string> LockedOut
    {
        get
        {
            var now = time.GetUtcNow();
            lock (_gate)
            {
                return
                [
                    .. _tries.Where(t => t.Value.Until > now).Select(t => t.Key)
                        .Union(_addressDays.Where(d => d.Value.Until > now).Select(d => d.Key))
                ];
            }
        }
    }

    /// <summary>Whether no PIN is taken from any address now: too many wrong ones came from all of them together.</summary>
    public bool AllLockedOut
    {
        get
        {
            var now = time.GetUtcNow();
            lock (_gate) return _networkUntil > now || _dayUntil > now;
        }
    }

    /// <summary>Whether a PIN is three digits.</summary>
    public static bool IsValid(string? pin) => SettingsValidator.IsPin(pin);

    /// <summary>Sets the PIN, or clears it with null. Every phone that was let in is asked again.</summary>
    public void Set(string? pin)
    {
        if (pin is not null && !IsValid(pin)) throw new SettingsException("The PIN is three digits");
        // Two secrets, and the second may fail to be written. The new key goes first, and in clearing the PIN goes
        // first: what a failure then leaves is the old PIN with a new key, or no PIN, and never a PIN that has no key
        // or that the cookies of the PIN before it still answer for.
        if (pin is null)
        {
            secrets.Set(SecretNames.AccessPin, null);
            secrets.Set(SecretNames.AccessKey, null);
        }
        else
        {
            secrets.Set(SecretNames.AccessKey, Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));
            secrets.Set(SecretNames.AccessPin, pin);
        }
        lock (_gate)
        {
            _tries.Clear();
            _wrongs.Clear();
            _networkUntil = null;
            _today.Clear();
            _dayUntil = null;
            _addressDays.Clear();
        }
    }

    /// <summary>Checks a PIN that was entered at an address.</summary>
    public PinResult Enter(string address, string? pin)
    {
        var now = time.GetUtcNow();
        lock (_gate)
        {
            if (_networkUntil > now || _dayUntil > now) return PinResult.LockedOut;
            if (_addressDays.TryGetValue(address, out var own) && own.Until > now) return PinResult.LockedOut;
            var (wrong, until) = _tries.GetValueOrDefault(address);
            if (until > now) return PinResult.LockedOut;
            if (until is not null) wrong = 0;
            var right = secrets.Get(SecretNames.AccessPin);
            if (!string.IsNullOrEmpty(right) && pin is not null && CryptographicOperations.FixedTimeEquals(
                    Encoding.UTF8.GetBytes(pin), Encoding.UTF8.GetBytes(right)))
            {
                _tries.Remove(address);
                _addressDays.Remove(address);
                return PinResult.Ok;
            }
            wrong++;
            _tries[address] = (wrong, wrong >= Attempts ? now + LockOut : null);
            _wrongs.Enqueue(now);
            _today.Enqueue(now);
            while (_today.Count > 0 && now - _today.Peek() > TimeSpan.FromDays(1)) _today.Dequeue();
            if (_today.Count >= DayAttempts)
            {
                _dayUntil = now + TimeSpan.FromDays(1);
                _today.Clear();
                log?.Invoke($"Hand control: {DayAttempts} wrong PINs within a day; no PIN is taken for a day, or until the PIN is typed again in Server Settings");
                return PinResult.LockedOut;
            }
            // The address's own day: it is shut out long before its guesses alone could shut out every phone.
            var mine = _addressDays.GetValueOrDefault(address).Wrong ?? new Queue<DateTimeOffset>();
            mine.Enqueue(now);
            while (now - mine.Peek() > TimeSpan.FromDays(1)) mine.Dequeue();
            if (mine.Count >= AddressDayAttempts)
            {
                _addressDays[address] = ([], now + TimeSpan.FromDays(1));
                log?.Invoke($"Hand control: {address} entered {AddressDayAttempts} wrong PINs within a day and is shut out for a day, or until the PIN is typed again in Server Settings");
                return PinResult.LockedOut;
            }
            _addressDays[address] = (mine, null);
            // Addresses that have had a quiet day are forgotten.
            if (_addressDays.Count > 256)
            {
                foreach (var quiet in _addressDays.Where(d => !(d.Value.Until > now) && d.Value.Wrong.All(at => now - at > TimeSpan.FromDays(1))).Select(d => d.Key).ToList())
                    _addressDays.Remove(quiet);
            }
            while (_wrongs.Count > 0 && now - _wrongs.Peek() > LockOut) _wrongs.Dequeue();
            if (_wrongs.Count >= NetworkAttempts)
            {
                _networkUntil = now + LockOut;
                _wrongs.Clear();
                log?.Invoke($"Hand control: {NetworkAttempts} wrong PINs from many addresses; the network is shut out for {LockOut.TotalMinutes:0} minutes");
                return PinResult.LockedOut;
            }
            log?.Invoke(wrong >= Attempts
                ? $"Hand control: {address} entered {Attempts} wrong PINs and is shut out for {LockOut.TotalMinutes:0} minutes"
                : $"Hand control: {address} entered a wrong PIN");
            return wrong >= Attempts ? PinResult.LockedOut : PinResult.Wrong;
        }
    }

    /// <summary>A cookie for a phone that entered the right PIN.</summary>
    public string Cookie()
    {
        var expires = time.GetUtcNow().Add(Remembered).ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        if (Key() is { } key) return expires + "." + Sign(expires, key);
        // Nothing is signed with no key, which anyone could do as well: the cookie given lets nobody in.
        log?.Invoke(
            "Hand control: the PIN has no signing key, so no phone is let in; type the PIN again in Server Settings");
        return expires + "." + Sign(expires, RandomNumberGenerator.GetBytes(32));
    }

    /// <summary>Whether a cookie was made by this server, for the PIN as it is now, and has not run out.</summary>
    public bool Valid(string? cookie)
    {
        // A PIN left without its key (its secrets changed by hand, or half written) lets nobody in.
        if (!IsSet || cookie is null || Key() is not { } key) return false;
        var dot = cookie.IndexOf('.');
        if (dot < 1) return false;
        var expires = cookie[..dot];
        return long.TryParse(expires, NumberStyles.None, CultureInfo.InvariantCulture, out var at)
               && at > time.GetUtcNow().ToUnixTimeSeconds()
               && CryptographicOperations.FixedTimeEquals(
                   Encoding.ASCII.GetBytes(cookie[(dot + 1)..]), Encoding.ASCII.GetBytes(Sign(expires, key)));
    }

    // The key the cookies are signed with, or null when there is none.
    private byte[]? Key()
    {
        if (secrets.Get(SecretNames.AccessKey) is not { Length: > 0 } kept) return null;
        // A key that was damaged is no key: nobody is let in, and no request fails on it.
        var key = new byte[kept.Length];
        return Convert.TryFromBase64String(kept, key, out var length) && length > 0 ? key[..length] : null;
    }

    private static string Sign(string text, byte[] key) =>
        Convert.ToHexString(HMACSHA256.HashData(key, Encoding.ASCII.GetBytes(text)));
}
