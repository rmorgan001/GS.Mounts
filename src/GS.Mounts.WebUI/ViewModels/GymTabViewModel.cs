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
    /// <summary>One section of an axis, slowly and over and over.</summary>
    Stiff,
    /// <summary>The motors and the small gears.</summary>
    Motors,
    /// <summary>What the user picks from all the tests.</summary>
    Own
}

/// <summary>What is to be started.</summary>
public enum GymAim
{
    /// <summary>The chosen workout.</summary>
    Workout,
    /// <summary>The trip to where a run starts, and then the chosen workout.</summary>
    Origin
}

/// <summary>A question that stands in front of the tab.</summary>
public enum GymDialog
{
    /// <summary>None.</summary>
    None,
    /// <summary>The risks.</summary>
    Start
}

/// <summary>What the Gym tab shows and does for one page. A run goes on without it.</summary>
/// <param name="panel">The mount.</param>
/// <param name="keeper">The browser tab, which a run ends with.</param>
/// <param name="time">The time, for the preview; null for the computer's.</param>
public sealed class GymTabViewModel(IMountPanel panel, GymKeeper keeper, TimeProvider? time = null)
{
    /// <summary>The tests there are so far, in the groups of the design, each with the name of its text.</summary>
    public static IReadOnlyList<(string Name, IReadOnlyList<GymTest> Tests)> Groups { get; } =
    [
        ("GymGroupCheck", [GymTest.CableCheck, GymTest.HomeMark]),
        ("GymGroupGears", [GymTest.Axis1Sweep, GymTest.Axis2Sweep, GymTest.BothSweep, GymTest.FillGaps, GymTest.SlowCrawl,
            GymTest.OneSection, GymTest.WormTurns]),
        ("GymGroupMotors", [GymTest.SpeedLadder, GymTest.Reversals, GymTest.StartsAndStops, GymTest.StoppingDistance,
            GymTest.Endurance, GymTest.HeavyLoad])
    ];

    /// <summary>All of them, in that order.</summary>
    public static IReadOnlyList<GymTest> Tests { get; } = [.. Groups.SelectMany(g => g.Tests)];

    /// <summary>The most loops.</summary>
    public const int MostLoops = 100;

    // More than the last digits of a position that stands still wander, in degrees.
    private const double Moved = 0.05;

    private readonly Lock _gate = new();
    private MountSnapshot? _mount;
    private int _asking;
    private GymRequest? _asked;
    private GymAim _aim;
    private bool _mine, _gone;

    /// <summary>The browser tab.</summary>
    public Guid Page => keeper.Page;

    /// <summary>The run, as last read.</summary>
    public GymState State { get; private set; } = new();

    /// <summary>A run is on, this page's or another's.</summary>
    public bool Running => State.Phase != GymPhase.Idle;

    /// <summary>
    /// The card shows its back: the run, and after it what came of it. A run turns it, and only the user turns it back.
    /// </summary>
    public bool Turned => Running || _turned;

    /// <summary>There is something to turn the card for.</summary>
    public bool HasBack => State.End != GymEnd.None || Shown is not null;

    /// <summary>Turns the card. It stays as it is during a run.</summary>
    public void TurnOver(bool toBack) => _turned = toBack;

    /// <summary>It was started in this browser tab.</summary>
    public bool Mine => Running && State.Page == Page;

    /// <summary>The workout chosen.</summary>
    public GymWorkout Workout { get; set; }

    /// <summary>The tests picked for a workout of the user's own.</summary>
    public HashSet<GymTest> Picked { get; } = [];

    private readonly Dictionary<GymTest, GymValues> _values = [];

    private GymValues _stiff = GymValues.For(GymTest.SlowCrawl);

    /// <summary>What is chosen for a test picked by the user.</summary>
    /// <param name="test">Which.</param>
    public GymValues ValuesOf(GymTest test) => _values.GetValueOrDefault(test) ?? GymValues.For(test);

    /// <summary>Chooses it.</summary>
    /// <param name="test">Which.</param>
    /// <param name="values">What; a number that makes no sense is brought to the nearest that does.</param>
    public void Set(GymTest test, GymValues values) => (_values[test], Changes) = (values.Sane(), Changes + 1);

