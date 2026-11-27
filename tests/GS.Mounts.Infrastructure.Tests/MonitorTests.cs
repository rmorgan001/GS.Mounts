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

    private MountMonitor Open(MonitorSettings? settings = null) => new(_folder.Path, _clock, settings ?? new());

    private string[] Lines(string name)
    {
        var files = Directory.GetFiles(_folder.Path, name + "*.txt");
        return files.Length == 0 ? [] : File.ReadAllLines(files.ShouldHaveSingleItem());
    }

    private static void Log(IMonitor monitor, MonitorType type, string message, int slot = 2) =>
        monitor.Log(MonitorDevice.Telescope, MonitorCategory.Mount, type, slot, message, "Move");

    [Fact]
    public void A_line_has_the_GSServer_columns_plus_the_slot()
    {
        using (var monitor = Open()) Log(monitor, MonitorType.Information, "hello");

        var columns = Lines("GSSessionLog").ShouldHaveSingleItem().Split('|');

        DateTime.ParseExact(columns[0], "yyyy-MM-dd HH:mm:ss.ffffff", CultureInfo.InvariantCulture)
            .ShouldBe(_clock.ToUtc(_clock.GetTimestamp()), TimeSpan.FromSeconds(1));
        columns[1..].ShouldBe(["00001", "2", "Telescope", "Mount", "Information",
            Environment.CurrentManagedThreadId.ToString(CultureInfo.InvariantCulture), "Move", "hello"]);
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
        seen.Select(e => e.Index).ShouldBe([1L, 2L]);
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
    public void A_message_stays_on_one_line_in_its_own_column()
    {
        using (var monitor = Open()) Log(monitor, MonitorType.Information, " a|b\r\nc ");

        Lines("GSSessionLog").ShouldHaveSingleItem().Split('|')[^1].ShouldBe("a/b  c");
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
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddDays(-days));
            return path;
        }
        var old = Create("GSSessionLog2020-01-01-00.txt", 8);
        var recent = Create("GSErrorLog2020-01-02-00.txt", 6);
        var other = Create("notes.txt", 30);

        using var monitor = Open();

        File.Exists(old).ShouldBeFalse();
        File.Exists(recent).ShouldBeTrue();
        File.Exists(other).ShouldBeTrue();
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
    public void Link_traffic_is_mount_data_with_bytes_time_and_sequence()
    {
        var entry = Traffic(Everything, Entry(LinkEvent.Completed)).ShouldHaveSingleItem();

        (entry.Slot, entry.Device, entry.Category, entry.Type, entry.Method)
            .ShouldBe((3, MonitorDevice.Telescope, MonitorCategory.Mount, MonitorType.Data, "Completed"));
        foreach (var part in new[] { "#18234", "Query", "3.250 ms", "3A 6A 31 0D", ":j1." })
            entry.Message.ShouldContain(part);
    }

    [Theory]
    [InlineData(LinkEvent.Completed, ReplyStatus.NoReply, MonitorType.Warning)]
    [InlineData(LinkEvent.LateReply, ReplyStatus.Ok, MonitorType.Warning)]
    [InlineData(LinkEvent.LaneSlow, ReplyStatus.Ok, MonitorType.Warning)]
    [InlineData(LinkEvent.LaneRecovered, ReplyStatus.Ok, MonitorType.Information)]
    [InlineData(LinkEvent.ReopenFailed, ReplyStatus.NoReply, MonitorType.Error)]
    public void Link_problems_are_warnings_or_errors(LinkEvent kind, ReplyStatus status, MonitorType type) =>
        Traffic(Everything, Entry(kind, status: status)).ShouldHaveSingleItem().Type.ShouldBe(type);

    [Fact]
    public void Link_problems_reach_the_session_log_with_the_monitor_stopped()
    {
        Traffic(new(), Entry(LinkEvent.Sent), Entry(LinkEvent.LateReply));

        Lines("GSSessionLog").ShouldHaveSingleItem().ShouldContain("|LateReply|");
    }

    [Fact]
    public void Successful_polls_are_left_out_unless_enabled()
    {
        var polls = new[]
        {
            Entry(LinkEvent.Sent, RequestKind.Poll), Entry(LinkEvent.Completed, RequestKind.Poll),
            Entry(LinkEvent.Completed, RequestKind.Poll, ReplyStatus.NoReply)
        };

        Traffic(Everything, polls).ShouldHaveSingleItem().Type.ShouldBe(MonitorType.Warning);
        Traffic(Everything with { LogPolls = true }, polls).Count.ShouldBe(3);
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

    [Fact]
    public void Startup_information_describes_the_machine()
    {
        using (var monitor = Open()) StartupInformation.Log(monitor, ["-Embedding"]);

        var text = string.Join("\n", Lines("GSSessionLog"));
        foreach (var part in new[] { "OS:", ".NET:", "Process:", "User:", "Elevated:", "-Embedding", "ASCOM Platform:" })
            text.ShouldContain(part);
    }
}