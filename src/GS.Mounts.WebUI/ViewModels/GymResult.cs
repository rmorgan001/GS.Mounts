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
using System.Text;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Gym;

namespace GS.Mounts.WebUI.ViewModels;

/// <summary>A figure of a test over the loops of a run.</summary>
/// <param name="Name">The figure.</param>
/// <param name="Least">The least.</param>
/// <param name="Average">The average.</param>
/// <param name="Most">The most.</param>
/// <param name="Loops">How many loops have it.</param>
/// <param name="Grows">It is plainly more in the later loops than in the earlier ones.</param>
public sealed record GymSpread(string Name, double Least, double Average, double Most, int Loops, bool Grows);

/// <summary>What came of a test over the loops of a run.</summary>
/// <param name="Choice">The test.</param>
/// <param name="Outcomes">How it came out and how often, in the order they first came.</param>
/// <param name="Reasons">What there was to say, each once.</param>
/// <param name="Last">The figures of the last loop that was done and has any, or else of one that was stopped.</param>
/// <param name="Spreads">The figures that can be compared from loop to loop. One that was stopped is not compared.</param>
/// <param name="Halted">The move in which it was stopped, and how many it has, or null.</param>
public sealed record GymResult(GymChoice Choice, IReadOnlyList<(GymOutcome Outcome, int Times)> Outcomes,
    IReadOnlyList<GymReason> Reasons, IReadOnlyDictionary<string, double> Last, IReadOnlyList<GymSpread> Spreads,
    (int Move, int Moves)? Halted)
{
    /// <summary>How long a test took.</summary>
    public const string Seconds = GymFigure.Seconds;

    // What changes from loop to loop, with how much more is worth a word. The degrees used are of all runs together.
    private static readonly (string Name, double Worth)[] Compared =
        [(Seconds, 0.5), ("Axis1EncoderOff", 0.05), ("Axis2EncoderOff", 0.05)];

    private static readonly string[] Names = [Seconds, "Axis1Used", "Axis1InReach", "Axis2Used", "Axis2InReach",
        "Axis1EncoderOff", "Axis2EncoderOff", "Axis1Turned", "Axis2Turned", "Axis1Fastest", "Axis2Fastest"];

    /// <summary>The results of a run, test by test.</summary>
    public static IReadOnlyList<GymResult> Of(IReadOnlyList<GymTestRecord> tests) =>
    [
        .. tests.GroupBy(t => t.Choice).Select(test => new GymResult(test.Key,
            [.. test.GroupBy(t => t.Outcome).Select(o => (o.Key, o.Count()))],
            [.. test.Where(t => t.Why is not null).Select(t => t.Why!).DistinctBy(w => (w.Key, string.Join('|', w.Figures)))],
            (test.LastOrDefault(t => t.Figures.Count > 0 && t.Outcome != GymOutcome.Stopped)
                ?? test.LastOrDefault(t => t.Figures.Count > 0))?.Figures ?? new Dictionary<string, double>(),
            [.. Compared.Select(c => Spread(c.Name, c.Worth, test.Where(t => t.Outcome != GymOutcome.Stopped))).OfType<GymSpread>()],
            test.Where(t => t.Figures.ContainsKey(GymFigure.Move) && t.Figures.ContainsKey(GymFigure.Moves))
                .Select(t => ((int, int)?)((int)t.Figures[GymFigure.Move], (int)t.Figures[GymFigure.Moves])).LastOrDefault()))
    ];

    private static GymSpread? Spread(string name, double worth, IEnumerable<GymTestRecord> loops)
    {
        // How far off an encoder is counts, and not to which side.
        var values = loops.Where(l => l.Figures.ContainsKey(name)).Select(l => Math.Abs(l.Figures[name])).ToList();
        return values.Count == 0 ? null
            : new(name, values.Min(), values.Average(), values.Max(), values.Count, Grows(values, worth));
    }

    // Every loop of the later half is above every one of the earlier half, and by more than chance makes of it.
    private static bool Grows(List<double> values, double worth)
    {
        if (values.Count < 3) return false;
        var half = values.Count / 2;
        return values.TakeLast(half).Min() - values.Take(half).Max() >= worth;
    }

    /// <summary>A run as a table for a spreadsheet, a line for each test. The same in every language.</summary>
    public static string Csv(GymPastRun run)
    {
        static string Time(DateTime t) => t.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);
        static string Field(string text) => $"\"{text.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";
        var csv = new StringBuilder("StartedUtc,EndedUtc,End,Loop,Test,Speed,Outcome,Why,WhyFigures,").AppendJoin(',', Names).Append(",Other\r\n");
        foreach (var test in run.Tests)
        {
            csv.AppendJoin(',', [Time(run.StartedUtc), Time(run.EndedUtc), run.End.ToString(),
                    test.Loop.ToString(CultureInfo.InvariantCulture), test.Choice.Test.ToString(), test.Choice.Way.ToString(),
                    test.Outcome.ToString(), test.Why?.Key ?? "",
                    test.Why is { Figures.Length: > 0 } why
                        ? Field(string.Join("; ", why.Figures.Select(f => Convert.ToString(f, CultureInfo.InvariantCulture)))) : "",
                    .. Names.Select(n => test.Figures.TryGetValue(n, out var v) ? v.ToString(CultureInfo.InvariantCulture) : ""),
                    // What only some tests have.
                    test.Figures.Where(f => !Names.Contains(f.Key)).Select(f => string.Create(CultureInfo.InvariantCulture, $"{f.Key} {f.Value}"))
                        .ToList() is { Count: > 0 } other ? Field(string.Join("; ", other)) : ""])
                .Append("\r\n");
        }
        return csv.ToString();
    }
}
