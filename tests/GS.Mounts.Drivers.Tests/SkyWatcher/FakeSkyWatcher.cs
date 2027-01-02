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
using System.Collections.Concurrent;
using System.Text;
using GS.Mounts.Abstractions.Link;
using GS.Mounts.Drivers.SkyWatcher;

namespace GS.Mounts.Drivers.Tests.SkyWatcher;

/// <summary>
/// A Sky-Watcher motor controller at the wire: it reads <c>:Cbdata\r</c> and answers as the command list says. Motion is
/// not timed; a test calls <see cref="Finish"/> to bring a goto to its target.
/// </summary>
public sealed class FakeSkyWatcher : ITransport
{
    public sealed class AxisState
    {
        public long Position = 0x800000;
        public int Mode;            // :G first digit
        public int Direction;       // :G second digit
        public long Speed;          // :I
        public long Increment;      // :H
        public long Break;          // :M
        public bool Running;
        public int RampAsks;        // :f replies that still say moving after :K
        public int Ramping;         // of those, how many are left
        public bool Initialised;
        public long StepsPerTurn = 9_024_000;
        public long Frequency = 64_935;
        public long HighSpeedRatio = 16;
        public int Model = 0x23;
        public int VersionMajor = 3, VersionMinor = 0x27;
        public string Capabilities = "0E6000";
        public bool Unsupported;    // answers !0 to :q
        public long Voltage;         // hundredths of a volt, :q 030000
        public bool LowVoltage;      // the status flag
        public int Resolution = 4;  // advanced counts to an old step
        public int HomeCounter = int.MinValue; // X000B
        public long? AdvancedTarget; // counts, X04
        public long AdvancedRate;    // X02
    }

    private readonly ConcurrentQueue<byte> _out = new();
    private readonly object _gate = new();
    private long _micro;
    private readonly AxisState[] _axes = [new(), new()];

    /// <summary>It does not know the command for full current at low speed, as an EQ6, whatever its capabilities say.</summary>
    public bool FullCurrentUnknown { get; set; }

    /// <summary>Microseconds the controller's clock gains with each X0F ask; 0 is a reply that repeats.</summary>
    public long ClockStep { get; set; } = 1000;

    /// <summary>
    /// The clock keeps real time: each ask gains the time since the last ask, or <see cref="ClockStep"/> if more.
    /// Off, each ask gains exactly <see cref="ClockStep"/>.
    /// </summary>
    public bool ClockRealTime { get; set; } = true;

    /// <summary>What the clock gained at the last X0F ask.</summary>
    public long LastClockStep { get; private set; }

    private long _askedAt = System.Diagnostics.Stopwatch.GetTimestamp();

    /// <summary>Sets the controller's clock, as a restart would.</summary>
    public long Clock { set => _micro = value; }

    /// <summary>Every command received, as text such as <c>:G110</c>.</summary>
    public List<string> Received { get; } = [];

    /// <summary>The ports the snap commands last set, by axis.</summary>
    public bool[] Snap { get; } = new bool[2];

    /// <summary>Replies to give instead of the controller's own, by command prefix such as <c>:f1</c>; used once.</summary>
    public Dictionary<string, string> Override { get; } = [];

    /// <summary>Commands the controller acts on but whose reply is lost, by prefix; used once.</summary>
    public HashSet<string> LostReply { get; } = [];

    /// <summary>Replies given once to the second command with a prefix such as <c>:X10003</c>.</summary>
    public Dictionary<string, string> OverrideAfter { get; } = [];

    /// <summary>Commands, by prefix, answered <c>!0</c> every time.</summary>
    public HashSet<string> Refused { get; } = [];

    /// <summary>Commands, by prefix, that never reach the controller.</summary>
    public HashSet<string> Dropped { get; } = [];

    /// <summary>Commands, by prefix, never answered.</summary>
    public HashSet<string> Silent { get; } = [];

    public AxisState Axis1 => _axes[0];
    public AxisState Axis2 => _axes[1];