    /// <summary>The axis and the section of <see cref="GymWorkout.Stiff"/>.</summary>
    public GymValues Stiff
    {
        get => _stiff;
        // It is no longer the one around a mark.
        set => (_stiff, StiffPlace, Changes) = (value.Sane(), OwnPlace, Changes + 1);
    }

    /// <summary>In <see cref="StiffPlace"/>: the user gives the section.</summary>
    public const string OwnPlace = "own";

    /// <summary>The places that were marked, the newest first.</summary>
    public IReadOnlyList<GymSpot> Spots { get; private set; } = [];

    /// <summary>
    /// Where <see cref="GymWorkout.Stiff"/> is to work: <see cref="KeyOf"/> a marked place, <see cref="OwnPlace"/>, or
    /// empty while nothing is chosen. It works nowhere by itself.
    /// </summary>
    public string StiffPlace { get; private set; } = "";

    /// <summary>What a marked place is called in <see cref="StiffPlace"/>.</summary>
    /// <param name="spot">The place.</param>
    public static string KeyOf(GymSpot spot) => FormattableString.Invariant($"{spot.Axis} {spot.Utc.Ticks}");

    /// <summary>Chooses where <see cref="GymWorkout.Stiff"/> is to work.</summary>
    /// <param name="place">As <see cref="StiffPlace"/>.</param>
    public void ChooseStiff(string? place)
    {
        StiffPlace = place ?? "";
        if (StiffSpot is { } spot) _stiff = spot.Section ?? _stiff;
        else if (StiffPlace != OwnPlace) StiffPlace = "";
        Changes++;
    }

    /// <summary>The marked place chosen for <see cref="GymWorkout.Stiff"/>, if it is one.</summary>
    public GymSpot? StiffSpot => Spots.FirstOrDefault(s => KeyOf(s) == StiffPlace);

    /// <summary><see cref="GymWorkout.Stiff"/> has nowhere to work: nothing is marked or chosen, or it is out of reach.</summary>
    public bool StiffMissing => Workout == GymWorkout.Stiff
        && (Spots.Count == 0 || StiffPlace.Length == 0 || StiffSpot is { Section: null });

    /// <summary>Takes away the marks of the place chosen. With none left there is no such workout to choose.</summary>
    public void RemoveStiff() => Try("Gym", () =>
    {
        if (StiffSpot is not { } spot) return;
        panel.RemoveGymSpot(spot);
        Spots = panel.ReadGymSpots();
        if (Spots.Count == 0) Workout = GymWorkout.Gentle;
        ChooseStiff("");
    });

    /// <summary>Grows with each change of a value: what can run has to be looked at again.</summary>
    public int Changes { get; private set; }

    /// <summary>A test that cannot run with the values chosen for it, and could with others.</summary>
    /// <param name="why">Why it cannot.</param>
    public static bool ValuesAmiss(GymReason? why) => why?.Key is "GymValueSection" or "GymWormUnknown";

    /// <summary>Sweeps go at full speed. Only for a workout of the user's own.</summary>
    public bool Fast { get; set; }

    /// <summary>How many times the workout is done.</summary>
    public int Loops { get; set; } = 1;

    /// <summary>The user says that the cables are free and the mount is ready. It is asked before every run.</summary>
    public bool Ready { get; set; }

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

    /// <summary>What the user is told of before the start that is asked about.</summary>
    public IReadOnlyList<GymReason> Warnings => With(State.Warnings, Plans);

    /// <summary>Adds what a steady move calls for. It comes last, next to the risks.</summary>
    /// <param name="said">What is told of already.</param>
    /// <param name="plans">What is to be done.</param>
    public static IReadOnlyList<GymReason> With(IReadOnlyList<GymReason> said, IReadOnlyList<GymPlan> plans) =>
        plans.Any(p => p.Moves.Any(m => m.Rate is not null)) ? [.. said, new GymReason("GymWarnSteady")] : said;

    /// <summary>Why a test cannot run.</summary>
    public IReadOnlyDictionary<GymTest, GymReason> Cannot { get; private set; } = new Dictionary<GymTest, GymReason>();

