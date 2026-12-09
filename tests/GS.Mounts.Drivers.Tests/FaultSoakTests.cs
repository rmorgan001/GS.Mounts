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
using GS.Mounts.Core.Domain;
using GS.Mounts.Abstractions.Link;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Drivers.Simulator;
using GS.Mounts.Infrastructure.Link;
using GS.Mounts.Infrastructure.Timing;
using Shouldly;

namespace GS.Mounts.Drivers.Tests;

/// <summary>
/// Faults in one reply in twenty, on the real clock, for as long as GSM_FAULT_SECONDS says: CI runs ten minutes
/// (spec section 17), a developer's run a few seconds. No reply may reach a request that did not ask for it.
/// </summary>
[Collection(RealClockCollection.Name)]
public sealed class FaultSoakTests
{
    private sealed class NoLog : ILinkLog
    {
        public void Add(in LinkLogEntry entry) { }
    }

    private static TimeSpan Duration => TimeSpan.FromSeconds(double.TryParse(
        Environment.GetEnvironmentVariable("GSM_FAULT_SECONDS"), CultureInfo.InvariantCulture, out var seconds)
        ? seconds
        : 10);

    private static bool Is(string reply, double value) =>
        double.TryParse(reply, CultureInfo.InvariantCulture, out var read) && Math.Abs(read - value) < 1e-9;

    // Commands whose replies cannot be taken for one another's.
    private static readonly (string Command, Func<string, bool> Answers)[] Questions =
    [
        ("mountname", r => r == "SimScope"),
        ("mountversion", r => r == "0100"),
        ("spr|1", r => r == "12960000"),
        ("degrees|1", r => Is(r, 11.5)),
        ("degrees|2", r => Is(r, -22.25)),
        ("axisstatus|1", r => r.Split('|') is { Length: 3 } p && p.All(x => bool.TryParse(x, out _))),
        ("capabilities", r => r.Split('|').Length == 10)
    ];

    [Fact]
    [Trait("Category", "Slow")]
    public async Task With_faults_no_reply_reaches_the_wrong_request_and_polling_recovers()
    {
        using var clock = new MountClock();
        using var waiter = new HighResolutionWaiter(clock);
        var settings = new SimulatorSettings();
        var controller = new VirtualController(clock, settings);
        var transport = new SimulatedTransport(controller, settings, clock, waiter, seed: 7);
        using var link = new MountLink(1, transport, clock, new NoLog(), new TransportClaims(),
            new MountLinkOptions());
        link.Start();
        var driver = new SimulatorDriver();
        driver.Attach(link, new SlotSettings { Slot = 1, DriverId = "Simulator" }, clock);
        driver.Initialize(CancellationToken.None);
        var template = driver.BuildPoll()[0];
        long sequence = 1_000_000;
        // Built afresh: a copy made with "with" would share the original's completion.
        MountRequest Request(string command, Lane lane) => new(
            ++sequence, lane, Encoding.ASCII.GetBytes(command + "\r"), template.Expect, RetryPolicy.None,
            template.FirstByteTimeout, template.GapTimeout, RequestKind.Query);
        async Task<MountResponse> Send(MountRequest request)
        {
            link.Submit(request);
            return await request.Done.Task.WaitAsync(TimeSpan.FromSeconds(10));
        }
        (await Send(Request("setdegrees|1|11.5", Lane.Normal))).IsOk.ShouldBeTrue();
        (await Send(Request("setdegrees|2|-22.25", Lane.Normal))).IsOk.ShouldBeTrue();

        // Late replies come after the first-byte timeout of 200 ms and within the drain that follows it, which waits
        // for 40 ms of quiet. Later than that, no protocol without command numbers can tell (spec section 7.4).
        settings.Faults.LatePercent = 2;
        settings.Faults.LateMilliseconds = 215;
        settings.Faults.GarbagePercent = 1;
        settings.Faults.PartialPercent = 1;
        settings.Faults.MissingTerminatorPercent = 0.5;
        settings.Faults.ErrorPercent = 0.5;

        var random = new Random(11);
        var end = clock.GetTimestamp() + (long)(Duration.TotalSeconds * clock.TimestampFrequency);
        int sent = 0, answered = 0;
        var wrong = new List<string>();
        while (clock.GetTimestamp() < end)
        {
            // A few at once, in both lanes, so that a stray reply has someone to go to.
            var batch = Enumerable.Range(0, 4)
                .Select(_ => Questions[random.Next(Questions.Length)])
                .Select(q => (q, Request: Request(q.Command, random.Next(4) == 0 ? Lane.Express : Lane.Normal)))
                .ToList();
            foreach (var item in batch) link.Submit(item.Request);
            foreach (var (question, request) in batch)
            {
                var response = await request.Done.Task.WaitAsync(TimeSpan.FromSeconds(10));
                sent++;
                response.Seq.ShouldBe(request.Seq);
                if (!response.IsOk) continue;
                answered++;
                var text = Encoding.ASCII.GetString(response.Data);
                if (!question.Answers(text)) wrong.Add($"{question.Command} got '{text}'");
            }
        }

        wrong.ShouldBeEmpty();
        sent.ShouldBeGreaterThan(100);
        answered.ShouldBeLessThan(sent, "no fault reached a request, so the run proves nothing");
        ((double)answered / sent).ShouldBeGreaterThan(0.8);
        settings.Faults.LatePercent = settings.Faults.GarbagePercent = settings.Faults.PartialPercent = 0;
        settings.Faults.MissingTerminatorPercent = settings.Faults.ErrorPercent = 0;
        // One exchange may still be draining.
        await Send(Request("mountname", Lane.Normal));
        (await Send(Request("mountname", Lane.Normal))).IsOk.ShouldBeTrue();
        link.State.ShouldBe(LinkState.Connected);
    }
}
