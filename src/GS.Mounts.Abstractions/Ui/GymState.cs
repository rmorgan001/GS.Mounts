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
using GS.Mounts.Core.Gym;

namespace GS.Mounts.Abstractions.Ui;

/// <summary>How a run of Gym ended.</summary>
public enum GymEnd
{
    /// <summary>It has not.</summary>
    None,
    /// <summary>By itself, with everything done.</summary>
    Finished,
    /// <summary>Somebody or something stopped the mount.</summary>
    Stopped,
    /// <summary>The computer went to sleep.</summary>
    Slept,
    /// <summary>The mount was more than a degree off the path that was checked.</summary>
    LeftPath,
    /// <summary>The mount was past a limit.</summary>
    PastLimit,
    /// <summary>An axis told to move did not.</summary>
    NotMoving,
    /// <summary>The position was no longer up to date.</summary>
    Stale,
    /// <summary>The mount reported a fault.</summary>
    Fault,
    /// <summary>The mount could not be reached.</summary>
    LinkLost,
    /// <summary>Another program connected.</summary>
    OtherClient,
    /// <summary>The page was not heard from.</summary>
    PageLost,
    /// <summary>The page was closed or left for another tab.</summary>
    PageLeft,
    /// <summary>A move took far longer than it should.</summary>
    TooLong,
    /// <summary>A setting that matters to safety was changed.</summary>
    SettingChanged,
    /// <summary>Nobody answered whether they were still watching.</summary>
    NotWatching,
    /// <summary>The user said that the cables or the telescope were not clear.</summary>
    NotClear,
    /// <summary>The Gym tab was turned off.</summary>
    TabOff,
    /// <summary>The server was closing.</summary>
    Closing
}

/// <summary>What the user ticks before each run.</summary>
/// <param name="CablesFree">Cables are free through the whole movement.</param>
/// <param name="ClearsPier">The telescope clears the pier and the tripod.</param>
/// <param name="TightAndBalanced">The clutches are tight and the mount is balanced.</param>
/// <param name="PowerInReach">The power switch is in reach.</param>
/// <param name="LikeTheModel">The mount looks the same as the model.</param>
public sealed record GymTicks(
    bool CablesFree, bool ClearsPier, bool TightAndBalanced, bool PowerInReach, bool LikeTheModel)
{
    /// <summary>All five are made.</summary>
    public bool All => CablesFree && ClearsPier && TightAndBalanced && PowerInReach && LikeTheModel;
}

/// <summary>How a test of Gym came out.</summary>
public enum GymOutcome
{
    /// <summary>It was done, and has nothing to pass or fail.</summary>
    Completed,
    /// <summary>Its figure is within the pass mark.</summary>
    Pass,
    /// <summary>Its figure is within twice the pass mark.</summary>
    Warn,
    /// <summary>Its figure is further out.</summary>
    Fail,
    /// <summary>It was not done, or not all of it: a move was refused.</summary>
    Skipped,
    /// <summary>It was ended before it was done.</summary>
    Stopped,
    /// <summary>The user looked and said that it was right.</summary>
    Confirmed
}

/// <summary>What came of one test.</summary>
/// <param name="Choice">The test.</param>
/// <param name="Loop">The loop of the run, from 1.</param>
/// <param name="Outcome">How it came out.</param>
/// <param name="Why">What there is to say of it, or null.</param>
/// <param name="Figures">What was measured, each by a name of its own.</param>
public sealed record GymTestRecord(
    GymChoice Choice, int Loop, GymOutcome Outcome, GymReason? Why, IReadOnlyDictionary<string, double> Figures);

/// <summary>What a run is doing.</summary>
public enum GymPhase
{
    /// <summary>There is none.</summary>
    Idle,
    /// <summary>The mount moves, or is about to.</summary>
    Moving,
    /// <summary>A question waits for its answer, and the mount stands still.</summary>
    Asking,
    /// <summary>The rest between two loops.</summary>
    Resting,
    /// <summary>It waits for the page to be seen again, or for the user to go on.</summary>
    Paused,
    /// <summary>It is ending.</summary>
    Ending
}