    /// <summary>The message that the link was lost was read and closed.</summary>
    public bool LostRead { get; set; }

    /// <summary>A run that this page saw ended with the mount out of reach.</summary>
    public bool Lost => _seen && !LostRead && !Running && State.End == GymEnd.LinkLost;

    private bool _seen;
    private bool _turned;

    /// <summary>Something can be started.</summary>
    public bool CanStart => !Running && Ready && !CablesNotTicked && !StiffMissing;

    /// <summary>In a workout of the user's own the cable check is ticked anew for every start, and was not yet.</summary>
    public bool CablesNotTicked => Workout == GymWorkout.Own && !Picked.Contains(GymTest.CableCheck);

    /// <summary>The refusal is for where the mount stands, and it can be taken to where a run starts.</summary>
    public bool CanGoToOrigin => !Running && Refusals.Any(r => r.Key is "GymNotHome" or "GymOutsideRange" or "GymTooNearLimit");

    /// <summary>Saves how far one axis may turn in all, half of it each way from where a run starts.</summary>
    /// <param name="axis">Which.</param>
    /// <param name="total">How far, in degrees.</param>
    public void Turn(Axis axis, int total) => Try("SaveGymRange", () =>
    {
        var each = Math.Clamp(total / 2, 0, GymRange.Widest);
        var range = panel.ReadGym().Range;
        panel.SaveGymRange(axis == Axis.Axis1
            ? range with { Axis1Minus = each, Axis1Plus = each }
            : range with { Axis2Minus = each, Axis2Plus = each });
        State = panel.ReadGym();
    });

    /// <summary>How far one axis may turn in all, as it is saved.</summary>
    /// <param name="axis">Which.</param>
    public int Total(Axis axis) => State.Range.Total(axis);

    /// <summary>The tests of the chosen workout, in order.</summary>
    public IReadOnlyList<GymTest> Chosen => Workout switch
    {
        GymWorkout.Gentle => [GymTest.CableCheck, GymTest.Axis1Sweep, GymTest.Axis2Sweep],
        GymWorkout.Full =>
            [GymTest.CableCheck, GymTest.Axis1Sweep, GymTest.Axis2Sweep, GymTest.BothSweep, GymTest.FillGaps],
        GymWorkout.Stiff => [GymTest.CableCheck, GymTest.SlowCrawl, GymTest.OneSection],
        GymWorkout.Motors => [GymTest.CableCheck, GymTest.SpeedLadder, GymTest.Reversals, GymTest.StartsAndStops,
            GymTest.StoppingDistance, GymTest.HeavyLoad],
        _ when Picked.Count == 0 => [],
        // The cables are checked at every start, ticked yet or not.
        _ => [.. Tests.Where(t => t == GymTest.CableCheck || Picked.Contains(t))]
    };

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

    /// <summary>What is asked about begins with the trip to where a run starts.</summary>
    public bool HomeFirst => _asked is { ToOriginFirst: true };

    /// <summary>The loops of what is asked about.</summary>
    public int AskedLoops => _asked?.Loops ?? 1;

    /// <summary>Reads the run again. Called as the page draws itself.</summary>
    public void Refresh()
    {
        State = panel.ReadGym();
        if (Running || Preview is { Over: true }) EndPreview();
        if (Running)
        {
            (_seen, LostRead, _turned) = (true, false, true);
            lock (_gate) _mine |= Mine;
            return;
        }
        lock (_gate)
        {
            if (!_mine) return;
            _mine = false;
        }
        Ready = false;
        Picked.Remove(GymTest.CableCheck);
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
        if (StiffMissing)
        {
            Refusals = [new GymReason("GymStiffMissing")];
            return;
        }
        var request = Wish(GymAim.Workout);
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
        // Each time: a run may have ended since.
        Spots = panel.ReadGymSpots();
        // The range may have changed, or the place was marked again or taken away.
        if (StiffSpot is { } spot) _stiff = spot.Section ?? _stiff;
        else if (StiffPlace != OwnPlace) StiffPlace = "";
        var plans = panel.PreviewGym(new GymRequest(Page, [.. Tests.Select(t => Choice(t))], 1, Ready, false));
        Cannot = plans.Where(p => p.CannotRun is not null).ToDictionary(p => p.Choice.Test, p => p.CannotRun!);
    }

