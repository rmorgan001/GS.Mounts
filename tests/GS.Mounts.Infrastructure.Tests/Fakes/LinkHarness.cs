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
using System.Text;
using GS.Mounts.Abstractions.Link;
using GS.Mounts.Core.Domain;
using GS.Mounts.Infrastructure.Link;
using Shouldly;

namespace GS.Mounts.Infrastructure.Tests.Fakes;

/// <summary>A started link over a scripted transport.</summary>
public sealed class LinkHarness : IDisposable
{
    private long _seq;

    public LinkHarness(MountLinkOptions? options = null, bool start = true)
    {
        Transport = new ScriptedTransport(Clock);
        Link = new MountLink(1, Transport, Clock, Log, new TransportClaims(), options);
        Link.StateChanged += (_, state) => States.Enqueue(state);
        if (start) Link.Start();
    }

    public FakeClock Clock { get; } = new();
    public ScriptedTransport Transport { get; }
    public RecordingLog Log { get; } = new();
    public MountLink Link { get; }
    public ConcurrentQueue<LinkState> States { get; } = new();

    public MountRequest Request(
        string payload, RequestKind kind = RequestKind.Query, int retries = 0, int? length = 6,
        Lane lane = Lane.Normal, bool echo = false, string? allowed = "0123456789ABCDEF") =>
        new(Interlocked.Increment(ref _seq), lane, Encoding.ASCII.GetBytes(payload),
            new ResponseSpec("=!"u8.ToArray(), (byte)'\r', length, allowed, (byte)'!', echo),
            new RetryPolicy(retries), TimeSpan.FromMilliseconds(100), TimeSpan.FromMilliseconds(20), kind);

    public MountResponse Send(MountRequest request)
    {
        Link.Submit(request);
        return Result(request);
    }

    // The limit is for a test that has failed: long, so that a busy computer is not taken for one.
    public static MountResponse Result(MountRequest request)
    {
        request.Done.Task.Wait(TimeSpan.FromSeconds(30)).ShouldBeTrue($"request {request.Seq} did not complete");
        return request.Done.Task.Result;
    }

    public static string Text(MountResponse response) => Encoding.ASCII.GetString(response.Data);

    public void Dispose()
    {
        Link.Dispose();
        Transport.Problems.ShouldBeEmpty();
    }
}

public sealed class RecordingLog : ILinkLog
{
    private readonly ConcurrentQueue<LinkLogEntry> _entries = new();
    public IReadOnlyList<LinkLogEntry> Entries => [.. _entries];
    public void Add(in LinkLogEntry entry) => _entries.Enqueue(entry);
}