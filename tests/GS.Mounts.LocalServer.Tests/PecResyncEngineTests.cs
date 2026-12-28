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
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.LocalServer.Sessions;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>
/// Resyncing PEC's curve: what becomes of the curve's file when something else has it.
/// </summary>
public sealed class PecResyncEngineTests : PecEngineTestBase
{
    [Fact]
    [Trait("Category", "Slow")]
    public void A_resync_of_a_curve_whose_file_has_become_a_newer_one_writes_nothing()
    {
        var pec = ConnectAndTrack(out _);
        var name = Capture(pec);
        var folder = Path.Combine(_h.Services.PecFolder!, Infrastructure.Logging.LogFiles.FolderOf(1));
        const string newer = """{ "formatVersion": 2, "a": { "sine": [8] } }""";
        File.WriteAllText(Path.Combine(folder, name + ".json"), newer);

        var ended = Resync(pec);

        ended.Stage.ShouldBe(PecCaptureStage.Failed);
        ended.Message.ShouldNotBeNull().ShouldContain(name + ".json");
        Directory.GetFiles(folder).Select(Path.GetFileName).ShouldBe([name + ".json"]);
        File.ReadAllText(Path.Combine(folder, name + ".json")).ShouldBe(newer);
        pec.Read().Models.Select(m => m.Name).ShouldBe([name]);
    }

    // Resyncs the chosen curve over a worm turn, as far as the writing of it. A busy computer may give the resync too
    // few samples or a poor fit: it then never comes to writing, and is made again.
    private static PecCaptureState Resync(PecEngine pec)
    {
        PecCaptureState ended;
        var tries = 0;
        do
        {
            pec.StartResync(PecSource.Simulator, 1);
            Wait(() => pec.Read().Capture.Stage is PecCaptureStage.Done or PecCaptureStage.Failed,
                "the resync to end", 120);
            ended = pec.Read().Capture;
        } while (ended is { Stage: PecCaptureStage.Failed, Resync: not { Good: true } } && ++tries < 4);

        ended.Resync.ShouldNotBeNull(ended.Message).Good.ShouldBeTrue(ended.Message);
        return ended;
    }

    // As a backup program or this program's own copier reads it: Windows replaces no file that anything has open.
    private FileStream ReadShared(string name) => new(Path.Combine(CurveFolder, name + ".json"), FileMode.Open,
        FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

    [Fact]
    [Trait("Category", "Slow")]
    public void A_resync_waits_for_a_curve_file_that_is_being_read_and_is_not_lost()
    {
        FileStream? reader = null;
        var waited = 0;
        var pec = ConnectAndTrack(out _, _h.Services with
        {
            PecWait = () =>
            {
                if (reader is null) return;
                waited++;
                reader.Dispose();
            }
        });
        var name = Capture(pec);

        using (reader = ReadShared(name))
        {
            var ended = Resync(pec);
            ended.Stage.ShouldBe(PecCaptureStage.Done, ended.Message);
        }

        waited.ShouldBeGreaterThan(0);
        CurveFiles().ShouldBe([name + ".json", name + " before resync.json"], ignoreOrder: true);
    }

    [Fact]
    [Trait("Category", "Slow")]
    public void A_resync_whose_curve_file_stays_open_elsewhere_ends_and_leaves_no_copies()
    {
        var pec = ConnectAndTrack(out _, _h.Services with { PecWait = () => { } });
        var name = Capture(pec);
        var before = File.ReadAllText(Path.Combine(CurveFolder, name + ".json"));

        using (ReadShared(name))
        {
            var ended = Resync(pec);

            ended.Stage.ShouldBe(PecCaptureStage.Failed);
            ended.Message.ShouldNotBeNull().ShouldContain(name + ".json");
            ended.Message.ShouldContain("another program");
            pec.IsCapturing.ShouldBeFalse(); // so no later look can write another
            CurveFiles().ShouldBe([name + ".json"]);
        }

        File.ReadAllText(Path.Combine(CurveFolder, name + ".json")).ShouldBe(before);
        pec.Read().Models.Select(m => m.Name).ShouldBe([name]);
        // Let go of, it can be made again.
        Resync(pec).Stage.ShouldBe(PecCaptureStage.Done);
        CurveFiles().ShouldBe([name + ".json", name + " before resync.json"], ignoreOrder: true);
    }
}
