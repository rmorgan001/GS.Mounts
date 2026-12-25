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
using System.Text;
using GS.Mounts.Abstractions.Link;

namespace GS.Mounts.Infrastructure.Tests.Fakes;

/// <summary>
/// Replays expected writes and their replies (spec section 17). Time passes only inside <see cref="Read"/>,
/// which advances the fake clock to the next reply or by the whole timeout.
/// </summary>
public sealed class ScriptedTransport(FakeClock clock, string? exclusiveKey = null) : ITransport
{
    private sealed record Step(string Expected, (TimeSpan After, string Bytes)[] Replies)
    {
        public ManualResetEventSlim? Gate { get; init; }
        public Exception? Fault { get; init; }
    }

    private readonly Lock _gate = new();
    private readonly Queue<Step> _script = new();
    private readonly List<(long Due, byte[] Bytes)> _incoming = [];
    private readonly List<string> _written = [];
    private readonly List<string> _problems = [];

    public bool IsOpen { get; private set; }
    public string Description => "scripted";
    public string? ExclusiveKey { get; } = exclusiveKey;
    public int Opens { get; private set; }
    public int Closes { get; private set; }
    public Exception? OpenFault { get; set; }

    public IReadOnlyList<string> Written { get { lock (_gate) return [.. _written]; } }
    public IReadOnlyList<string> Problems { get { lock (_gate) return [.. _problems]; } }

    /// <summary>The next write must be <paramref name="expected"/>; each reply arrives that long after it.</summary>
    public void Expect(string expected, params (double AfterMs, string Bytes)[] replies)
    {
        lock (_gate) _script.Enqueue(new Step(expected, Convert(replies)));
    }

    /// <summary>As <see cref="Expect"/>, but the write blocks until the returned gate is set.</summary>
    public ManualResetEventSlim ExpectHeld(string expected, params (double AfterMs, string Bytes)[] replies)
    {
        var hold = new ManualResetEventSlim();
        lock (_gate) _script.Enqueue(new Step(expected, Convert(replies)) { Gate = hold });
        return hold;
    }

    public void ExpectFault(string expected, Exception fault)
    {
        lock (_gate) _script.Enqueue(new Step(expected, []) { Fault = fault });
    }

    /// <summary>Bytes that nobody asked for, arriving after a delay.</summary>
    public void Inject(double afterMs, string bytes)
    {
        lock (_gate) _incoming.Add((clock.After(TimeSpan.FromMilliseconds(afterMs)), Encoding.ASCII.GetBytes(bytes)));
    }

    public void Open()
    {
        if (OpenFault is not null) throw OpenFault;
        Opens++;
        IsOpen = true;
    }

    public void Close()
    {
        Closes++;
        IsOpen = false;
        lock (_gate) _incoming.Clear();
    }

    public void Write(ReadOnlySpan<byte> data)
    {
        var text = Encoding.ASCII.GetString(data);
        Step? step;
        lock (_gate)
        {
            _written.Add(text);
            if (!_script.TryDequeue(out step)) _problems.Add($"unexpected write {text}");
            else if (step.Expected != text) _problems.Add($"expected {step.Expected} but got {text}");
        }
        if (step is null) return;
        // Every test opens its gate: the limit only ends a test that has failed, and a busy computer is given time.
        if (step.Gate is not null && !step.Gate.Wait(TimeSpan.FromSeconds(30))) throw new TimeoutException("gate");
        if (step.Fault is not null) throw step.Fault;
        foreach (var (after, bytes) in step.Replies) Inject(after.TotalMilliseconds, Encoding.ASCII.GetString(Encoding.ASCII.GetBytes(bytes)));
    }

    public int BytesToRead
    {
        get
        {
            var now = clock.GetTimestamp();
            lock (_gate) return _incoming.Where(i => i.Due <= now).Sum(i => i.Bytes.Length);
        }
    }

    public int Read(Span<byte> buffer, TimeSpan timeout)
    {
        var now = clock.GetTimestamp();
        var limit = clock.After(timeout);
        lock (_gate)
        {
            var next = _incoming.Select((item, index) => (item, index)).OrderBy(x => x.item.Due).FirstOrDefault();
            if (next.item.Bytes is null || next.item.Due > limit)
            {
                clock.Advance(timeout);
                return 0;
            }
            if (next.item.Due > now) clock.Advance(clock.GetElapsedTime(now, next.item.Due));
            var count = Math.Min(buffer.Length, next.item.Bytes.Length);
            next.item.Bytes.AsSpan(0, count).CopyTo(buffer);
            if (count == next.item.Bytes.Length) _incoming.RemoveAt(next.index);
            else _incoming[next.index] = (next.item.Due, next.item.Bytes[count..]);
            return count;
        }
    }

    public void DiscardInput()
    {
        var now = clock.GetTimestamp();
        lock (_gate) _incoming.RemoveAll(i => i.Due <= now);
    }

    public void Dispose() => Close();

    private static (TimeSpan, string)[] Convert((double AfterMs, string Bytes)[] replies) =>
        replies.Select(r => (TimeSpan.FromMilliseconds(r.AfterMs), r.Bytes)).ToArray();
}