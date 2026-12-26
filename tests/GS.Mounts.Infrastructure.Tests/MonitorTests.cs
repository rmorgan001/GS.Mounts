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
using System.Globalization;
using GS.Mounts.Abstractions.Link;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Core.Domain;
using GS.Mounts.Infrastructure.Link;
using GS.Mounts.Infrastructure.Logging;
using GS.Mounts.Infrastructure.Tests.Fakes;
using Microsoft.Extensions.Logging;
using Shouldly;

namespace GS.Mounts.Infrastructure.Tests;

/// <summary>Logging structured around the GSServer Monitor (spec section 14.2).</summary>
public sealed class MonitorTests : IDisposable
{
    private readonly TempDirectory _folder = new();
    private readonly FakeClock _clock = new();

    public void Dispose() => _folder.Dispose();

    private static MonitorSettings Everything => new()
    {
        Devices = [.. Enum.GetValues<MonitorDevice>()],
        Categories = [.. Enum.GetValues<MonitorCategory>()],
        Types = [.. Enum.GetValues<MonitorType>()],
        StartMonitor = true,
        LogMonitor = true,
        LogSession = true
    };

    // The server gives its writer half a minute to write what is queued when it closes, and then closes without it.
    // These tests read the files as soon as the monitor is closed: here the close waits for the writer itself, however
    // long a busy computer keeps it from its queue. The limit is for a writer that never ends.
    private MountMonitor Open(MonitorSettings? settings = null) =>
        new(_folder.Path, _clock, settings ?? new()) { StopWait = TimeSpan.FromMinutes(2) };

    private string[] Lines(string name)
    {
        var files = Directory.GetFiles(_folder.Path, name + "*.txt", SearchOption.AllDirectories);
        return files.Length == 0 ? [] : File.ReadAllLines(files.ShouldHaveSingleItem());
    }

    private static void Log(IMonitor monitor, MonitorType type, string message, int slot = 2) =>
        monitor.Log(MonitorDevice.Telescope, MonitorCategory.Mount, type, slot, message, "Move");

