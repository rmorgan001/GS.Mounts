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
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Infrastructure.Gps;
using Microsoft.Extensions.Time.Testing;
using Shouldly;

namespace GS.Mounts.Infrastructure.Tests;

/// <summary>Waiting for a position on a receiver's lines. The serial port itself is not tested.</summary>
public sealed class SerialGpsReaderTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 11, 28, 1, 5, 40, TimeSpan.Zero));
    private static readonly GpsRequest Request = new("COM3", 4800, 10, true, true);

    private static string Sentence(string body) =>
        $"${body}*{body.Aggregate(0, (sum, c) => sum ^ c).ToString("X2", CultureInfo.InvariantCulture)}";

    private static readonly string Good =
        Sentence("GPGGA,010537,2934.2442,N,09816.2099,W,1,05,2.1,227.0,M,-22.2,M,,");

    // Each line takes a second to arrive.
    private Func<string?> Lines(params string?[] lines)
    {
        var next = 0;
        return () =>
        {
            _time.Advance(TimeSpan.FromSeconds(1));
            return next < lines.Length ? lines[next++] : null;
        };
    }

    [Fact]
    public void The_first_usable_sentence_is_the_answer()
    {
        var fix = SerialGpsReader.Wait(
            Lines("rubbish", null, Sentence("GPGSV,1,1,00"), Good), Request, _time, CancellationToken.None);

        fix.LatitudeDeg.ShouldBe(29.57074, 1e-5);
        fix.PcUtc.ShouldBe(_time.GetUtcNow().UtcDateTime);
    }

    [Fact]
    public void It_gives_up_after_the_time_allowed()
    {
        var refused = Should.Throw<TimeoutException>(() =>
            SerialGpsReader.Wait(Lines(), Request, _time, CancellationToken.None));

        refused.Message.ShouldBe("No position was received within 10 seconds");
    }

    [Fact]
    public void It_stops_when_asked()
    {
        using var stop = new CancellationTokenSource();
        stop.Cancel();

        Should.Throw<OperationCanceledException>(() => SerialGpsReader.Wait(Lines(Good), Request, _time, stop.Token));
    }

    [Theory]
    [InlineData("", 4800, 10)]
    [InlineData("COM3", 0, 10)]
    [InlineData("COM3", 4800, 0)]
    [InlineData("COM3", 4800, 121)]
    public async Task A_request_that_cannot_be_made_is_refused(string port, int baud, int seconds)
    {
        var reader = new SerialGpsReader(_time);

        await Should.ThrowAsync<ArgumentException>(() =>
            reader.ReadAsync(new GpsRequest(port, baud, seconds, true, true), CancellationToken.None));
    }
}
