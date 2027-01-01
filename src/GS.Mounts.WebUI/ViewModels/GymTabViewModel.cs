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
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Gym;

namespace GS.Mounts.WebUI.ViewModels;

/// <summary>A workout that can be chosen.</summary>
public enum GymWorkout
{
    /// <summary>The cable check and a gentle sweep of each axis, near home.</summary>
    Gentle,
    /// <summary>Everything there is for the main gears.</summary>
    Full,
    /// <summary>What the user picks from all the tests.</summary>
    Own
}

/// <summary>What is to be started.</summary>
public enum GymAim
{
    /// <summary>The chosen workout.</summary>
    Workout,
    /// <summary>The cable check, from the beginning.</summary>
    Cables,
    /// <summary>The cable check of another range, which is then saved.</summary>
    Range,
    /// <summary>The trip to where a run starts.</summary>
    Origin
}

/// <summary>A question that stands in front of the tab.</summary>
public enum GymDialog
{
    /// <summary>None.</summary>
    None,
    /// <summary>Whether anything has changed since the cables were checked.</summary>
    Changed,
    /// <summary>The risks.</summary>
    Start
}

/// <summary>What the Gym tab shows and does for one page. It is that page to the server: a run ends with it.</summary>
/// <param name="panel">The mount.</param>
/// <param name="time">The time, for the preview; null for the computer's.</param>
public sealed class GymTabViewModel(IMountPanel panel, TimeProvider? time = null)
{
    /// <summary>The tests there are so far, in the order of the design.</summary>
    public static IReadOnlyList<GymTest> Tests { get; } =
        [GymTest.CableCheck, GymTest.HomeMark, GymTest.Axis1Sweep, GymTest.Axis2Sweep, GymTest.BothSweep, GymTest.FillGaps];

    /// <summary>The most loops.</summary>
    public const int MostLoops = 100;

    // More than the last digits of a position that stands still wander, in degrees.
    private const double Moved = 0.05;

    private readonly Lock _gate = new();
    private MountSnapshot? _mount;
    private int _asking;
    private GymRequest? _asked;
    private GymAim _aim;
    private bool _afresh, _mine, _gone;

    /// <summary>The page.</summary>
    public Guid Page { get; } = Guid.NewGuid();

    /// <summary>The run, as last read.</summary>
    public GymState State { get; private set; } = new();

    /// <summary>A run is on, this page's or another's.</summary>
    public bool Running => State.Phase != GymPhase.Idle;

    /// <summary>It is this page's.</summary>
    public bool Mine => Running && State.Page == Page;

    /// <summary>The workout chosen.</summary>
    public GymWorkout Workout { get; set; }

    /// <summary>The tests picked for a workout of the user's own.</summary>
    public HashSet<GymTest> Picked { get; } = [];

    /// <summary>Sweeps go at full speed.</summary>
    public bool Fast { get; set; }

    /// <summary>How many times the workout is done.</summary>
    public int Loops { get; set; } = 1;

    /// <summary>The five ticks, in their order.</summary>
    public bool[] Ticked { get; } = new bool[5];

    /// <summary>The range as it stands in the boxes, in the order of <see cref="GymRange"/>.</summary>
    public int[] Wanted { get; } = [30, 30, 30, 30];

    /// <summary>The question that is open.</summary>
    public GymDialog Dialog { get; private set; }

    /// <summary>Why the last start was refused.</summary>
    public IReadOnlyList<GymReason> Refusals { get; private set; } = [];

    /// <summary>What the 3D model shows in place of the mount, or null.</summary>
    public GymPreview? Preview { get; private set; }

    /// <summary>A command failed.</summary>
    public string? Error { get; private set; }

    /// <summary>What the start that is asked about would do.</summary>
    public IReadOnlyList<GymPlan> Plans { get; private set; } = [];

    /// <summary>Why a test cannot run.</summary>
    public IReadOnlyDictionary<GymTest, GymReason> Cannot { get; private set; } = new Dictionary<GymTest, GymReason>();

    /// <summary>The message that the link was lost was read and closed.</summary>
    public bool LostRead { get; set; }

    /// <summary>A run that this page saw ended with the mount out of reach.</summary>
    public bool Lost => _seen && !LostRead && !Running && State.End == GymEnd.LinkLost;

    private bool _seen, _ranged;

