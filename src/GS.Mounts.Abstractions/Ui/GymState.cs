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
    /// <summary>The browser tab was closed, or lost its connection.</summary>
    PageLeft,
    /// <summary>A move took far longer than it should.</summary>
    TooLong,
    /// <summary>A setting that matters to safety was changed.</summary>
    SettingChanged,
    /// <summary>Nobody answered a question.</summary>
    NotWatching,
    /// <summary>The Gym tab was turned off.</summary>
    TabOff,
    /// <summary>The server was closing.</summary>
    Closing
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

/// <summary>The names of figures of a test that are of no axis.</summary>
public static class GymFigure
{
    /// <summary>How long it took.</summary>
    public const string Seconds = "Seconds";

    /// <summary>The move in which a test was stopped, from 1.</summary>
    public const string Move = "StoppedMove";

    /// <summary>How many moves a test that was stopped has.</summary>
    public const string Moves = "StoppedMoves";

    /// <summary>How many times a test did what it does.</summary>
    public const string Times = "Times";

    /// <summary>The lowest supply voltage that the mount reported.</summary>
    public const string Volts = "Volts";

    /// <summary>How far the counterweight bar went out.</summary>
    public const string Out = "BarOut";

    // ---- Of an axis, after its name ----

    /// <summary>The whole turns of the worm.</summary>
    public const string Turns = "WormTurns";

    /// <summary>The mean speed of a long run.</summary>
    public const string Mean = "Mean";

    /// <summary>How far the speed of a long run went from its mean, in hundredths.</summary>
    public const string Uneven = "Uneven";

    // ---- Of an axis at a speed: see At ----

    /// <summary>The speed measured.</summary>
    public const string Speed = "Speed";

    /// <summary>The speed could not be measured.</summary>
    public const string Missed = "Missed";

    /// <summary>There was no room for the speed.</summary>
    public const string NoRoom = "NoRoom";

    /// <summary>How far the axis went on after it was told to stop.</summary>
    public const string Stop = "Stop";

    /// <summary>How long that took, in seconds.</summary>
    public const string StopTime = "StopTime";

    /// <summary>How far it went on in the last run with the same settings.</summary>
    public const string StopBefore = "StopBefore";

    /// <summary>The name of a figure of an axis at a speed, as in Axis1Stop+3.</summary>
    /// <param name="axis">The axis.</param>
    /// <param name="what">Which figure.</param>
    /// <param name="rate">The speed it was told, in degrees a second; below 0 the other way.</param>
    public static string At(GS.Mounts.Core.Domain.Axis axis, string what, double rate) =>
        string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{axis}{what}{rate:+0.###;-0.###}");
}

/// <summary>What came of one test.</summary>
/// <param name="Choice">The test.</param>
/// <param name="Loop">The loop of the run, from 1.</param>
/// <param name="Outcome">How it came out.</param>
/// <param name="Why">What there is to say of it, or null.</param>
/// <param name="Figures">What was measured, each by a name of its own.</param>
public sealed record GymTestRecord(
    GymChoice Choice, int Loop, GymOutcome Outcome, GymReason? Why, IReadOnlyDictionary<string, double> Figures);

/// <summary>What one axis has done in the test that is being made.</summary>
/// <param name="Turned">The degrees it has turned, to and fro together.</param>
/// <param name="Fastest">The fastest it has turned, in degrees a second.</param>
/// <param name="Used">The degrees of its main gear in reach that have been used, in this run and before.</param>
/// <param name="InReach">The degrees that the limits and the range leave.</param>
public sealed record GymAxisLive(double Turned, double Fastest, int Used, int InReach)
{
    /// <summary>How much of the gear in reach has been used, in hundredths.</summary>
    public int Percent => GymState.PercentOf(Used, InReach);
}

/// <summary>What the test that is being made has come to so far.</summary>
/// <param name="Took">Since it began.</param>
/// <param name="Axis1">Axis 1.</param>
/// <param name="Axis2">Axis 2.</param>
public sealed record GymLive(TimeSpan Took, GymAxisLive Axis1, GymAxisLive Axis2);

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
    /// <summary>It waits for the user to go on.</summary>
    Paused,
    /// <summary>It is ending.</summary>
    Ending
}

/// <summary>A question to the user.</summary>
public enum GymQuestion
{
    /// <summary>None.</summary>
    None,
    /// <summary>Whether the tape marks at home line up.</summary>
    HomeMark,
    /// <summary>Whether to go on, after what <see cref="GymState.Why"/> says.</summary>
    GoOn
}

/// <summary>What a page asks for when it starts a run.</summary>
/// <param name="Page">The page: the run ends with it.</param>
/// <param name="Tests">The tests, in order.</param>
/// <param name="Loops">How many times they are all done.</param>
/// <param name="Ready">The user says, for this start, that the cables are free and the mount is ready.</param>
/// <param name="Agreed">The user agreed to the risks, for this start.</param>
/// <param name="OnlyToOrigin">Only the trip to where a run starts, in short hops. No test is done.</param>
/// <param name="Within">The run keeps to this as well, for a workout that is smaller than the saved range. Not saved.</param>
/// <param name="Afresh">The cable check forgets what it cleared before: something on the mount has changed.</param>
public sealed record GymRequest(Guid Page, IReadOnlyList<GymChoice> Tests, int Loops, bool Ready, bool Agreed,
    bool OnlyToOrigin = false, GymRange? Within = null, bool Afresh = false);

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

    /// <summary>The figures of the test being made. Null while there is none.</summary>
    public GymLive? Live { get; init; }

    /// <summary>A part of a whole in hundredths. It is 100 only when nothing is left.</summary>
    public static int PercentOf(double part, double whole) => whole <= 0 ? 0 : (int)Math.Floor(100 * part / whole);

    /// <summary>What came of each test so far.</summary>
    public IReadOnlyList<GymTestRecord> Results { get; init; } = [];

    /// <summary>When the cables were last checked; null if never, or not for the mount as it is.</summary>
    public DateTime? CablesCheckedUtc { get; init; }

    /// <summary>What has moved the mount's position since then, and with it the places that were checked.</summary>
    public GymMapDoubt CablesMoved { get; init; }

    /// <summary>The range that is saved.</summary>
    public GymRange Range { get; init; } = GymRange.Start;

    /// <summary>What the user is told of before a start, and may go on all the same.</summary>
    public IReadOnlyList<GymReason> Warnings { get; init; } = [];

    /// <summary>The page that started the run.</summary>
    public Guid? Page { get; init; }
}
