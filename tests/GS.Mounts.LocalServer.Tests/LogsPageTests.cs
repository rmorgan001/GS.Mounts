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
using System.Net;
using System.Net.Sockets;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Infrastructure.Logging;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The logs page (spec section 13.1).</summary>
public sealed class LogsPageTests : IDisposable
{
    private readonly SessionHarness _h = new();
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "gsm-logs-" + Guid.NewGuid().ToString("N"));
    private readonly MountMonitor _monitor;

    public LogsPageTests() => _monitor = new MountMonitor(_folder, _h.Clock, new MonitorSettings
    {
        Devices = [.. Enum.GetValues<MonitorDevice>()], Categories = [.. Enum.GetValues<MonitorCategory>()],
        Types = [.. Enum.GetValues<MonitorType>()], StartMonitor = true, LogMonitor = true, LogSession = true
    });

    public void Dispose()
    {
        _monitor.Dispose();
        _h.Dispose();
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    private ILogSource Source => new LogSource(_monitor, _folder);

    private void Write()
    {
        _monitor.Log(MonitorDevice.Server, MonitorCategory.Server, MonitorType.Information, 0, "started", "Run");
        _monitor.Log(MonitorDevice.Telescope, MonitorCategory.Mount, MonitorType.Data, 1, "sent one", "Send");
        _monitor.Log(MonitorDevice.Telescope, MonitorCategory.Driver, MonitorType.Warning, 2, "careful | now", "Check");
        _monitor.Log(MonitorDevice.Telescope, MonitorCategory.Mount, MonitorType.Error, 1, "broken", "Fail");
        SessionHarness.Until(() => _monitor.Recent().Count == 4, "the entries");
    }

    [Fact]
    public void The_live_monitor_is_shown_in_the_order_of_its_numbers()
    {
        Write();
        var view = new LogsViewModel(Source);

        view.Refresh();

        view.Entries.Select(e => e.Message).ShouldBe(["started", "sent one", "careful | now", "broken"]);
        view.MonitorRunning.ShouldBeTrue();
    }

    [Theory]
    [InlineData(1, null, null, null, "sent one,broken")]
    [InlineData(0, null, null, null, "started")]
    [InlineData(null, null, MonitorCategory.Driver, null, "careful | now")]
    [InlineData(null, null, null, MonitorType.Error, "broken")]
    [InlineData(1, null, MonitorCategory.Mount, MonitorType.Data, "sent one")]
    [InlineData(null, MonitorDevice.Server, null, null, "started")]
    [InlineData(null, MonitorDevice.Telescope, null, null, "sent one,careful | now,broken")]
    public void Entries_can_be_filtered(
        int? slot, MonitorDevice? device, MonitorCategory? category, MonitorType? type, string expected)
    {
        Write();
        var view = new LogsViewModel(Source);
        if (slot is { } s) view.Slots.Add(s);
        if (device is { } d) view.Devices.Add(d);
        if (category is { } c) view.Categories.Add(c);
        if (type is { } t) view.Types.Add(t);

        view.Refresh();

        string.Join(",", view.Entries.Select(e => e.Message)).ShouldBe(expected);
    }

    [Fact]
    public void What_was_ticked_is_given_back_and_what_is_not_understood_is_left_out()
    {
        Write();
        var view = new LogsViewModel(Source);
        view.Slots.Add(2);
        view.Devices.Add(MonitorDevice.Telescope);
        view.Categories.Add(MonitorCategory.Driver);
        view.Types.Add(MonitorType.Warning);
        var kept = view.Remember();

        var again = new LogsViewModel(Source);
        again.Restore(kept);
        again.Slots.ShouldBe([2]);
        again.Devices.ShouldBe([MonitorDevice.Telescope]);
        again.Categories.ShouldBe([MonitorCategory.Driver]);
        again.Types.ShouldBe([MonitorType.Warning]);

        again.Restore("""{"Slots":[1],"Devices":["Nothing"],"Categories":null,"Types":["Error"]}""");
        again.Slots.ShouldBe([1]);
        again.Devices.ShouldBeEmpty();
        again.Categories.ShouldBeEmpty();
        again.Types.ShouldBe([MonitorType.Error]);

        again.Restore("not json");
        again.Slots.ShouldBe([1]);
    }

    [Fact]
    public void Several_slots_show_the_lines_of_any_of_them()
    {
        Write();
        var view = new LogsViewModel(Source);
        view.Slots.Add(0);
        view.Slots.Add(2);

        view.Refresh();

        string.Join(",", view.Entries.Select(e => e.Message)).ShouldBe("started,careful | now");
    }

    [Fact]
    public void Several_choices_in_one_filter_show_the_lines_of_any_of_them()
    {
        Write();
        var view = new LogsViewModel(Source);
        view.Types.Add(MonitorType.Data);
        view.Types.Add(MonitorType.Error);

        view.Refresh();

        string.Join(",", view.Entries.Select(e => e.Message)).ShouldBe("sent one,broken");
    }

    [Fact]
    public void Looking_at_a_time_for_the_session_log_opens_the_session_log_even_when_the_live_monitor_holds_it()
    {
        Write();
        var then = _monitor.Recent()[0].Utc;
        File.WriteAllLines(Path.Combine(_folder, "GSSessionLog2026-01-01-00.txt"),
            [LogFiles.Line(new MonitorEntry(
                then, 0, 1, 0, MonitorDevice.Server, MonitorCategory.Server, MonitorType.Information, 1, "M", "in the file"))]);
        var view = new LogsViewModel(Source);

        view.LookAt(then);
        view.File.ShouldBeEmpty();

        view.LookAt(then, session: true);
        view.File.ShouldStartWith("GSSessionLog");
        view.Entries.Select(e => e.Message).ShouldContain("in the file");
    }

    [Fact]
    public void A_time_for_the_session_log_with_no_session_log_for_it_falls_back_to_the_live_monitor()
    {
        Write();
        var view = new LogsViewModel(Source);

        view.LookAt(new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc), session: true);

        view.File.ShouldBeEmpty();
    }

    // Each mount, and the server, has a session log of its own, and a notice is about one of them.
    [Fact]
    public void A_notices_link_opens_the_session_log_of_its_own_mount()
    {
        Write();
        var then = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        void Keep(int slot, string message, DateTime written)
        {
            var path = Path.Combine(_folder, $"GSSessionLog{slot}-2026-01-01-00.txt");
            File.WriteAllLines(path, [LogFiles.Line(new MonitorEntry(
                then, 0, 1, slot, MonitorDevice.Server, MonitorCategory.Server, MonitorType.Information, 1, "M", message))]);
            File.SetLastWriteTimeUtc(path, written);
        }
        Keep(2, "of mount 2", then);
        Keep(0, "of the server", then.AddHours(1));
        var view = new LogsViewModel(Source);

        view.Follow("2026-01-01T12:00:00Z", session: true, slot: 2);
        view.Entries.Select(e => e.Message).ShouldBe(["of mount 2"]);

        view.Follow("2026-01-01T12:00:00Z", session: true, slot: 0);
        view.Entries.Select(e => e.Message).ShouldBe(["of the server"]);

        // None of this mount's: the live monitor, not another's log.
        view.Follow("2026-01-01T12:00:00Z", session: true, slot: 3);
        view.File.ShouldBeEmpty();
    }

    [Fact]
    public void Coming_back_to_the_page_without_a_time_shows_the_live_monitor_again()
    {
        Write();
        // Written once the monitor has its own files, which opening them might otherwise have cleared away.
        // A log's times are the computer's own.
        var then = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        File.WriteAllLines(Path.Combine(_folder, "GSSessionLog2026-01-01-00.txt"),
            [LogFiles.Line(new MonitorEntry(
                then, 0, 1, 0, MonitorDevice.Server, MonitorCategory.Server, MonitorType.Information, 1, "M", "long ago"))]);
        var view = new LogsViewModel(Source);
        view.Follow("2026-01-01T12:00:00Z");
        view.File.ShouldNotBeEmpty();

        view.Follow(null);

        view.Around.ShouldBeNull();
        view.File.ShouldBeEmpty();
        view.Entries.Count.ShouldBe(4);
    }

    [Fact]
    public void A_log_file_is_read_while_it_is_being_written()
    {
        Write();
        var source = Source;
        // Each mount's monitor log is in its own folder; this is the server's.
        SessionHarness.Until(() => source.Files().Any(f => f.StartsWith("GSMonitorLog0-")), "the files");
        var file = source.Files().Single(f => f.StartsWith("GSMonitorLog0-"));
        var view = new LogsViewModel(source) { File = file };

        SessionHarness.Until(() =>
        {
            view.Refresh();
            return view.Entries.Count == 1;
        }, "the lines");

        var first = view.Entries[0];
        (first.Slot, first.Device, first.Category, first.Type, first.Method, first.Message).ShouldBe(
            (0, MonitorDevice.Server, MonitorCategory.Server, MonitorType.Information, "Run", "started"));
        (first.Utc - DateTime.UtcNow).Duration().ShouldBeLessThan(TimeSpan.FromMinutes(1));
        view.ErrorMessage.ShouldBeNull();
    }

    [Fact]
    public void Only_the_newest_entries_are_shown_and_the_rest_counted()
    {
        File.WriteAllLines(Path.Combine(_folder, "GSSessionLog2026-01-01-00.txt"),
            Enumerable.Range(1, 1200).Select(i =>
                $"2026-01-01 00:{i / 60:00}:{i % 60:00}.000|{i:00000}|0|Server|Server|Information|1|M|line {i}")
                .Prepend("not a log line"));
        var view = new LogsViewModel(Source) { File = "GSSessionLog2026-01-01-00.txt" };

        view.Refresh();

        view.Matching.ShouldBe(1200);
        view.Entries.Count.ShouldBe(LogsViewModel.Shown);
        // The oldest of those kept comes first, and the newest last.
        view.Entries[0].Message.ShouldBe("line 701");
        view.Entries[^1].Message.ShouldBe("line 1200");
    }

    [Theory]
    [InlineData("..\\settings.json")]
    [InlineData("C:\\Windows\\win.ini")]
    [InlineData("GSSessionLog-none.txt")]
    public void Only_the_logs_can_be_read(string name)
    {
        var view = new LogsViewModel(Source) { File = name };

        view.Refresh();

        view.Entries.ShouldBeEmpty();
        view.ErrorMessage.ShouldNotBeNull();
    }

    [Fact]
    public async Task The_page_is_served()
    {
        Write();
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(
            port, new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock), logs: Source);
        using var client = new HttpClient { BaseAddress = host.Address };

        var page = await client.GetStringAsync("/logs");

        page.ShouldContain("Live view");
        // The guided tour finds these parts by their marks.
        foreach (var mark in new[] { "source", "slot", "devices", "category", "types" })
            page.ShouldContain($"data-filter=\"{mark}\"");
        page.ShouldContain("<table class=\"log\"");
        page.ShouldContain("careful | now");
        page.ShouldContain("<th>ID</th>");
        page.ShouldContain("<td>00001</td>");
        page.ShouldContain("href=\"logs\"");
    }
}