    private GymTicks Ticks => new(Ticked[0], Ticked[1], Ticked[2], Ticked[3], Ticked[4]);

    /// <summary>Something can be started.</summary>
    public bool CanStart => !Running && Ticks.All;

    /// <summary>The refusal is for where the mount stands, and it can be taken to where a run starts.</summary>
    public bool CanGoToOrigin => !Running && Refusals.Any(r => r.Key is "GymOutsideRange" or "GymTooNearLimit");

    /// <summary>The range in the boxes is not the one that is saved.</summary>
    public bool RangeChanged => WantedRange != State.Range;

    /// <summary>It lets cables wind up.</summary>
    public bool RangeWide => Wanted.Any(degrees => degrees > 90);

    private GymRange WantedRange => new(Wanted[0], Wanted[1], Wanted[2], Wanted[3]);

    /// <summary>The tests of the chosen workout, in order.</summary>
    public IReadOnlyList<GymTest> Chosen => Workout switch
    {
        GymWorkout.Gentle => [GymTest.CableCheck, GymTest.Axis1Sweep, GymTest.Axis2Sweep],
        GymWorkout.Full =>
            [GymTest.CableCheck, GymTest.Axis1Sweep, GymTest.Axis2Sweep, GymTest.BothSweep, GymTest.FillGaps],
        _ => [.. Tests.Where(Picked.Contains)]
    };

    /// <summary>The degrees that each axis turns in one loop of what is asked about.</summary>
    public (double Axis1, double Axis2) Turns
    {
        get
        {
            var (axis1, axis2) = (0.0, 0.0);
            foreach (var moves in Plans.Select(p => p.Moves))
            {
                for (var i = 1; i < moves.Count; i++)
                {
                    axis1 += Math.Abs(moves[i].To.Axis1Degrees - moves[i - 1].To.Axis1Degrees);
                    axis2 += Math.Abs(moves[i].To.Axis2Degrees - moves[i - 1].To.Axis2Degrees);
                }
            }
            return (axis1, axis2);
        }
    }

    /// <summary>About how long all the loops take. Cables that were checked in the first are not checked again.</summary>
    public TimeSpan Takes
    {
        get
        {
            var all = Plans.Aggregate(TimeSpan.Zero, (sum, plan) => sum + plan.Expected);
            var check = Plans.Where(p => p.Choice.Test == GymTest.CableCheck)
                .Aggregate(TimeSpan.Zero, (sum, plan) => sum + plan.Expected);
            return check + (all - check) * AskedLoops;
        }
    }

    /// <summary>The loops of what is asked about.</summary>
    public int AskedLoops => _asked?.Loops ?? 1;

    /// <summary>Reads the run again. Called as the page draws itself.</summary>
    public void Refresh()
    {
        State = panel.ReadGym();
        if (Running || Preview is { Over: true }) EndPreview();
        if (Running)
        {
            (_seen, LostRead) = (true, false);
            (_ranged, Clearing) = (false, false);
            lock (_gate) _mine |= Mine;
            return;
        }
        // The boxes follow what is saved when the tab opens, and again after each run.
        if (!_ranged)
        {
            _ranged = true;
            var range = State.Range;
            (Wanted[0], Wanted[1], Wanted[2], Wanted[3]) =
                (range.Axis1Minus, range.Axis1Plus, range.Axis2Minus, range.Axis2Plus);
        }
        lock (_gate)
        {
            if (!_mine) return;
            _mine = false;
        }
        Array.Clear(Ticked);
    }

    /// <summary>Tells it how the mount stands. One that moves, or is no longer there, ends a preview.</summary>
    public void Watch(MountSnapshot? mount)
    {
        _mount = mount;
        if (Preview is { } shown && (mount is null || Moves(mount) || GymPreview.Turn(shown.From, At(mount)) > Moved))
            EndPreview();
    }

