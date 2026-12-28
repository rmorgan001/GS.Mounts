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
using System.Text.Json.Nodes;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.LocalServer.Sessions;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>
/// What the tests of the PEC engine share: a mount with the PEC tab on, whose Simulator turns a worm in 30 seconds
/// and is its own error source. The tests take most of their time waiting for that worm, so they are in several
/// classes, which xUnit runs beside each other.
/// </summary>
public abstract class PecEngineTestBase : IDisposable
{
    protected readonly SessionHarness _h = new();

    protected PecEngineTestBase()
    {
        _h.Configure(1, s => s with
        {
            ShowPecTab = true,
            DriverSettings = new JsonObject { ["wormPeriodSeconds"] = 30, ["periodicErrorArcseconds"] = 10 }
        });
    }

    private readonly List<SlotManager> _others = [];

    public void Dispose()
    {
        foreach (var slots in _others) slots.Dispose();
        _h.Dispose();
    }

    // With something of the services changed for the engine, if that is given.
    protected PecEngine ConnectAndTrack(out MountSession session, SessionServices? services = null)
    {
        if (services is not null) _others.Add(new SlotManager(services));
        session = services is null ? _h.Session() : _others[^1][1];
        session.Connect(1);
        session.Command(layer => layer.Tracking = true);
        var pec = session.Pec;
        // The engine has looked at the connection and learned the worm: a capture begun sooner would be ended by that
        // look.
        Wait(() => pec.Read().Available, "the engine to see the mount");
        return pec;
    }

    // Looks now and then: the engine's own timer shares the lock that reading its state takes, and a tight loop of
    // reads would starve it.
    protected static void Wait(Func<bool> condition, string what, int seconds = 30)
    {
        var end = DateTime.UtcNow.AddSeconds(seconds);
        while (!condition())
        {
            if (DateTime.UtcNow > end) throw new TimeoutException($"Waited for {what}");
            Thread.Sleep(100);
        }
    }

    // The engine has looked at things as they are now, and has done whatever a look of them does: its looks come one at
    // a time, so the second to end from now began after now.
    protected static void Looked(PecEngine pec, string what = "the engine to look")
    {
        var from = pec.Looks;
        Wait(() => pec.Looks >= from + 2, what);
    }

    // The worm's phase as the card gives it, and when the position it was worked out from was measured, by the mount's
    // clock. The card is read between two readings of the mount's position, and taken when both are the same one.
    internal static (double Phase, long Ticks) CardPhase(PecEngine pec, MountSession session)
    {
        var mount = session.Mount;
        (double Phase, long Ticks) found = default;
        Wait(() =>
        {
            var position = mount.State.Current;
            if (pec.Read().Phase is not { } phase || mount.State.Current.SampleTicks != position.SampleTicks)
                return false;
            found = (phase, position.SampleTicks);
            return true;
        }, "the card's phase of one position");
        return found;
    }

    // Captures a worm turn of the Simulator's own error and returns the model's name.
    // The engine looks twice a second, and a computer busy enough to miss nearly half its looks in a worm turn leaves
    // too few samples for a curve: that says nothing of what these tests are about, and the turn is captured again.
    protected static string Capture(PecEngine pec)
    {
        var capture = CaptureToItsEnd(pec);
        capture.Stage.ShouldBe(PecCaptureStage.Done, capture.Message);
        return capture.ModelName!;
    }

    // The same, to whatever end it comes with the samples it needs. Something can be held from when it has begun.
    protected static PecCaptureState CaptureToItsEnd(PecEngine pec, Func<IDisposable>? held = null)
    {
        PecCaptureState capture;
        var tries = 0;
        do
        {
            pec.StartCapture(PecSource.Simulator, 1);
            using (held?.Invoke())
                Wait(() => pec.Read().Capture.Stage is PecCaptureStage.Done or PecCaptureStage.Failed,
                    "a worm turn to be captured", 120);
            capture = pec.Read().Capture;
        } while (capture.Stage == PecCaptureStage.Failed && ++tries < 4
                 && capture.Message?.Contains("samples are needed", StringComparison.Ordinal) == true);
        return capture;
    }

    // Playback is off, so that what the tab says about the curve's step is read for the curve and not for the playing.
    protected static void Quiet(PecEngine pec)
    {
        pec.SetPlayback(false);
        Wait(() => !pec.Read().Playback.Running, "playback to stop");
    }

    protected string CurveFolder => Path.Combine(_h.Services.PecFolder!, Infrastructure.Logging.LogFiles.FolderOf(1));

    protected string[] CurveFiles() =>
        [.. Directory.GetFileSystemEntries(CurveFolder).Select(p => Path.GetFileName(p))];
}
