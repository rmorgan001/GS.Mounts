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
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Infrastructure.Phd;
using GS.Mounts.LocalServer.Sessions;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>PHD2's event server: guide steps for the chart, and dithering.</summary>
public sealed class Phd2Tests : IDisposable
{
    private sealed class FakePhd : IDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly CancellationTokenSource _closing = new();
        private StreamWriter? _to;

        public FakePhd()
        {
            _listener.Start();
            _ = Serve();
        }

        public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

        public ConcurrentQueue<JsonObject> Asked { get; } = new();

        /// <summary>The lines answering a request.</summary>
        public Func<JsonObject, IEnumerable<string>> Answer { get; set; } = request => request["method"]!.ToString() switch
        {
            "get_pixel_scale" => [Result(request, 2.0)],
            "dither" => [Result(request, 0), """{"Event":"SettleDone","Status":0}"""],
            _ => []
        };

        public static string Result(JsonObject request, double result) =>
            $$"""{"jsonrpc":"2.0","result":{{result}},"id":{{request["id"]}}}""";

        public void Send(string line)
        {
            SessionHarness.Until(() => _to is not null, "a client");
            lock (_listener) _to!.WriteLine(line);
        }

        public void Hang() => _closing.Cancel();

        private async Task Serve()
        {
            try
            {
                using var client = await _listener.AcceptTcpClientAsync(_closing.Token);
                using var from = new StreamReader(client.GetStream(), Encoding.UTF8);
                _to = new StreamWriter(client.GetStream(), new UTF8Encoding(false)) { AutoFlush = true };
                _to.WriteLine("""{"Event":"Version","PHDVersion":"2.6"}""");
                while (await from.ReadLineAsync(_closing.Token) is { } line)
                {
                    var request = (JsonObject)JsonNode.Parse(line)!;
                    Asked.Enqueue(request);
                    foreach (var answer in Answer(request)) Send(answer);
                }
            }
            catch (Exception e) when (e is OperationCanceledException or IOException or SocketException
                                          or ObjectDisposedException)
            {
            }
        }

        public void Dispose()
        {
            _closing.Cancel();
            _listener.Stop();
        }
    }

    private readonly FakePhd _phd = new();

    public void Dispose() => _phd.Dispose();

    private Task<Phd2Client> Connect() => Phd2Client.ConnectAsync("127.0.0.1", _phd.Port);

    [Fact]
    public async Task A_dither_sends_the_figures_and_waits_to_settle()
    {
        using var client = await Connect();

        await client.DitherAsync(3, 1.5, 10, 30);

        var asked = _phd.Asked.Single();
        asked["method"]!.ToString().ShouldBe("dither");
        var parameters = asked["params"]!;
        ((double)parameters["amount"]!).ShouldBe(3);
        ((double)parameters["settle"]!["pixels"]!).ShouldBe(1.5);
        ((double)parameters["settle"]!["time"]!).ShouldBe(10);
        ((double)parameters["settle"]!["timeout"]!).ShouldBe(30);
    }

    [Fact]
    public async Task A_refused_dither_says_why()
    {
        _phd.Answer = request =>
            [$$"""{"jsonrpc":"2.0","error":{"code":1,"message":"not guiding"},"id":{{request["id"]}}}"""];
        using var client = await Connect();

        (await Should.ThrowAsync<PhdException>(() => client.DitherAsync(1, 1, 1, 5))).Message
            .ShouldContain("not guiding");
    }

    [Fact]
    public async Task A_settle_that_fails_says_why()
    {
        _phd.Answer = request =>
            [FakePhd.Result(request, 0), """{"Event":"SettleDone","Status":1,"Error":"timed-out"}"""];
        using var client = await Connect();

        (await Should.ThrowAsync<PhdException>(() => client.DitherAsync(1, 1, 1, 5))).Message
            .ShouldContain("timed-out");
    }

    [Fact]
    public async Task A_connection_lost_while_settling_ends_the_wait()
    {
        _phd.Answer = request => [FakePhd.Result(request, 0)];
        using var client = await Connect();
        var dither = client.DitherAsync(1, 1, 1, 60);
        SessionHarness.Until(() => !_phd.Asked.IsEmpty, "the dither");

        _phd.Hang();

        await Should.ThrowAsync<PhdException>(() => dither.WaitAsync(TimeSpan.FromSeconds(20)));
    }

    [Fact]
    public void The_feed_gives_guide_steps_in_arc_seconds_until_disconnected()
    {
        using var feed = new PhdFeed(TimeProvider.System);

        _ = feed.Connect(new PhdSettings { Host = "127.0.0.1", Port = _phd.Port });
        SessionHarness.Until(() => feed.Read().Link == PhdLink.Connected, "PHD2");
        _phd.Send("not json");
        _phd.Send("""{"Event":"GuideStep","RADistanceRaw":0.5,"DECDistanceRaw":-0.25}""");
        SessionHarness.Until(() => feed.Read().Steps.Count == 1, "a step");

        var step = feed.Read().Steps[0];
        (step.Number, step.RaArcseconds, step.DecArcseconds).ShouldBe((1, 1.0, -0.5));
        feed.Disconnect();
        feed.Read().Link.ShouldBe(PhdLink.Off);
    }

    [Fact]
    public void A_feed_with_nothing_to_connect_to_says_so()
    {
        var port = _phd.Port;
        _phd.Dispose();
        using var feed = new PhdFeed(TimeProvider.System);

        _ = feed.Connect(new PhdSettings { Host = "127.0.0.1", Port = port });

        SessionHarness.Until(() => feed.Read().Link == PhdLink.Failed, "the failure", 20);
        feed.Read().Message!.ShouldContain("did not answer");
    }

    [Fact]
    public void A_feed_whose_PHD2_goes_away_says_so()
    {
        using var feed = new PhdFeed(TimeProvider.System);
        _ = feed.Connect(new PhdSettings { Host = "127.0.0.1", Port = _phd.Port });
        SessionHarness.Until(() => feed.Read().Link == PhdLink.Connected, "PHD2");

        _phd.Hang();

        SessionHarness.Until(() => feed.Read().Link == PhdLink.Failed, "the loss");
    }
}