/// <summary>A question to the user.</summary>
public enum GymQuestion
{
    /// <summary>None.</summary>
    None,
    /// <summary>Whether the cables and the telescope are still clear.</summary>
    StillClear,
    /// <summary>Whether the tape marks at home line up.</summary>
    HomeMark,
    /// <summary>Whether anyone is still watching.</summary>
    StillWatching,
    /// <summary>Whether to go on, after what <see cref="GymState.Why"/> says.</summary>
    GoOn
}

/// <summary>What a page asks for when it starts a run.</summary>
/// <param name="Page">The page: the run ends with it.</param>
/// <param name="Tests">The tests, in order.</param>
/// <param name="Loops">How many times they are all done.</param>
/// <param name="Ticks">What the user ticked.</param>
/// <param name="Agreed">The user agreed to the risks, for this start.</param>
/// <param name="Wider">The range that the cable check is to clear; null for the one that is saved.</param>
/// <param name="OnlyToOrigin">Only the trip to where a run starts, in short hops. No test is done.</param>
/// <param name="Within">The run keeps to this as well, for a workout that is smaller than the saved range. Not saved.</param>
/// <param name="Afresh">The cable check forgets what it cleared before: something on the mount has changed.</param>
public sealed record GymRequest(Guid Page, IReadOnlyList<GymChoice> Tests, int Loops, GymTicks Ticks, bool Agreed,
    GymRange? Wider = null, bool OnlyToOrigin = false, GymRange? Within = null, bool Afresh = false);

/// <summary>A run as a page shows it. After one has ended it says how.</summary>
public sealed record GymState
{
    /// <summary>What it is doing.</summary>
    public GymPhase Phase { get; init; }

    /// <summary>How the last run ended.</summary>
    public GymEnd End { get; init; }

    /// <summary>What there is to say of the end, or of why it waits.</summary>
    public GymReason? Why { get; init; }

    /// <summary>The question that waits.</summary>
    public GymQuestion Question { get; init; }

    /// <summary>The test being done.</summary>
    public GymChoice? Test { get; init; }

    /// <summary>Its place in the list, from 1.</summary>
    public int TestNumber { get; init; }

    /// <summary>The tests in the list.</summary>
    public int Tests { get; init; }

    /// <summary>The loop, from 1.</summary>
    public int Loop { get; init; }

    /// <summary>The loops asked for.</summary>
    public int Loops { get; init; }

    /// <summary>The move of the test being made, from 1.</summary>
    public int Move { get; init; }

    /// <summary>The moves it has.</summary>
    public int Moves { get; init; }

    /// <summary>About how long the rest of the test takes, without the questions.</summary>
    public TimeSpan Left { get; init; }

    /// <summary>What came of each test so far.</summary>
    public IReadOnlyList<GymTestRecord> Results { get; init; } = [];

    /// <summary>When the cables were last checked; null if never, or not for the mount as it is.</summary>
    public DateTime? CablesCheckedUtc { get; init; }

    /// <summary>It is known, since the mount was connected, that nothing has changed since then.</summary>
    public bool CablesAnswered { get; init; }

    /// <summary>The range that is saved.</summary>
    public GymRange Range { get; init; } = GymRange.Start;

    /// <summary>
    /// The ways that the four figures of <see cref="Range"/> go, in their order. Empty while the mount's settings are
    /// not known.
    /// </summary>
    public IReadOnlyList<GymSide> Sides { get; init; } = [];

    /// <summary>What the user is told of before a start, and may go on all the same.</summary>
    public IReadOnlyList<GymReason> Warnings { get; init; } = [];

    /// <summary>The page that started the run.</summary>
    public Guid? Page { get; init; }
}