    /// <summary>Start was pressed: asks what has to be asked first.</summary>
    public void Press(GymAim aim) => Try("Gym", () =>
    {
        EndPreview();
        (Refusals, _aim) = ([], aim);
        State = panel.ReadGym();
        if (!CanStart) return;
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
        if (Refusals.Count == 0)
        {
            keeper.Started(panel);
            return;
        }
        lock (_gate) _mine = false;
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

    /// <summary>What the last press of Mark position marked; none if nothing had moved. Null before it in this run.</summary>
    public IReadOnlyList<GymMark>? Marked { get; private set; }

    /// <summary>The last minutes of the run that is on, or of the last one.</summary>
    public IReadOnlyList<GymSample> Trace { get; private set; } = [];

    /// <summary>The runs kept, newest first.</summary>
    public IReadOnlyList<GymPastRun> Runs { get; private set; } = [];

    /// <summary>When the run started whose results the user wants to see; null for the newest.</summary>
    public DateTime? Picking { get; set; }

    /// <summary>The run whose results are shown, or null if there is none.</summary>
    public GymPastRun? Shown => Runs.FirstOrDefault(r => r.StartedUtc == Picking) ?? Runs.FirstOrDefault();

    /// <summary>Reads the chart and the results again. It may take a moment the first time.</summary>
    public void ReadGears()
    {
        Trace = panel.ReadGymTrace();
        Runs = panel.ReadGymRuns();
    }

    /// <summary>The results of a run were saved as a file by the browser.</summary>
    public void Saved(GymPastRun run) => panel.NoteView("SaveGymResults",
        run.StartedUtc.ToString("u", System.Globalization.CultureInfo.InvariantCulture));

    /// <summary>The tab is left. A run goes on.</summary>
    public void Gone()
    {
        lock (_gate) _gone = true;
        EndPreview();
    }

    /// <summary>The user has read what went wrong.</summary>
    public void ErrorRead() => Error = null;

    private GymChoice Choice(GymTest test) => new(test,
        Fast && Workout == GymWorkout.Own && Sweeps(test) ? GymWay.Fast : GymWay.Gentle, Values: OwnValues(test));

    // Those that go at a speed of their own are not hurried.
    private static bool Sweeps(GymTest test) =>
        test is > GymTest.HomeMark and <= GymTest.FillGaps or GymTest.OneSection or GymTest.WormTurns;

    private GymValues? OwnValues(GymTest test) => Workout switch
    {
        GymWorkout.Own => _values.GetValueOrDefault(test),
        GymWorkout.Stiff when test is GymTest.SlowCrawl or GymTest.OneSection =>
            GymValues.For(test) with { Axis = _stiff.Axis, From = _stiff.From, To = _stiff.To },
        _ => null
    };

    private void Prepare()
    {
        Dialog = GymDialog.None;
        var request = Wish(_aim);
        Refusals = panel.WhyNotGym(request);
        if (Refusals.Count > 0) return;
        Plans = panel.PreviewGym(request);
        // The user can put a value right, and would not want the run without it.
        if (Plans.Where(p => ValuesAmiss(p.CannotRun)).ToList() is { Count: > 0 } amiss)
        {
            Refusals = Hindrances(amiss);
            return;
        }
        // With nothing that can run there is nothing to agree to.
        if (Plans.Count > 0 && Plans.All(p => p.CannotRun is not null))
        {
            Refusals = Hindrances(Plans);
            return;
        }
        (_asked, Dialog) = (request, GymDialog.Start);
    }

    // Afresh: from the beginning at every start, and not only where it has not been.
    private GymRequest Wish(GymAim aim) =>
        new(Page, [.. Chosen.Select(Choice)], Math.Clamp(Loops, 1, MostLoops), Ready, false,
            ToOriginFirst: aim == GymAim.Origin, Within: Workout == GymWorkout.Gentle ? GymRange.Gentle : null, Afresh: true);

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