    public bool IsOpen { get; private set; }
    public string Description => "Fake Sky-Watcher";
    public string? ExclusiveKey => null;
    public int BytesToRead => _out.Count;
    public void Open() => IsOpen = true;
    public void Close() => IsOpen = false;
    public void Dispose() => Close();
    public void DiscardInput() => _out.Clear();

    /// <summary>Brings every goto to its target and stops its axis, as the mount does.</summary>
    public void Finish()
    {
        lock (_gate)
        {
            foreach (var axis in _axes.Where(a => a is { Running: true, Mode: 0 or 2 }))
            {
                if (axis.AdvancedTarget is { } counts) axis.Position = 0x800000 + counts / axis.Resolution;
                else axis.Position += axis.Direction % 2 == 0 ? axis.Increment : -axis.Increment;
                axis.AdvancedTarget = null;
                axis.Running = false;
            }
        }
    }

    /// <summary>Brings every axis that is slowing after a stop to rest, however many asks its ramp had left.</summary>
    public void EndRamps()
    {
        lock (_gate)
        {
            foreach (var axis in _axes.Where(a => a.Ramping > 0))
            {
                axis.Ramping = 0;
                axis.Running = false;
            }
        }
    }

    public string[] Commands(string prefix)
    {
        lock (_gate) return [.. Received.Where(c => c.StartsWith(prefix, StringComparison.Ordinal))];
    }

    public void Write(ReadOnlySpan<byte> data)
    {
        var text = Encoding.ASCII.GetString(data).TrimEnd('\r');
        lock (_gate)
        {
            Received.Add(text);
            if (Dropped.Any(p => text.StartsWith(p, StringComparison.Ordinal))) return;
            var reply = Override.Remove(text[..Math.Min(3, text.Length)], out var forced) ? forced : Answer(text);
            if (LostReply.FirstOrDefault(p => text.StartsWith(p, StringComparison.Ordinal)) is { } lost && LostReply.Remove(lost))
                return;
            if (Silent.Any(p => text.StartsWith(p, StringComparison.Ordinal))) return;
            if (Refused.Any(p => text.StartsWith(p, StringComparison.Ordinal))) reply = "!0";
            foreach (var (prefix, later) in OverrideAfter.ToArray())
                if (text.StartsWith(prefix, StringComparison.Ordinal) && Commands(prefix).Length == 2)
                {
                    reply = later;
                    OverrideAfter.Remove(prefix);
                }
            foreach (var b in Encoding.ASCII.GetBytes(reply + "\r")) _out.Enqueue(b);
        }
    }

    public int Read(Span<byte> buffer, TimeSpan timeout)
    {
        var end = DateTime.UtcNow + timeout;
        while (_out.IsEmpty && DateTime.UtcNow < end) Thread.Sleep(1);
        var count = 0;
        while (count < buffer.Length && _out.TryDequeue(out var b)) buffer[count++] = b;
        return count;
    }

    private static string Word(long value) => ((int)value).ToString("X8");

