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
using GS.Mounts.Abstractions.Link;

namespace GS.Mounts.Infrastructure.Link;

/// <summary>
/// How long the mount has lately taken to begin answering each read. Used by the link thread alone.
/// </summary>
internal sealed class LatencyBook
{
    private const int Kept = 200;
    private const int Enough = 20;
    // Enough of a command to tell it from another: its letter, axis and what is asked for.
    private const int NameLength = 7;

    private readonly Dictionary<string, Queue<double>> _reads = new(StringComparer.Ordinal);

    internal static bool IsRead(MountRequest request) => request.Kind is RequestKind.Query or RequestKind.Poll;

    internal void Add(MountRequest request, TimeSpan latency)
    {
        var name = Name(request);
        if (!_reads.TryGetValue(name, out var samples)) _reads[name] = samples = new Queue<double>(Kept);
        samples.Enqueue(latency.TotalMilliseconds);
        if (samples.Count > Kept) samples.Dequeue();
    }

    /// <summary>How long to wait for the reply to begin.</summary>
    internal TimeSpan Wait(MountRequest request, TimeSpan floor)
    {
        if (!_reads.TryGetValue(Name(request), out var samples) || samples.Count < Enough) return request.FirstByteTimeout;
        var wait = TimeSpan.FromMilliseconds(2 * Percentile(Sorted(samples), 99));
        if (wait < floor) wait = floor;
        return wait < request.FirstByteTimeout ? wait : request.FirstByteTimeout;
    }

    /// <summary>Forgets what was learnt, when a reply has shown the mount to be slower than thought.</summary>
    internal void Clear() => _reads.Clear();

    /// <summary>The figures of every read, or null before there are any.</summary>
    internal string? Summary()
    {
        if (_reads.Count == 0) return null;
        var text = new StringBuilder();
        foreach (var (name, samples) in _reads.OrderBy(r => r.Key, StringComparer.Ordinal))
        {
            var sorted = Sorted(samples);
            text.Append(CultureInfo.InvariantCulture,
                $"{name}|n={sorted.Length}|p50={Percentile(sorted, 50):F1}|p95={Percentile(sorted, 95):F1}|p99={Percentile(sorted, 99):F1} ms; ");
        }
        return text.ToString().TrimEnd(' ', ';');
    }

    private static string Name(MountRequest request)
    {
        var text = Encoding.ASCII.GetString(request.Payload).TrimEnd('\r', '\n');
        return text.Length <= NameLength ? text : text[..NameLength];
    }

    private static double[] Sorted(Queue<double> samples)
    {
        var sorted = samples.ToArray();
        Array.Sort(sorted);
        return sorted;
    }

    private static double Percentile(double[] sorted, int percent) =>
        sorted[Math.Max(0, (int)Math.Ceiling(percent / 100.0 * sorted.Length) - 1)];
}
