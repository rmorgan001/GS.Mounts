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
using System.Collections.Concurrent;

namespace GS.Mounts.LocalServer.Sessions;

/// <summary>One COM client's calls, as the watchdog reads them.</summary>
/// <param name="Client">The client's instance id.</param>
/// <param name="LastCallTicks">The clock timestamp of its last call, started or finished.</param>
/// <param name="InCall">A call of its is still running.</param>
/// <param name="Identity">The program it is, once known.</param>
/// <param name="Unreadable">Its program could not be found out.</param>
public readonly record struct ClientActivity(
    long Client, long LastCallTicks, bool InCall, ProcessIdentity? Identity = null, bool Unreadable = false);

/// <summary>
/// Which clients of one slot are connected, by instance id (spec section 11.6). The hardware is wanted while
/// there is at least one.
/// </summary>
public sealed class ConnectionRegistry
{
    private readonly HashSet<long> _clients = [];

    // The program behind each client, where it could be told as it connected. Kept apart from the calls, which are the
    // watchdog's and are forgotten with it: a program that has ended is dropped whatever the watchdog is set to.
    private readonly ConcurrentDictionary<long, ProcessIdentity> _programs = new();

    // What each COM client last did. Written on every call, so read and written without a lock.
    private readonly ConcurrentDictionary<long, Entry> _calls = new();
    private long _newest;
    private long _newestClient;
    private int _any;
    private volatile bool _enabled = true;

    private sealed class Entry
    {
        public long Last;
        public int InCall;
        public ProcessIdentity? Identity;
        public int Tried;
        public bool Unreadable;
        public int Reported;
    }

    private volatile bool _watchProcesses;

    /// <summary>The programs of the clients are found and watched (Rule 3).</summary>
    public bool WatchProcesses
    {
        get => _watchProcesses;
        set => _watchProcesses = value;
    }

    /// <summary>A COM client that has called and whose program has not been looked up yet.</summary>
    public bool NeedsIdentity(long client) =>
        _watchProcesses && Wanted(client) && _calls.TryGetValue(client, out var entry) && Volatile.Read(ref entry.Tried) == 0;

    /// <summary>The program a client turned out to be, or null if that could not be found out. Looked up once.</summary>
    public void SetIdentity(long client, ProcessIdentity? identity)
    {
        if (!_calls.TryGetValue(client, out var entry) || Interlocked.Exchange(ref entry.Tried, 1) != 0) return;
        Volatile.Write(ref entry.Unreadable, identity is null);
        Volatile.Write(ref entry.Identity, identity);
    }

    /// <summary>True once for a client whose program could not be found out: for whoever is to say so.</summary>
    public bool ReportUnreadable(long client) =>
        _calls.TryGetValue(client, out var entry) && Volatile.Read(ref entry.Unreadable)
        && Interlocked.Exchange(ref entry.Reported, 1) == 0;

    /// <summary>Drops what is known of a client's calls. It is still connected.</summary>
    public bool Forget(long client) => _calls.TryRemove(client, out _);

    /// <summary>
    /// Calls are recorded. Off for a slot whose watchdog is off: then nothing is kept. Turning it off forgets
    /// what was known.
    /// </summary>
    public bool Enabled
    {
        get => _enabled;
        set
        {
            _enabled = value;
            if (!value) Reset();
        }
    }

    /// <summary>A COM client has called since the mount was opened (or since <see cref="Reset"/>).</summary>
    public bool AnyCall => Volatile.Read(ref _any) != 0;

    /// <summary>The clock timestamp of the latest call by any client, or null.</summary>
    public long? NewestCall => AnyCall ? Volatile.Read(ref _newest) : null;

    /// <summary>The client that made the latest call, whether or not it is still here.</summary>
    public long NewestClient => Volatile.Read(ref _newestClient);

    /// <summary>A call by some client is running now.</summary>
    public bool AnyInCall => _calls.Values.Any(entry => Volatile.Read(ref entry.InCall) > 0);

    /// <summary>The clock timestamp of a client's last call, or null.</summary>
    public long? LastCall(long client) => _calls.TryGetValue(client, out var entry) ? Volatile.Read(ref entry.Last) : null;

    /// <summary>A call by the client is running now.</summary>
    public bool InCall(long client) => _calls.TryGetValue(client, out var entry) && Volatile.Read(ref entry.InCall) > 0;

    /// <summary>The clients that have called.</summary>
    public IReadOnlyList<ClientActivity> Snapshot() =>
        [.. _calls.Select(c => new ClientActivity(
            c.Key, Volatile.Read(ref c.Value.Last), Volatile.Read(ref c.Value.InCall) > 0,
            Volatile.Read(ref c.Value.Identity), Volatile.Read(ref c.Value.Unreadable)))];

    /// <summary>A client made a call. One write; no lock, and no allocation once the client is known.</summary>
    public void Touch(long client, long ticks)
    {
        if (!Wanted(client)) return;
        Stamp(client, Of(client), ticks);
    }

    /// <summary>A client's call begins.</summary>
    public void Enter(long client, long ticks)
    {
        if (!Wanted(client)) return;
        var entry = Of(client);
        Interlocked.Increment(ref entry.InCall);
        Stamp(client, entry, ticks);
    }

    /// <summary>A client's call is over, however it ended.</summary>
    public void Leave(long client, long ticks)
    {
        if (!Wanted(client) || !_calls.TryGetValue(client, out var entry)) return;
        Stamp(client, entry, ticks);
        Interlocked.Decrement(ref entry.InCall);
    }

    /// <summary>Forgets every call, as when the mount is opened again.</summary>
    public void Reset()
    {
        _calls.Clear();
        Volatile.Write(ref _any, 0);
        Volatile.Write(ref _newest, 0);
    }

    // Only a COM client, which has a positive instance id, is watched.
    private bool Wanted(long client) => client > 0 && _enabled;

    private Entry Of(long client) => _calls.TryGetValue(client, out var known) ? known : _calls.GetOrAdd(client, _ => new Entry());

    private void Stamp(long client, Entry entry, long ticks)
    {
        Volatile.Write(ref entry.Last, ticks);
        if (ticks > Volatile.Read(ref _newest))
        {
            Volatile.Write(ref _newest, ticks);
            Volatile.Write(ref _newestClient, client);
        }
        Volatile.Write(ref _any, 1);
    }

    public int Count
    {
        get { lock (_clients) return _clients.Count; }
    }

    /// <summary>Clients with a COM instance id.</summary>
    public int ComCount
    {
        get { lock (_clients) return _clients.Count(id => id > 0); }
    }

    /// <summary>A client other than this one is connected.</summary>
    public bool AnyBut(long client)
    {
        lock (_clients) return _clients.Any(id => id != client);
    }

    public bool Contains(long client)
    {
        lock (_clients) return _clients.Contains(client);
    }

    public void Add(long client, ProcessIdentity? program = null)
    {
        if (program is not null) _programs[client] = program;
        lock (_clients) _clients.Add(client);
    }

    /// <summary>The connected clients whose program is known.</summary>
    public IReadOnlyList<(long Client, ProcessIdentity Program)> Programs() =>
        [.. _programs.Where(p => Contains(p.Key)).Select(p => (p.Key, p.Value))];

    public void Remove(long client)
    {
        lock (_clients) _clients.Remove(client);
        _calls.TryRemove(client, out _);
        _programs.TryRemove(client, out _);
    }

    public void Clear()
    {
        lock (_clients) _clients.Clear();
        _programs.Clear();
        Reset();
    }
}