    /// <summary>Plays the chosen workout on the 3D model. The mount is told nothing.</summary>
    public void ShowFirst() => Try("PreviewGym", () =>
    {
        EndPreview();
        int asking;
        lock (_gate) asking = _asking;
        Refusals = [];
        if (Running || _mount is not { } mount) return;
        if (Moves(mount))
        {
            Refusals = [new GymReason("GymMoving")];
            return;
        }
        var request = Wish(GymAim.Workout, false);
        if (request.Tests.Count == 0)
        {
            Refusals = [new GymReason("GymNothingChosen")];
            return;
        }
        var plans = panel.PreviewGym(request);
        if (plans.Count > 0 && plans.All(p => p.CannotRun is not null))
        {
            Refusals = Hindrances(plans);
            return;
        }
        var preview = new GymPreview(plans, At(mount), time ?? TimeProvider.System);
        // Planning takes a moment, and Start, Stop or the mount itself may have come in it.
        lock (_gate)
        {
            if (asking == _asking && !_gone && _mount is { } now && !Moves(now)) Preview = preview;
        }
    });

    private void EndPreview()
    {
        lock (_gate) (Preview, _asking) = (null, _asking + 1);
    }

    private static bool Moves(MountSnapshot mount) => mount.Slew != SlewState.None || mount.Tracking;

    private static AxisPosition At(MountSnapshot mount) => new(mount.Axis1.Degrees, mount.Axis2.Degrees);

    private static IReadOnlyList<GymReason> Hindrances(IReadOnlyList<GymPlan> plans) =>
        [.. plans.Select(p => p.CannotRun!).DistinctBy(r => (r.Key, string.Join('|', r.Figures)))];

    /// <summary>Works out which tests cannot run as things stand. It may take a moment, and asks nothing of the mount.</summary>
    public void Look()
    {
        var plans = panel.PreviewGym(new GymRequest(Page, [.. Tests.Select(t => Choice(t))], 1, Ticks, false));
        Cannot = plans.Where(p => p.CannotRun is not null).ToDictionary(p => p.Choice.Test, p => p.CannotRun!);
    }

    /// <summary>Start was pressed: asks what has to be asked first.</summary>
    public void Press(GymAim aim) => Try("Gym", () =>
    {
        EndPreview();
        (Refusals, _aim, _afresh) = ([], aim, aim == GymAim.Cables);
        State = panel.ReadGym();
        if (!CanStart) return;
        if (aim is not (GymAim.Cables or GymAim.Origin) && State is { CablesCheckedUtc: not null, CablesAnswered: false })
        {
            Dialog = GymDialog.Changed;
            return;
        }
        Prepare();
    });

    /// <summary>Nothing has changed on the mount since the cables were checked.</summary>
    public void NothingChanged() => Try("GymCablesUnchanged", () =>
    {
        panel.GymCablesUnchanged();
        Prepare();
    });

    /// <summary>Something has, or may have: the cable check comes first, and from the beginning.</summary>
    public void CheckAgain() => Try("Gym", () =>
    {
        _afresh = true;
        Prepare();
    });

    /// <summary>The user agreed to the risks.</summary>
    public void Agree() => Try("StartGym", () =>
    {
        if (Dialog != GymDialog.Start || _asked is not { } asked) return;
        (Dialog, _asked, Marked, Picking) = (GymDialog.None, null, null, null);
        lock (_gate)
        {
            // A page that has gone starts nothing.
            if (_gone) return;
            _mine = true;
        }
        Refusals = panel.StartGym(asked with { Agreed = true });
        bool gone;
        lock (_gate)
        {
            if (Refusals.Count > 0) _mine = false;
            gone = _gone;
        }
        // It went while the start was being made.
        if (gone) panel.GymLeft(Page);
    });

    /// <summary>Closes a question without doing anything.</summary>
    public void Close() => (Dialog, _asked) = (GymDialog.None, null);

    /// <summary>Stops the mount at once, whether a run is on or not.</summary>
    public void Stop()
    {
        Close();
        EndPreview();
        Try("StopGym", panel.StopGym);
    }

    /// <summary>Escape stops a run, and closes a question when there is none.</summary>
    public void Escape()
    {
        if (panel.ReadGym().Phase != GymPhase.Idle) Stop();
        else Close();
    }

    /// <summary>Answers the question of the run.</summary>
    public void Answer(bool yes) => Try("AnswerGym", () => panel.AnswerGym(yes));

    /// <summary>Marks where the axes are now.</summary>
    public void Mark() => Try("MarkGymSpot", () => Marked = panel.MarkGymSpot());

    /// <summary>What the last press of Mark this spot marked; none if nothing had moved. Null before it in this run.</summary>
    public IReadOnlyList<GymMark>? Marked { get; private set; }