    private string Advanced(AxisState axis, int index, string data)
    {
        long Counts() => (axis.Position - 0x800000) * axis.Resolution;
        switch (data[..2])
        {
            case "00":
                switch (data)
                {
                    case "0001": return "=" + Word((axis.Running ? 1 : 0) | (axis.Initialised ? 0x40 : 0) | (axis.LowVoltage ? 0x400 : 0));
                    case "0002": return "=" + Word(axis.StepsPerTurn * axis.Resolution);
                    case "0003": return "=" + Word(Counts());
                    case "000B": return "=" + Word(axis.HomeCounter);
                    case "000E": return "=" + Word(axis.StepsPerTurn / 360 * axis.Resolution);
                    default: return "!0";
                }
            case "0F":
                // Both axes' counts and the clock, a thousand microseconds more with each ask.
                var now = System.Diagnostics.Stopwatch.GetTimestamp();
                var real = (long)((now - _askedAt) * 1e6 / System.Diagnostics.Stopwatch.Frequency);
                // A reply that repeats is an old one: the clock has not lost the time, and the next ask gains all of it.
                if (ClockStep != 0) _askedAt = now;
                LastClockStep = ClockStep == 0 ? 0 : ClockRealTime ? Math.Max(ClockStep, real) : ClockStep;
                _micro += LastClockStep;
                return "=" + Word((_axes[0].Position - 0x800000) * _axes[0].Resolution)
                    + Word((_axes[1].Position - 0x800000) * _axes[1].Resolution) + _micro.ToString("X16");
            case "01": axis.Position = 0x800000 + (int)Convert.ToUInt32(data[2..], 16) / axis.Resolution; return "=";
            case "02":
                axis.AdvancedRate = (long)Convert.ToUInt64(data[2..], 16);
                axis.Mode = 1; axis.Direction = axis.AdvancedRate < 0 ? 1 : 0; axis.Running = true; axis.AdvancedTarget = null;
                return "=";
            case "04":
                axis.AdvancedTarget = (int)Convert.ToUInt32(data[2..10], 16);
                axis.Mode = 2; axis.Running = true;
                return "=";
            case "05":
                switch (data)
                {
                    case "0505": axis.Initialised = true; return "=";
                    case "0500": Snap[index] = true; return "=";
                    case "0501": Snap[index] = false; return "=";
                    default: return "!0";
                }
            default: return "!0";
        }
    }

    private string Answer(string text)
    {
        if (text.Length < 3 || text[0] != ':') return "!1";
        var command = text[1];
        var axis = _axes[text[2] == '1' ? 0 : 1];
        var data = text[3..];
        string Hex(long value) => "=" + SkyWatcherProtocol.Hex24(value);
        long Parse() => SkyWatcherProtocol.ParseHex24(data);

        switch (command)
        {
            case 'X': return Advanced(axis, text[2] == '1' ? 0 : 1, data);
            case 'a': return Hex(axis.StepsPerTurn);
            case 'b': return Hex(axis.Frequency);
            case 'e': return "=" + SkyWatcherProtocol.Hex24((long)axis.Model << 16 | (long)axis.VersionMinor << 8 | (long)axis.VersionMajor);
            case 'f':
                var a = (axis.Mode is 1 or 3 ? 1 : 0) | (axis.Direction % 2 == 1 ? 2 : 0) | (axis.Mode is 0 or 3 ? 4 : 0);
                var status = $"={a:X}{(axis.Running ? 1 : 0):X}{(axis.Initialised ? 1 : 0) | (axis.LowVoltage ? 4 : 0):X}";
                if (axis.Ramping > 0 && --axis.Ramping == 0) axis.Running = false;
                return status;
            case 'g': return "=" + axis.HighSpeedRatio.ToString("X2");
            case 'j': return Hex(axis.Position);
            case 's': return Hex(axis.StepsPerTurn / 360);
            case 'q':
                if (axis.Unsupported) return "!0";
                if (data == "030000") return Hex(axis.Voltage);
                return data == "010000" ? "=" + axis.Capabilities : "=000000";
            case 'D': return Hex(1000);
            case 'd': return Hex(12345);
            case 'E': axis.Position = Parse(); return "=";
            case 'F': axis.Initialised = true; return "=";
            case 'G': axis.Mode = data[0] - '0'; axis.Direction = data[1] - '0'; return axis.Running ? "!2" : "=";
            case 'H': axis.Increment = Parse(); return "=";
            case 'I': axis.Speed = Parse(); return "=";
            case 'J': axis.Running = true; axis.Ramping = 0; return "=";
            case 'K':
                if (axis.Running && axis.RampAsks > 0) { if (axis.Ramping == 0) axis.Ramping = axis.RampAsks; }
                else axis.Running = false;
                return "=";
            case 'L': axis.Running = false; axis.Ramping = 0; return "=";
            case 'M': axis.Break = Parse(); return "=";
            case 'W' when FullCurrentUnknown && data.StartsWith("06", StringComparison.Ordinal): return "!0";
            case 'O': case 'P': case 'V': case 'W': return "=";
            default: return "!0";
        }
    }
}