    [Fact]
    public void A_line_is_GSServer_s_with_the_slot_after_the_ID_number()
    {
        using (var monitor = Open()) Log(monitor, MonitorType.Information, "hello");

        var columns = Lines("GSSessionLog").ShouldHaveSingleItem().Split('|');

        // GSServer writes local time to the millisecond.
        DateTime.ParseExact(columns[0], "yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture)
            .ShouldBe(_clock.ToUtc(_clock.GetTimestamp()).ToLocalTime(), TimeSpan.FromSeconds(1));
        columns[1..].ShouldBe(["00001", "2", "Telescope", "Mount", "Information",
            Environment.CurrentManagedThreadId.ToString(CultureInfo.InvariantCulture), "Move", "hello"]);
    }

    [Fact]
    public void The_monitor_log_is_written_without_the_live_monitor_and_the_live_monitor_without_the_log()
    {
        MountMonitor monitor;
        using (monitor = Open(Everything with { StartMonitor = false })) Log(monitor, MonitorType.Data, "traffic");
        Lines("GSMonitorLog").ShouldHaveSingleItem().ShouldEndWith("|traffic");
        monitor.Recent().ShouldBeEmpty();

        using (monitor = Open(Everything with { LogMonitor = false })) Log(monitor, MonitorType.Data, "more");
        monitor.Recent().ShouldHaveSingleItem();
    }

    [Fact]
    public void The_live_view_s_own_file_holds_what_the_live_view_shows_and_only_while_it_is_on()
    {
        MountMonitor monitor;
        using (monitor = Open(Everything with { LogMonitor = false, LiveToFile = true })) Log(monitor, MonitorType.Data, "seen");
        Lines("GSLiveLog").ShouldHaveSingleItem().ShouldEndWith("|seen");
        Lines("GSMonitorLog").ShouldBeEmpty();

        using (monitor = Open(Everything with { LogMonitor = false, LiveToFile = true, StartMonitor = false }))
            Log(monitor, MonitorType.Data, "not seen");
        Lines("GSLiveLog").ShouldHaveSingleItem();
    }

    [Fact]
    public void Each_mount_has_its_own_session_and_error_log_in_its_own_folder()
    {
        using (var monitor = Open())
        {
            Log(monitor, MonitorType.Error, "one", slot: 1);
            Log(monitor, MonitorType.Error, "two", slot: 2);
            Log(monitor, MonitorType.Information, "server", slot: 0);
        }

        string Relative(string kind) => string.Join(",", Directory
            .GetFiles(_folder.Path, kind + "*.txt", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(_folder.Path, f))
            .Select(f => System.Text.RegularExpressions.Regex.Replace(f, @"\d{4}-\d{2}-\d{2}-\d{2}\.txt$", ""))
            .Order());

        Relative("GSSessionLog").ShouldBe(@"Mount1Logs\GSSessionLog1-,Mount2Logs\GSSessionLog2-,ServerLogs\GSSessionLog0-");
        Relative("GSErrorLog").ShouldBe(@"Mount1Logs\GSErrorLog1-,Mount2Logs\GSErrorLog2-");
        // The log page lists them all by name and reads them from their folders.
        LogFiles.List(_folder.Path).Count.ShouldBe(5);
        LogFiles.Read(_folder.Path, LogFiles.List(_folder.Path).First(n => n.StartsWith("GSErrorLog1")))
            .Select(e => e.Message).ShouldBe(["one"]);
    }

    [Fact]
    public void A_mount_s_session_log_begins_with_what_wrote_it()
    {
        using (var monitor = Open())
        {
            monitor.SessionHeader = slot => [new(MonitorDevice.Server, MonitorCategory.Server, "Identity", $"GS.Mounts|{slot}")];
            Log(monitor, MonitorType.Information, "first", slot: 1);
            Log(monitor, MonitorType.Information, "second", slot: 1);
        }

        var lines = Lines("GSSessionLog");

        lines.Select(l => l.Split('|', 9)[7..]).ShouldBe([["Identity", "GS.Mounts|1"], ["Move", "first"], ["Move", "second"]]);
        Ids(lines).ShouldBe(["00001", "00002", "00003"]);
    }

    [Fact]
    public void The_lists_are_GSServer_s_in_its_order()
    {
        Enum.GetNames<MonitorDevice>().ShouldBe(["Server", "Telescope", "Focuser", "Ui"]);
        Enum.GetNames<MonitorCategory>()
            .ShouldBe(["Other", "Driver", "Interface", "Server", "Mount", "Notes", "Alignment"]);
        Enum.GetNames<MonitorType>().ShouldBe(["Information", "Data", "Warning", "Error", "Debug"]);
    }

    private static string[] Ids(IEnumerable<string> lines) => [.. lines.Select(l => l.Split('|')[1])];

    [Fact]
    public async Task Closing_lets_the_writer_run_as_any_other_thread_and_waits_for_what_is_queued()
    {
        var monitor = Open(Everything);
        // Longer than the test could take: closing that returns with the writer held has not waited.
        monitor.StopWait = TimeSpan.FromMinutes(10);
        Thread? writer = null;
        var held = false;
        using var busy = new ManualResetEventSlim();
        using var free = new ManualResetEventSlim();
        // The writer is held at its first entry, with a second queued behind it.
        monitor.EntryAdded += (_, _) =>
        {
            if (held) return;
            held = true;
            writer = Thread.CurrentThread;
            busy.Set();
            free.Wait(TimeSpan.FromSeconds(60));
        };
        Log(monitor, MonitorType.Information, "one");
        busy.Wait(TimeSpan.FromSeconds(30)).ShouldBeTrue("the writer did not take the first entry");
        Log(monitor, MonitorType.Information, "two");
        // While the server runs the writer gives way to the mount's work.
        writer!.Priority.ShouldBe(ThreadPriority.BelowNormal);

        var closing = Task.Run(monitor.Dispose);

        // Once it is what the server waits for, it no longer gives way: on a busy computer it would not get to the queue.
        SpinWait.SpinUntil(() => writer.Priority == ThreadPriority.Normal, TimeSpan.FromSeconds(30))
            .ShouldBeTrue("the writer was left at its low priority");
        closing.IsCompleted.ShouldBeFalse();
        free.Set();
        await closing.WaitAsync(TimeSpan.FromSeconds(30));

        Lines("GSSessionLog").Select(l => l.Split('|')[^1]).ShouldBe(["one", "two"]);
    }

    // As Lines, of a file the writer may still have open.
    private string[] Written(string name)
    {
        var file = Directory.GetFiles(_folder.Path, name + "*.txt", SearchOption.AllDirectories).ShouldHaveSingleItem();
        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
    }

    // A monitor whose writer is held by a listener at its first entry, as by one that waits for the thread doing the
    // closing, with two entries queued behind it. The wait of the closing for the writer runs out at once, as it
    // does after thirty seconds of a writer that is held.
    private (MountMonitor Monitor, ManualResetEventSlim Free, Func<Thread> Writer, ConcurrentQueue<string> Told) Held(
        TimeSpan finishWait)
    {
        var monitor = Open(Everything);
        monitor.StopWait = TimeSpan.Zero;
        monitor.FinishWait = finishWait;
        Thread? writer = null;
        var told = new ConcurrentQueue<string>();
        var busy = new ManualResetEventSlim();
        var free = new ManualResetEventSlim();
        monitor.EntryAdded += (_, entry) =>
        {
            told.Enqueue(entry.Message);
            if (writer is not null) return;
            writer = Thread.CurrentThread;
            busy.Set();
            // With an end, so that a failed test leaves no thread held.
            free.Wait(TimeSpan.FromSeconds(60));
        };
        Log(monitor, MonitorType.Information, "one");
        busy.Wait(TimeSpan.FromSeconds(30)).ShouldBeTrue("the writer did not take the first entry");
        Log(monitor, MonitorType.Information, "two");
        Log(monitor, MonitorType.Error, "three");
        return (monitor, free, () => writer!, told);
    }

    [Fact]
    public void Closing_that_can_wait_no_longer_for_the_writer_writes_what_is_left_itself()
    {
        // Far longer than the test could take: what is left is never given up for want of time.
        var (monitor, free, writer, told) = Held(TimeSpan.FromMinutes(10));

        try
        {
            monitor.Dispose();

            // With the writer still held: the closing thread wrote them, in order, numbered on from the writer's.
            Written("GSSessionLog").Select(l => l.Split('|')[^1]).ShouldBe(["one", "two", "three"]);
            Ids(Written("GSSessionLog")).ShouldBe(["00001", "00002", "00003"]);
            Written("GSErrorLog").ShouldHaveSingleItem().ShouldEndWith("|three");
        }
        finally
        {
            free.Set();
        }

        writer().Join(TimeSpan.FromSeconds(30)).ShouldBeTrue("the writer did not end");
        // Let go, the writer wrote nothing more, and told its listeners of nothing but the entry it had written.
        Lines("GSSessionLog").Length.ShouldBe(3);
        Lines("GSMonitorLog").Length.ShouldBe(3);
        told.ShouldBe(["one"]);
    }

    [Fact]
    public void Closing_that_has_no_time_left_to_write_says_how_many_entries_were_not_written()
    {
        // No time at all: the files are had at once, as the writer is held outside them, and nothing more is written.
        var (monitor, free, writer, told) = Held(TimeSpan.Zero);

        try
        {
            monitor.Dispose();

            Written("GSSessionLog2").Select(l => l.Split('|')[^1]).ShouldBe(["one"]);
            var last = Written("GSSessionLog0").ShouldHaveSingleItem().Split('|');
            last[5].ShouldBe("Warning");
            last[^1].ShouldBe("2 log entries were not written: the server closed before the log writer had finished");
        }
        finally
        {
            free.Set();
        }

        writer().Join(TimeSpan.FromSeconds(30)).ShouldBeTrue("the writer did not end");
        Lines("GSSessionLog2").Length.ShouldBe(1);
        Lines("GSSessionLog0").Length.ShouldBe(1);
        Directory.GetFiles(_folder.Path, "GSErrorLog*.txt", SearchOption.AllDirectories).ShouldBeEmpty();
        told.ShouldBe(["one"]);
    }

    [Fact]
    public void An_entry_has_one_ID_number_in_every_log_and_the_view()
    {
        var monitor = Open(Everything);
        Log(monitor, MonitorType.Information, "one");
        Log(monitor, MonitorType.Data, "two");
        Log(monitor, MonitorType.Error, "three");
        monitor.Dispose();

        Ids(Lines("GSMonitorLog")).ShouldBe(["00001", "00002", "00003"]);
        Ids(Lines("GSSessionLog")).ShouldBe(["00001", "00003"]);
        Ids(Lines("GSErrorLog")).ShouldBe(["00003"]);
        monitor.Recent().Select(e => e.Index).ShouldBe([1L, 2L, 3L]);
    }

    [Fact]
    public void The_monitor_log_of_a_mount_is_in_its_own_folder()
    {
        using (var monitor = Open(Everything))
        {
            Log(monitor, MonitorType.Data, "two", slot: 2);
            Log(monitor, MonitorType.Data, "three", slot: 3);
            monitor.Log(MonitorDevice.Server, MonitorCategory.Server, MonitorType.Information, 0, "the server");
        }

        Directory.GetFiles(_folder.Path, "GSMonitorLog*.txt").ShouldBeEmpty();
        foreach (var (folder, slot) in new[] { ("Mount2Logs", 2), ("Mount3Logs", 3), ("ServerLogs", 0) })
            Directory.GetFiles(Path.Combine(_folder.Path, folder), $"GSMonitorLog{slot}-*.txt").ShouldHaveSingleItem();
        // One entry to a mount's file.
        File.ReadAllLines(Directory.GetFiles(Path.Combine(_folder.Path, "Mount2Logs"), "GSMonitorLog*.txt").Single())
            .ShouldHaveSingleItem().ShouldContain("|two");
    }

    [Fact]
    public void An_entry_that_goes_nowhere_takes_no_ID_number()
    {
        using (var monitor = Open(new() { LogSession = false }))
        {
            Log(monitor, MonitorType.Information, "nowhere");
            Log(monitor, MonitorType.Error, "somewhere");
        }

        Ids(Lines("GSErrorLog")).ShouldBe(["00001"]);
    }

    [Fact]
    public void ID_numbers_go_on_from_the_logs_already_there()
    {
        File.WriteAllLines(_folder.File("GSMonitorLog2000-01-01-00.txt"),
            ["2000-01-01 00:00:00.000|00041|1|Telescope|Mount|Data|1|Move|first line", "second line|of it"]);

        using (var monitor = Open()) Log(monitor, MonitorType.Information, "next");

        var session = Directory.GetFiles(_folder.Path, "GSSessionLog*.txt", SearchOption.AllDirectories).ShouldHaveSingleItem();
        Ids(File.ReadAllLines(session)).ShouldBe(["00042"]);
    }

    [Fact]
    public void An_entry_of_several_lines_is_read_back_whole()
    {
        using (var monitor = Open())
        {
            Log(monitor, MonitorType.Information, "a|b\r\n   at Somewhere|c");
            Log(monitor, MonitorType.Information, "after");
        }

        var name = LogFiles.List(_folder.Path).ShouldHaveSingleItem();
        var entries = LogFiles.Read(_folder.Path, name);

        entries.Select(e => e.Message).ShouldBe(["a|b\n   at Somewhere|c", "after"]);
        entries.Select(e => e.Index).ShouldBe([1L, 2L]);
        entries[0].Utc.ShouldBe(_clock.ToUtc(_clock.GetTimestamp()), TimeSpan.FromSeconds(1));
    }

    [Theory]
    [InlineData(MonitorType.Error, 1, 1)]
    [InlineData(MonitorType.Warning, 1, 0)]
    [InlineData(MonitorType.Information, 1, 0)]
    [InlineData(MonitorType.Debug, 0, 0)]
    [InlineData(MonitorType.Data, 0, 0)]
    public void Entries_go_to_the_session_and_error_logs_by_type(MonitorType type, int session, int errors)
    {
        using (var monitor = Open()) Log(monitor, type, "x");

        Lines("GSSessionLog").Length.ShouldBe(session);
        Lines("GSErrorLog").Length.ShouldBe(errors);
        Lines("GSMonitorLog").ShouldBeEmpty();
    }

    [Fact]
    public void Errors_are_written_even_with_the_session_log_off()
    {
        using (var monitor = Open(new() { LogSession = false }))
        {
            Log(monitor, MonitorType.Error, "bad");
            Log(monitor, MonitorType.Warning, "careful");
        }

        Lines("GSSessionLog").ShouldBeEmpty();
        Lines("GSErrorLog").ShouldHaveSingleItem().ShouldEndWith("|bad");
    }

    [Fact]
    public void The_running_monitor_shows_what_passes_all_three_filters()
    {
        var settings = Everything with { Devices = [MonitorDevice.Telescope], Categories = [MonitorCategory.Mount],
            Types = [MonitorType.Data] };
        var seen = new List<MonitorEntry>();
        var monitor = Open(settings);
        monitor.EntryAdded += (_, e) => seen.Add(e);

        Log(monitor, MonitorType.Data, "yes");
        Log(monitor, MonitorType.Information, "wrong type");
        monitor.Log(MonitorDevice.Server, MonitorCategory.Mount, MonitorType.Data, 0, "wrong device");
        monitor.Log(MonitorDevice.Telescope, MonitorCategory.Driver, MonitorType.Data, 1, "wrong category");
        Log(monitor, MonitorType.Data, "again");
        monitor.Dispose();

        seen.Select(e => e.Message).ShouldBe(["yes", "again"]);
        // The one left out of the view went to the session log, and took the number between.
        seen.Select(e => e.Index).ShouldBe([1L, 3L]);
        monitor.Recent().ShouldBe(seen);
        Lines("GSMonitorLog").Length.ShouldBe(2);
    }

    [Fact]
    public void A_stopped_monitor_collects_no_data_or_debug_entries()
    {
        using var monitor = Open();

        monitor.Wants(MonitorDevice.Telescope, MonitorCategory.Mount, MonitorType.Data).ShouldBeFalse();
        monitor.Wants(MonitorDevice.Telescope, MonitorCategory.Mount, MonitorType.Debug).ShouldBeFalse();
        monitor.Wants(MonitorDevice.Telescope, MonitorCategory.Mount, MonitorType.Warning).ShouldBeTrue();
    }

    [Fact]
    public void Settings_can_change_while_running()
    {
        using var monitor = Open();

        monitor.Apply(Everything);

        monitor.Wants(MonitorDevice.Telescope, MonitorCategory.Mount, MonitorType.Data).ShouldBeTrue();
    }

    [Fact]
    public void Warnings_and_errors_raise_an_alert()
    {
        var alerts = new List<MonitorType>();
        using (var monitor = Open())
        {
            monitor.Alerted += (_, e) => alerts.Add(e.Type);
            foreach (var type in Enum.GetValues<MonitorType>()) Log(monitor, type, "x");
        }

        alerts.ShouldBe([MonitorType.Warning, MonitorType.Error]);
    }

    [Fact]
    public void Entries_are_written_on_another_thread_in_order()
    {
        var threads = new HashSet<int>();
        using (var monitor = Open(Everything))
        {
            monitor.EntryAdded += (_, _) => threads.Add(Environment.CurrentManagedThreadId);
            for (var i = 0; i < 500; i++) Log(monitor, MonitorType.Information, i.ToString(CultureInfo.InvariantCulture));
        }

        threads.ShouldHaveSingleItem().ShouldNotBe(Environment.CurrentManagedThreadId);
        Lines("GSSessionLog").Select(l => int.Parse(l.Split('|')[^1], CultureInfo.InvariantCulture))
            .ShouldBe(Enumerable.Range(0, 500));
    }

    [Fact]
    public void A_message_is_trimmed_and_keeps_its_columns()
    {
        using (var monitor = Open()) Log(monitor, MonitorType.Information, " a|b ");

        Lines("GSSessionLog").ShouldHaveSingleItem().ShouldEndWith("|Move|a|b");
    }

    [Fact]
    public void A_failing_listener_does_not_stop_the_writer()
    {
        using (var monitor = Open(Everything))
        {
            monitor.EntryAdded += (_, _) => throw new InvalidDataException("listener");
            Log(monitor, MonitorType.Information, "one");
            Log(monitor, MonitorType.Information, "two");
        }

        Lines("GSSessionLog").Length.ShouldBe(2);
    }

    [Fact]
    public void Logs_older_than_seven_days_are_deleted_at_start()
    {
        string Create(string name, int days)
        {
            var path = _folder.File(name);
            File.WriteAllText(path, "x");
            File.SetCreationTimeUtc(path, DateTime.UtcNow.AddDays(-days));
            return path;
        }
        var old = Create("GSSessionLog2020-01-01-00.txt", 8);
        var chart = Create("GSPulsesChartLog2020-01-01.txt", 8);
        var recent = Create("GSErrorLog2020-01-02-00.txt", 6);
        var other = Create("notes.txt", 30);

        using var monitor = Open();

        File.Exists(old).ShouldBeFalse();
        File.Exists(chart).ShouldBeFalse();
        File.Exists(recent).ShouldBeTrue();
        File.Exists(other).ShouldBeTrue();
    }

    [Fact]
    public void Logs_are_kept_for_as_many_days_as_are_set()
    {
        string Create(string name, int days)
        {
            var path = _folder.File(name);
            File.WriteAllText(path, "x");
            File.SetCreationTimeUtc(path, DateTime.UtcNow.AddDays(-days));
            return path;
        }
        var old = Create("GSSessionLog2020-01-01-00.txt", 31);
        var recent = Create("GSErrorLog2020-01-02-00.txt", 29);

        using var monitor = new MountMonitor(_folder.Path, new Infrastructure.Timing.MountClock(), Everything, retentionDays: 30);

        File.Exists(old).ShouldBeFalse();
        File.Exists(recent).ShouldBeTrue();
    }

    [Fact]
    public void Pulses_have_their_own_channel()
    {
        var pulses = new List<PulseEntry>();
        var sent = new PulseEntry(1, Axis.Axis2, DateTime.UtcNow, 100, 100.2, 0.002, false);
        using (var monitor = Open())
        {
            monitor.PulseAdded += (_, p) => pulses.Add(p);
            monitor.Pulse(sent);
        }

        pulses.ShouldHaveSingleItem().ShouldBe(sent);
        Lines("GSSessionLog").ShouldBeEmpty();
    }

    [Fact]
    public void Chart_lines_go_to_the_slot_s_chart_log_as_they_are()
    {
        using (var monitor = Open())
        {
            monitor.Chart(2, "Plot", ["2|1|2026-01-01 00:00:00.000|Start|Plot"]);
            monitor.Chart(2, "..\\elsewhere", ["not written"]);
        }

        var file = Directory.GetFiles(_folder.Path, "GS*ChartLog*.txt", SearchOption.AllDirectories).ShouldHaveSingleItem();
        Path.GetFileName(file).ShouldMatch(@"^GSPlotChartLog2-\d{4}-\d{2}-\d{2}-\d{2}\.txt$");
        File.ReadAllLines(file).ShouldBe(["2|1|2026-01-01 00:00:00.000|Start|Plot"]);
        LogFiles.List(_folder.Path).ShouldBeEmpty();
    }

    // ---------------------------------------------------------------- link traffic

    private static LinkLogEntry Entry(LinkEvent kind, RequestKind request = RequestKind.Query,
        ReplyStatus status = ReplyStatus.Ok) =>
        new(3, kind, 18234, request, status, 0, TimeSpan.FromMilliseconds(3.25), ":j1\r"u8.ToArray());

    private List<MonitorEntry> Traffic(MonitorSettings settings, params LinkLogEntry[] entries)
    {
        var monitor = Open(settings);
        var log = new MonitorLinkLog(monitor);
        foreach (var entry in entries) log.Add(entry);
        monitor.Dispose();
        return [.. monitor.Recent()];
    }

    [Fact]
    public void A_command_sent_is_written_as_GSServer_s_SendRequest()
    {
        var entry = Traffic(Everything, Entry(LinkEvent.Sent)).ShouldHaveSingleItem();

        (entry.Slot, entry.Device, entry.Category, entry.Type, entry.Method, entry.Message)
            .ShouldBe((3, MonitorDevice.Telescope, MonitorCategory.Mount, MonitorType.Data, "SendRequest", ":j1"));
    }

    [Fact]
    public void A_reply_is_written_as_GSServer_s_ReceiveResponse_with_its_command()
    {
        var reply = Entry(LinkEvent.Completed) with { Bytes = "=000080\r"u8.ToArray(), Request = ":j1\r"u8.ToArray() };

        var entry = Traffic(Everything, reply).ShouldHaveSingleItem();

        (entry.Type, entry.Method, entry.Message).ShouldBe((MonitorType.Data, "ReceiveResponse", ":j1|=000080"));
    }

    [Fact]
    public void A_failed_request_is_an_abnormal_response()
    {
        var failed = Entry(LinkEvent.Completed, status: ReplyStatus.NoReply) with
        {
            Bytes = [], Request = ":j1\r"u8.ToArray()
        };

        var entry = Traffic(Everything, failed).ShouldHaveSingleItem();

        (entry.Type, entry.Method, entry.Message)
            .ShouldBe((MonitorType.Warning, "ReceiveResponse", ":j1|Abnormal Response|Received||NoReply"));
    }

    [Theory]
    [InlineData(LinkEvent.Completed, ReplyStatus.NoReply, MonitorType.Warning)]
    [InlineData(LinkEvent.LateReply, ReplyStatus.Ok, MonitorType.Warning)]
    [InlineData(LinkEvent.LaneSlow, ReplyStatus.Ok, MonitorType.Warning)]
    [InlineData(LinkEvent.LaneRecovered, ReplyStatus.Ok, MonitorType.Information)]
    [InlineData(LinkEvent.ReopenFailed, ReplyStatus.NoReply, MonitorType.Error)]
    [InlineData(LinkEvent.ReopenAttempt, ReplyStatus.NoReply, MonitorType.Warning)]
    public void Link_problems_are_warnings_or_errors(LinkEvent kind, ReplyStatus status, MonitorType type) =>
        Traffic(Everything, Entry(kind, status: status)).ShouldHaveSingleItem().Type.ShouldBe(type);

    [Fact]
    public void Link_problems_reach_the_session_log_with_the_monitor_stopped()
    {
        Traffic(new(), Entry(LinkEvent.Sent), Entry(LinkEvent.LateReply));

        Lines("GSSessionLog").ShouldHaveSingleItem().ShouldContain("|LateReply|#18234|");
    }

    [Fact]
    public void Polls_are_written_like_any_command()
    {
        var polls = new[]
        {
            Entry(LinkEvent.Sent, RequestKind.Poll), Entry(LinkEvent.Completed, RequestKind.Poll),
            Entry(LinkEvent.Completed, RequestKind.Poll, ReplyStatus.NoReply)
        };

        Traffic(Everything, polls).Count.ShouldBe(3);
    }

    // ---------------------------------------------------------------- .NET logging

    [Theory]
    [InlineData(LogLevel.Trace, MonitorType.Debug)]
    [InlineData(LogLevel.Information, MonitorType.Information)]
    [InlineData(LogLevel.Warning, MonitorType.Warning)]
    [InlineData(LogLevel.Critical, MonitorType.Error)]
    public void Standard_log_messages_become_server_entries(LogLevel level, MonitorType type)
    {
        var monitor = Open(Everything);
        using (var factory = LoggerFactory.Create(b => b.SetMinimumLevel(LogLevel.Trace)
                   .AddProvider(new MonitorLoggerProvider(monitor))))
            factory.CreateLogger("Some.Namespace.Worker").Log(level, "count {Count}", 4);
        monitor.Dispose();

        var entry = monitor.Recent().ShouldHaveSingleItem();
        (entry.Slot, entry.Device, entry.Category, entry.Type, entry.Method, entry.Message)
            .ShouldBe((0, MonitorDevice.Server, MonitorCategory.Server, type, "Worker", "count 4"));
    }

    [Fact]
    public void User_interface_messages_and_exceptions_are_marked()
    {
        var monitor = Open(Everything);
        using (var factory = LoggerFactory.Create(b => b.AddProvider(new MonitorLoggerProvider(monitor))))
            factory.CreateLogger("GS.Mounts.WebUI.Pages.Setup")
                .LogError(new InvalidOperationException("boom"), "failed");
        monitor.Dispose();

        var entry = monitor.Recent().ShouldHaveSingleItem();
        entry.Device.ShouldBe(MonitorDevice.Ui);
        entry.Message.ShouldContain("failed");
        entry.Message.ShouldContain("boom");
    }

    // Blazor does not end its pages when the web server stops: one that redraws afterwards and wants a service fails.
    [Fact]
    public void A_page_that_cannot_redraw_once_the_server_is_closing_is_a_note_not_an_error()
    {
        var monitor = Open(Everything);
        var provider = new MonitorLoggerProvider(monitor);
        using (var factory = LoggerFactory.Create(b => b.AddProvider(provider)))
        {
            var log = factory.CreateLogger("Microsoft.AspNetCore.Components.Server.Circuits.CircuitHost");
            var gone = new ObjectDisposedException("IServiceProvider");
            log.LogError(gone, "while serving");
            provider.Closing();
            log.LogWarning(gone, "rendering");
            log.LogError(gone, "in circuit");
            log.LogError(new ObjectDisposedException("Telescope"), "something else gone");
            log.LogError(new InvalidOperationException("boom"), "something else wrong");
        }

        monitor.Dispose();

        var entries = monitor.Recent().ToList();
        entries.Select(e => e.Type).ShouldBe(
            [MonitorType.Error, MonitorType.Information, MonitorType.Information, MonitorType.Error, MonitorType.Error]);
        entries[2].Message.ShouldBe("A page could not redraw while the server was closing");
        entries[2].Method.ShouldBe("CircuitHost");
    }

    [Fact]
    public void The_log_names_the_program_and_its_version_as_GSServer_s_does()
    {
        using (var monitor = Open()) StartupInformation.Identify(monitor, typeof(MountMonitor).Assembly);

        var columns = Lines("GSSessionLog").ShouldHaveSingleItem().Split('|');

        (columns[3], columns[4], columns[7]).ShouldBe(("Ui", "Interface", ".ctor"));
        columns[8].ShouldStartWith("GS.Mounts.Infrastructure, Version=");
    }

    [Fact]
    public void Startup_information_describes_the_machine()
    {
        using (var monitor = Open()) StartupInformation.Log(monitor, ["-Embedding"]);

        var text = string.Join("\n", Lines("GSSessionLog"));
        foreach (var part in new[] { "OS:", ".NET:", "Process:", "User:", "Elevated:", "-Embedding", "ASCOM Platform:" })
            text.ShouldContain(part);
    }

    // The account of the computer that goes with the log has these names masked, and the log goes where it goes.
    [Fact]
    public void Startup_information_masks_the_names_of_the_user_and_the_computer()
    {
        using (var monitor = Open()) StartupInformation.Log(monitor, [@"C:\Users\someone\settings.json"]);

        var text = string.Join("\n", Lines("GSSessionLog"));
        using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
        text.ShouldContain($"User: {NameMask.Account(identity.Name)}");
        text.ShouldContain(@"C:\Users\s*****e\settings.json");
        text.ShouldNotContain("someone");
    }
}