    /// <summary>The gear map, as last read.</summary>
    public GymMapView Map { get; private set; } = GymMapView.Empty;

    /// <summary>The last minutes of the run that is on, or of the last one.</summary>
    public IReadOnlyList<GymSample> Trace { get; private set; } = [];

    /// <summary>The runs kept, newest first.</summary>
    public IReadOnlyList<GymPastRun> Runs { get; private set; } = [];

    /// <summary>When the run started whose results the user wants to see; null for the newest.</summary>
    public DateTime? Picking { get; set; }

    /// <summary>The run whose results are shown, or null if there is none.</summary>
    public GymPastRun? Shown => Runs.FirstOrDefault(r => r.StartedUtc == Picking) ?? Runs.FirstOrDefault();

    /// <summary>It is asked whether to clear the gear map.</summary>
    public bool Clearing { get; set; }

    /// <summary>Reads the gear map, the chart and the results again. It may take a moment the first time.</summary>
    public void ReadGears()
    {
        Map = panel.ReadGymMap();
        Trace = panel.ReadGymTrace();
        Runs = panel.ReadGymRuns();
    }

    /// <summary>Starts a new gear map: the old one and its marks are gone.</summary>
    public void NewMap() => Try("StartNewGymMap", () =>
    {
        Clearing = false;
        panel.StartNewGymMap();
        ReadGears();
    });

    /// <summary>The user says that a clutch was released.</summary>
    public void ClutchReleased() => Try("GymClutchReleased", () =>
    {
        panel.GymClutchReleased();
        ReadGears();
    });

    /// <summary>The results of a run were saved as a file by the browser.</summary>
    public void Saved(GymPastRun run) => panel.NoteView("SaveGymResults",
        run.StartedUtc.ToString("u", System.Globalization.CultureInfo.InvariantCulture));

    /// <summary>The browser says that the page is there.</summary>
    public void Here(bool visible) => panel.GymHere(Page, visible);

    /// <summary>The browser was lost. A run that this page started ends.</summary>
    public void Left()
    {
        bool mine;
        lock (_gate) mine = _mine;
        if (mine) Try("GymLeft", () => panel.GymLeft(Page));
    }

    /// <summary>The tab is taken away, for good.</summary>
    public void Gone()
    {
        lock (_gate) _gone = true;
        EndPreview();
        Left();
    }

    /// <summary>The user has read what went wrong.</summary>
    public void ErrorRead() => Error = null;

    private GymChoice Choice(GymTest test) => new(test,
        Fast && Workout != GymWorkout.Gentle && test > GymTest.HomeMark ? GymWay.Fast : GymWay.Gentle);

    private void Prepare()
    {
        Dialog = GymDialog.None;
        var request = Wish(_aim, _afresh);
        Refusals = panel.WhyNotGym(request);
        if (Refusals.Count > 0) return;
        Plans = _aim == GymAim.Origin ? [] : panel.PreviewGym(request);
        // With nothing that can run there is nothing to agree to.
        if (Plans.Count > 0 && Plans.All(p => p.CannotRun is not null))
        {
            Refusals = Hindrances(Plans);
            return;
        }
        (_asked, Dialog) = (request, GymDialog.Start);
    }

    private GymRequest Wish(GymAim aim, bool afresh)
    {
        var request = new GymRequest(Page, [Choice(GymTest.CableCheck)], 1, Ticks, false, Afresh: afresh);
        switch (aim)
        {
            case GymAim.Cables:
                return request;
            case GymAim.Range:
                return request with { Wider = WantedRange };
            case GymAim.Origin:
                return request with { Tests = [], OnlyToOrigin = true, Afresh = false };
        }
        var tests = Chosen.Select(Choice).ToList();
        // Without one the run would have nowhere to go.
        if (tests.Count > 0 && tests[0].Test != GymTest.CableCheck && (afresh || State.CablesCheckedUtc is null))
            tests.Insert(0, Choice(GymTest.CableCheck));
        return request with
        {
            Tests = tests, Loops = Math.Clamp(Loops, 1, MostLoops),
            Within = Workout == GymWorkout.Gentle ? GymRange.Start : null
        };
    }

    private void Try(string what, Action act)
    {
        try
        {
            Error = null;
            act();
        }
        catch (Exception e)
        {
            Error = e.Message;
            panel.NoteFailure(what, e);
        }
    }
}
