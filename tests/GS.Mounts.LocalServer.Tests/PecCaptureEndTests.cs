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
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.RegularExpressions;
using GS.Mounts.Abstractions.Ui;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>
/// How a PEC capture ends, with a curve or without one, and what is said of it.
/// </summary>
public sealed class PecCaptureEndTests : PecEngineTestBase
{
    [Fact]
    [Trait("Category", "Slow")]
    public void A_capture_whose_curve_may_not_be_written_ends()
    {
        var pec = ConnectAndTrack(out _);
        var folder = Directory.CreateDirectory(CurveFolder);
        var refused = new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.CreateFiles,
            AccessControlType.Deny);
        var access = folder.GetAccessControl();
        access.AddAccessRule(refused);
        folder.SetAccessControl(access);
        try
        {
            var ended = CaptureToItsEnd(pec);

            ended.Stage.ShouldBe(PecCaptureStage.Failed);
            ended.Message.ShouldNotBeNull().ShouldContain("could not be written");
            pec.IsCapturing.ShouldBeFalse();
        }
        finally
        {
            access.RemoveAccessRule(refused);
            folder.SetAccessControl(access);
        }
        CurveFiles().ShouldBeEmpty();
    }

    [Fact]
    [Trait("Category", "Slow")]
    public void A_capture_whose_choice_of_curve_cannot_be_saved_ends_and_keeps_one_curve()
    {
        var pec = ConnectAndTrack(out _);

        // Held once it has begun, as beginning saves the settings too.
        var ended = CaptureToItsEnd(pec,
            () => new FileStream(_h.SettingsFile, FileMode.Open, FileAccess.Read, FileShare.Read));

        ended.Stage.ShouldBe(PecCaptureStage.Failed);
        ended.Message.ShouldNotBeNull().ShouldContain("settings.json");
        pec.IsCapturing.ShouldBeFalse();
        CurveFiles().ShouldHaveSingleItem();
    }

    [Fact]
    [Trait("Category", "Slow")]
    public void A_new_curve_is_played_where_it_was_captured_whatever_shift_the_last_one_had()
    {
        var pec = ConnectAndTrack(out _);
        pec.SetPhaseShift(40);

        Capture(pec);

        _h.Settings.GetSlot(1).Pec.PhaseShiftDegrees.ShouldBe(0);
    }

    [Fact]
    [Trait("Category", "Slow")]
    public void The_session_log_says_what_was_captured_and_what_is_playing_and_what_it_did()
    {
        var pec = ConnectAndTrack(out _);
        var name = Capture(pec);
        Quiet(pec);
        pec.SetPlayback(true);
        Wait(() => pec.Read().Playback.Active, "playback to correct");
        Quiet(pec);

        var said = _h.Monitor.Entries.Select(e => e.Message).Where(m => m.StartsWith("PEC")).ToList();
        var log = string.Join(Environment.NewLine, said);
        said.ShouldContain(m => Regex.IsMatch(m, @"^PEC capture started: 1 worm turns from Simulator; worm \d+ steps, "
            + @"[\d.]+ s \(from the (mount|worm period setting)\); declination -?[\d.]+°$"), log);
        said.ShouldContain(m => Regex.IsMatch(m,
            @"^PEC capture summary: curve made; \d+ samples, [\d.]+ of 1 turns, \d+ s$"), log);
        said.ShouldContain(m => Regex.IsMatch(m, $@"^PEC playback started: curve {Regex.Escape(name)}, gain [\d.]+, "
            + @"phase shift [+-]?[\d.]+°, worm \d+ steps, step offset -?\d+$"), log);
        said.ShouldContain(m => Regex.IsMatch(m, @"^PEC playback stopped after [\d.]+ min: \d+ worm turns, "
            + @"largest correction [\d.]+″/s, paused \d+ times, \d+ failed looks$"), log);
    }

    [Fact]
    [Trait("Category", "Slow")]
    public void A_capture_that_ends_without_a_curve_says_how_far_it_got()
    {
        var pec = ConnectAndTrack(out _);
        // Five turns, so that it is nowhere near ending by itself when it is stopped.
        pec.StartCapture(PecSource.Simulator, 5);
        // Stopped once it has got somewhere, however late the engine's looks come.
        Wait(() => pec.Read().Capture is { Samples.Count: >= 3, CyclesDone: > 0.02 },
            "the capture to gather something");
        var got = pec.Read().Capture;
        pec.StopCapture();

        var said = _h.Monitor.Entries.Select(e => e.Message).ToList();
        var summary = said
            .Select(m => Regex.Match(m, @"^PEC capture summary: Stopped; (\d+) samples, ([\d.]+) of 5 turns, \d+ s$"))
            .SingleOrDefault(m => m.Success);
        summary.ShouldNotBeNull(string.Join(Environment.NewLine, said));
        // No less than it had got to when it was last read, which was somewhere.
        int.Parse(summary.Groups[1].Value, CultureInfo.InvariantCulture)
            .ShouldBeGreaterThanOrEqualTo(got.Samples.Count);
        double.Parse(summary.Groups[2].Value, CultureInfo.InvariantCulture)
            .ShouldBeGreaterThanOrEqualTo(got.CyclesDone - 0.01);
    }

    [Fact]
    [Trait("Category", "Slow")]
    public void The_status_says_why_playback_cannot_start()
    {
        var pec = ConnectAndTrack(out _);
        pec.Status().ShouldBe(new PecStatus(false, false, false, PecWhy.NoCurve, null));

        pec.StartCapture(PecSource.Simulator, 1);
        pec.Status().Why.ShouldBe(PecWhy.Busy);
        Wait(() => pec.Read().Capture.Stage is PecCaptureStage.Done or PecCaptureStage.Failed,
            "the capture to end", 60);
        Quiet(pec);

        var ready = pec.Status();
        ready.Ready.ShouldBeTrue();
        ready.Why.ShouldBe(PecWhy.None);
    }
}
