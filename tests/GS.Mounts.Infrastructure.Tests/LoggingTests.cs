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
using System.Text.RegularExpressions;
using GS.Mounts.Abstractions.Link;
using GS.Mounts.Infrastructure.Link;
using GS.Mounts.Infrastructure.Logging;
using GS.Mounts.Infrastructure.Tests.Fakes;
using Microsoft.Extensions.Logging;
using Serilog.Events;
using Shouldly;

namespace GS.Mounts.Infrastructure.Tests;

/// <summary>Logging (spec sections 6 and 14.2).</summary>
public sealed class LoggingTests
{
    private sealed class Capture : ILoggerProvider, ILogger
    {
        public ConcurrentQueue<(string Category, LogLevel Level, string Text, int Thread)> Lines { get; } = new();
        private string _category = "";
        public ILogger CreateLogger(string categoryName) { _category = categoryName; return this; }
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) =>
            Lines.Enqueue((_category, logLevel, formatter(state, exception), Environment.CurrentManagedThreadId));
        public void Dispose() { }
    }

    private static LinkLogEntry Entry(LinkEvent kind, RequestKind request = RequestKind.Query,
        ReplyStatus status = ReplyStatus.Ok) =>
        new(2, kind, 18234, request, status, 0, TimeSpan.FromMilliseconds(3.25), ":j1\r"u8.ToArray());

    private static List<(string Category, LogLevel Level, string Text, int Thread)> Write(
        bool logPolls, params LinkLogEntry[] entries)
    {
        var capture = new Capture();
        using var factory = LoggerFactory.Create(b => b.SetMinimumLevel(LogLevel.Trace).AddProvider(capture));
        using (var log = new HotPathLog(factory, new FakeClock(), logPolls))
            foreach (var entry in entries) log.Add(entry);
        return [.. capture.Lines];
    }

    [Fact]
    public void A_record_is_written_on_another_thread_with_bytes_time_and_sequence()
    {
        var line = Write(false, Entry(LinkEvent.Completed)).ShouldHaveSingleItem();

        line.Thread.ShouldNotBe(Environment.CurrentManagedThreadId);
        line.Category.ShouldBe("GS.Mounts.Infrastructure.Link.MountLink");
        line.Level.ShouldBe(LogLevel.Debug);
        line.Text.ShouldContain("slot 2");
        line.Text.ShouldContain("#18234");
        line.Text.ShouldContain("3A 6A 31 0D");
        line.Text.ShouldContain(":j1.");
        line.Text.ShouldContain("3.250 ms");
        Regex.IsMatch(line.Text, @"\d\d:\d\d:\d\d\.\d{6}").ShouldBeTrue(line.Text);
    }

    [Fact]
    public void Successful_polls_are_left_out_unless_enabled()
    {
        var polls = new[]
        {
            Entry(LinkEvent.Sent, RequestKind.Poll),
            Entry(LinkEvent.Completed, RequestKind.Poll),
            Entry(LinkEvent.Completed, RequestKind.Poll, ReplyStatus.NoReply)
        };

        Write(false, polls).ShouldHaveSingleItem().Level.ShouldBe(LogLevel.Warning);
        Write(true, polls).Count.ShouldBe(3);
    }

    [Theory]
    [InlineData(LinkEvent.LateReply, LogLevel.Warning)]
    [InlineData(LinkEvent.LaneSlow, LogLevel.Warning)]
    [InlineData(LinkEvent.LaneRecovered, LogLevel.Information)]
    [InlineData(LinkEvent.ReopenFailed, LogLevel.Error)]
    public void Problems_stand_out(LinkEvent kind, LogLevel level) =>
        Write(false, Entry(kind)).ShouldHaveSingleItem().Level.ShouldBe(level);

    [Fact]
    public void Records_keep_their_order()
    {
        var entries = Enumerable.Range(1, 500)
            .Select(i => Entry(LinkEvent.Sent) with { Seq = i }).ToArray();

        var lines = Write(false, entries);

        lines.Select(l => int.Parse(Regex.Match(l.Text, @"#(\d+)").Groups[1].Value))
            .ShouldBe(Enumerable.Range(1, 500));
    }

    [Fact]
    public void The_ring_buffer_keeps_the_newest_events()
    {
        var ring = new RingBufferSink(2);
        using var folder = new TempDirectory();
        using (var logger = LogSetup.Create(folder.Path, LogEventLevel.Debug, ring))
        {
            logger.Information("one");
            logger.Information("two");
            logger.Information("three");
        }

        ring.Snapshot().Select(e => e.MessageTemplate.Text).ShouldBe(["two", "three"]);
    }

    [Fact]
    public void The_log_file_shows_utc_to_the_microsecond_and_the_category()
    {
        using var folder = new TempDirectory();
        using (var logger = LogSetup.Create(folder.Path, LogEventLevel.Information, new RingBufferSink(10)))
        {
            logger.ForContext("SourceContext", "GS.Mounts.Test").Information("hello");
            logger.Debug("hidden");
        }

        var file = Directory.GetFiles(folder.Path, "gsmounts-*.log").ShouldHaveSingleItem();
        var text = File.ReadAllText(file);
        Regex.IsMatch(text, @"^\d{4}-\d\d-\d\d \d\d:\d\d:\d\d\.\d{6}Z \[INF\] GS\.Mounts\.Test hello",
            RegexOptions.Multiline).ShouldBeTrue(text);
        text.ShouldNotContain("hidden");
    }

    [Fact]
    public void Startup_information_describes_the_machine()
    {
        var text = string.Join("\n", StartupInformation.Lines(["-Embedding"]));

        foreach (var part in new[] { "OS:", ".NET:", "Process:", "User:", "Elevated:", "-Embedding", "ASCOM Platform:" })
            text.ShouldContain(part);
    }
}