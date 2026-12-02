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
using GS.Mounts.Core.Domain;

namespace GS.Mounts.Drivers.SkyWatcher;

/// <summary>
/// The wire format of Sky-Watcher's motor controllers: a command is <c>:</c>, the command letter, the axis digit, hex data
/// and a carriage return; a reply is <c>=</c> and hex data, or <c>!</c> and an error digit, then a carriage return.
/// Numbers are hex bytes, the least significant first, so 31 is <c>1F0000</c>.
/// </summary>
public static class SkyWatcherProtocol
{
    /// <summary>The byte that ends a command and a reply.</summary>
    public const byte End = (byte)'\r';

    /// <summary>What a valid reply looks like: <c>=</c> or <c>!</c>, data, carriage return.</summary>
    public static ResponseSpec Reply { get; } = new("=!"u8.ToArray(), End, ErrorPrefix: (byte)'!');

    private const string HexDigits = "0123456789ABCDEF";

    // Commands that read a 24-bit value: version, counts per revolution, timer frequency, high-speed ratio,
    // step period, goto target, position, worm steps, sidereal period and the others the controllers answer in six digits.
    private const string SixDigitReads = "abcdeghijsD";

    /// <summary>
    /// What a valid reply to a command looks like. A reply does not repeat its command, so the length and characters
    /// are the only way to tell a stray, cut or garbled reply from the answer: a reply that does not fit is refused
    /// and the link recovers the line instead of passing it on as the answer.
    /// </summary>
    public static ResponseSpec ReplyFor(char command) => command switch
    {
        _ when SixDigitReads.Contains(command, StringComparison.Ordinal) => new(Reply.StartBytes, End, 6, HexDigits, Reply.ErrorPrefix),
        'f' => new(Reply.StartBytes, End, 3, HexDigits, Reply.ErrorPrefix),
        // The advanced set's reads and writes (:W, :X, :q) answer in varying lengths, but only in hex.
        'W' or 'X' or 'q' => new(Reply.StartBytes, End, null, HexDigits, Reply.ErrorPrefix),
        // Everything else is a command that sets something and is answered with a bare "=".
        _ => new(Reply.StartBytes, End, 0, HexDigits, Reply.ErrorPrefix)
    };

    /// <summary>The bytes of a command, such as <c>:e1</c> or <c>:G110</c>.</summary>
    /// <param name="axis">The axis it is for.</param>
    /// <param name="command">The command letter.</param>
    /// <param name="data">Hex data, or null for none.</param>
    public static byte[] Command(Axis axis, char command, string? data = null)
    {
        if (!char.IsAsciiLetter(command)) throw new ArgumentOutOfRangeException(nameof(command), command, "A command is a letter");
        if (data is not null && !data.All(char.IsAsciiHexDigitUpper))
            throw new ArgumentException("Command data is upper-case hex", nameof(data));
        return Encoding.ASCII.GetBytes(string.Create(CultureInfo.InvariantCulture, $":{command}{AxisDigit(axis)}{data}\r"));
    }

    /// <summary>The digit that names an axis on the wire.</summary>
    public static char AxisDigit(Axis axis) => axis == Axis.Axis1 ? '1' : '2';

    /// <summary>A number as three hex bytes, the least significant first: 31 is <c>1F0000</c>. Larger numbers are cut to 24 bits.</summary>
    public static string Hex24(long number)
    {
        var chars = new char[6];
        for (var i = 0; i < chars.Length; i += 2)
        {
            ((int)(number & 0xFF)).TryFormat(chars.AsSpan(i, 2), out _, "X2", CultureInfo.InvariantCulture);
            number >>= 8;
        }
        return new string(chars);
    }

    /// <summary>The number in a reply's data (without its <c>=</c>): the bytes are the least significant first.</summary>
    /// <exception cref="FormatException">The data is not whole hex bytes.</exception>
    public static long ParseHex24(ReadOnlySpan<char> data)
    {
        if (data.Length == 0 || data.Length % 2 != 0) throw new FormatException($"Not whole hex bytes: '{data}'");
        long value = 0;
        for (var i = 0; i < data.Length; i += 2)
            value |= (long)int.Parse(data.Slice(i, 2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture) << (4 * i);
        return value;
    }

    /// <summary>The number in the advanced command set's reply: eight hex digits as written, most significant first.</summary>
    /// <exception cref="FormatException">The data is not hex.</exception>
    public static long ParseHex32(ReadOnlySpan<char> data) =>
        data.Length is > 0 and <= 8
            ? long.Parse(data, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture)
            : throw new FormatException($"Not a 32-bit hex number: '{data}'");

    /// <summary>What an error reply (<c>!</c> and a digit) means.</summary>
    public static string ErrorMeaning(string reply) => reply switch
    {
        "!" => "Invalid reason code",
        "!0" => "Unknown command: it does not apply to the model",
        "!1" => "Invalid parameter count",
        "!2" => "Motor not stopped: the command cannot run while the motor runs",
        "!3" => "Non-hex parameter",
        "!4" => "Motor not energised",
        "!5" => "Driver asleep",
        "!6" => "Mount is not tracking",
        "!7" => "Unknown",
        "!8" => "Invalid pPEC model",
        "!9" => "Invalid command",
        "!A" => "Extra following data overtime",
        _ => "Error code not known"
    };
}
