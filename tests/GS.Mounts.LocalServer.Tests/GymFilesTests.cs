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
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Gym;
using GS.Mounts.LocalServer.Sessions;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>What Gym keeps between sessions.</summary>
public sealed class GymFilesTests : IDisposable
{
    private static readonly DateTime Now = new(2027, 1, 1, 20, 0, 0, DateTimeKind.Utc);
    private static readonly AxisPosition Home = new(90, 90);

    private static readonly GymCableRecord Check =
        new(Now, Home, AlignmentMode.GermanPolar, South: false, Origin: Home, ["0 -30 30", "15 -30 30"]);

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "gsm-gym-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
    }

    // Each is as after a restart: nothing but the files is the same.
    private GymFiles Files(int slot = 1, RecordingMonitor? monitor = null) => new(_folder, slot, monitor);

    private static GymRunRecord Run(int minute, GymReason? why = null) => new(
        Now.AddMinutes(minute), Now.AddMinutes(minute + 1), GymEnd.Finished,
        [new GymTestRecord(new GymChoice(GymTest.FillGaps, GymWay.Fast, TargetPercent: 80), 2, GymOutcome.Skipped, why,
            new Dictionary<string, double> { ["Used"] = 54.5 })],
        new GymPrint(new Dictionary<string, string> { ["Gym.RestSeconds"] = "10" }));

    private void Damage(string name, string text)
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(Path.Combine(_folder, name), text);
    }

    [Fact]
    public void The_cable_check_is_there_after_a_restart()
    {
        Files().Cable().ShouldBeNull("none was made");

        Files().Save(Check);

        var kept = Files().Cable().ShouldNotBeNull();
        kept.CheckedUtc.ShouldBe(Now);
        kept.CheckedUtc.Kind.ShouldBe(DateTimeKind.Utc);
        kept.AreaFor(Home, AlignmentMode.GermanPolar, false, Home).ShouldNotBeNull().Lines().ShouldBe(Check.Cleared);
        Files(slot: 2).Cable().ShouldBeNull("it is another mount's");
    }

    [Fact]
    public void A_check_made_for_another_home_or_mount_type_is_not_used()
    {
        Check.AreaFor(new(90, 91), AlignmentMode.GermanPolar, false, Home).ShouldBeNull();
        Check.AreaFor(new(91, 90), AlignmentMode.GermanPolar, false, Home).ShouldBeNull();
        Check.AreaFor(Home, AlignmentMode.Polar, false, Home).ShouldBeNull();
        Check.AreaFor(Home, AlignmentMode.GermanPolar, true, Home).ShouldBeNull("it turns the other way there");
    }

    // A limit that is changed can move the place a run starts from, and not what was looked at.
    [Fact]
    public void A_check_is_counted_from_where_a_run_now_starts()
    {
        Check.AreaFor(Home, AlignmentMode.GermanPolar, false, new(95, 88)).ShouldNotBeNull()
            .Lines().ShouldBe(["-5 -28 32", "10 -28 32"]);
        Check.AreaFor(Home, AlignmentMode.GermanPolar, false, new(95.5, 88)).ShouldBeNull();
    }

    public static TheoryData<string> Damaged =>
    [
        "", "null", "{}", "not json", "{\"format\":1,\"value\":",
        "{\"format\":1}", "{\"format\":1,\"value\":null}",
        Good.Replace("\"format\":1", "\"format\":2"),
        Good.Replace("\"0 -30 30\"", "\"0 -30 300\""),
        Good.Replace("\"0 -30 30\"", "null"),
        Good.Replace("[\"0 -30 30\"]", "null"),
        Good.Replace("\"GermanPolar\"", "7"),
        Good.Replace("\"south\":false,", ""),
        Good.Replace("90", "1e999")
    ];

    private const string Good = "{\"format\":1,\"value\":{\"checkedUtc\":\"2027-01-01T20:00:00Z\","
        + "\"home\":{\"axis1Degrees\":90,\"axis2Degrees\":90},\"mode\":\"GermanPolar\",\"south\":false,"
        + "\"origin\":{\"axis1Degrees\":90,\"axis2Degrees\":90},\"cleared\":[\"0 -30 30\"]}}";

    [Fact]
    public void The_file_the_damaged_ones_are_made_from_is_good()
    {
        Damage("cable1.json", Good);

        Files().Cable().ShouldNotBeNull().Cleared.ShouldBe(["0 -30 30"]);
    }

    [Theory, MemberData(nameof(Damaged))]
    public void A_file_that_cannot_be_read_is_no_cable_check(string text)
    {
        Damage("cable1.json", text);
        var monitor = new RecordingMonitor();

        var files = Files(monitor: monitor);

        files.Cable().ShouldBeNull();
        monitor.Entries.ShouldHaveSingleItem().Message.ShouldContain("cable1.json");
        // It is kept for whoever can read it, and the next one takes its place.
        File.ReadAllText(Path.Combine(_folder, "cable1.json.bad")).ShouldBe(text);
        files.Save(Check);
        Files().Cable().ShouldNotBeNull();
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{\"format\":1,\"value\":{\"axis1\":[1,2],\"axis2\":[],\"marks\":[]}}")]
    [InlineData("{\"format\":1,\"value\":[null]}")]
    public void The_map_and_the_runs_begin_anew_when_they_cannot_be_read(string text)
    {
        Damage("map1.json", text);
        Damage("runs1.json", text);

        var files = Files();

        files.Map().AllTimes(Axis.Axis1).ShouldAllBe(times => times == 0);
        files.Runs().ShouldBeEmpty();
    }

    [Fact]
    public void A_file_that_cannot_be_written_is_said_and_what_it_holds_is_still_known()
    {
        // A file where the folder should be.
        File.WriteAllText(_folder, "");
        try
        {
            var monitor = new RecordingMonitor();
            var files = Files(monitor: monitor);

            files.Save(Check);
            files.Add(Run(1));

            files.Cable().ShouldBe(Check);
            files.Runs().Count.ShouldBe(1);
            monitor.Entries.ShouldContain(e => e.Message.Contains("could not be written"));
        }
        finally
        {
            File.Delete(_folder);
        }
    }

    [Fact]
    public void The_map_is_there_after_a_restart_and_is_a_copy()
    {
        var mark = new GymMark(Axis.Axis2, 45.5, 1.5, true, 0.8, 2, Now);
        var map = new GearMap();
        map.Turned(Axis.Axis1, 10, 12);
        map.Turned(Axis.Axis2, 359, 360);
        map.Mark(mark);
        var files = Files();

        files.Save(map);
        map.Turned(Axis.Axis1, 10, 12);
        files.Map().Turned(Axis.Axis1, 10, 12);

        foreach (var kept in (GearMap[])[files.Map(), Files().Map()])
        {
            kept.Times(Axis.Axis1, 10).ShouldBe(1);
            kept.Times(Axis.Axis1, 12).ShouldBe(0);
            kept.Times(Axis.Axis2, 359).ShouldBe(1);
            kept.Marks.ShouldBe([mark]);
        }
    }

    [Fact]
    public void The_51st_run_drops_the_oldest()
    {
        for (var minute = 0; minute < 51; minute++) Files().Add(Run(minute));

        var runs = Files().Runs();

        runs.Count.ShouldBe(50);
        runs[0].StartedUtc.ShouldBe(Now.AddMinutes(1));
        runs[^1].StartedUtc.ShouldBe(Now.AddMinutes(50));
    }

    // A page in German writes 78,7, which must not get into the file.
    [Theory]
    [InlineData("en-US")]
    [InlineData("de-DE")]
    public void A_run_comes_back_as_it_was_in_every_language(string language)
    {
        var before = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(language);
        try
        {
            Files().Add(Run(1, new GymReason("GymNoRoomHorizon", 78.7, 3, "text")));

            var run = Files().Runs().ShouldHaveSingleItem();

            run.End.ShouldBe(GymEnd.Finished);
            run.Print.Values["Gym.RestSeconds"].ShouldBe("10");
            var test = run.Tests.ShouldHaveSingleItem();
            test.Choice.ShouldBe(new GymChoice(GymTest.FillGaps, GymWay.Fast, TargetPercent: 80));
            test.Outcome.ShouldBe(GymOutcome.Skipped);
            test.Figures["Used"].ShouldBe(54.5);
            test.Why.ShouldNotBeNull().Figures.ShouldBe([78.7, 3.0, "text"]);
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }

    [Fact]
    public void With_no_data_folder_it_is_kept_in_memory()
    {
        var files = new GymFiles(null, 1);

        files.Save(Check);
        files.Add(Run(1));

        files.Cable().ShouldBe(Check);
        files.Runs().Count.ShouldBe(1);
    }
}
