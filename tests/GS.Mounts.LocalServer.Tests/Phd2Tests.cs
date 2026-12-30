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
    internal sealed class FakePhd : IDisposable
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

        await Should.ThrowAsync<PhdException>(() => dither.WaitAsync(TimeSpan.FromSeconds(30)));
    }

    // An answer that is not a number.
    private static string Raw(JsonObject request, string result) =>
        $$"""{"jsonrpc":"2.0","result":{{result}},"id":{{request["id"]}}}""";

    [Fact]
    public async Task PHD2_is_asked_whether_it_is_ready()
    {
        _phd.Answer = request => request["method"]!.ToString() switch
        {
            "get_app_state" => [Raw(request, "\"Looping\"")],
            "get_connected" => [Raw(request, "true")],
            "get_calibrated" => [Raw(request, "false")],
            _ => []
        };
        using var client = await Connect();

        (await client.GetAppStateAsync()).ShouldBe("Looping");
        (await client.GetConnectedAsync()).ShouldBeTrue();
        (await client.GetCalibratedAsync()).ShouldBeFalse();
    }

    [Fact]
    public async Task The_declination_guide_mode_is_read_and_set_and_nothing_else_is_changed()
    {
        _phd.Answer = request => request["method"]!.ToString() switch
        {
            "get_dec_guide_mode" => [Raw(request, "\"Auto\"")],
            "set_dec_guide_mode" => [Raw(request, "0")],
            _ => []
        };
        using var client = await Connect();

        (await client.GetDecGuideModeAsync()).ShouldBe("Auto");
        await client.SetDecGuideModeAsync("Off");

        var set = _phd.Asked.Last();
        set["method"]!.ToString().ShouldBe("set_dec_guide_mode");
        set["params"]!.AsArray().Single()!.ToString().ShouldBe("Off");
    }

    [Fact]
    public async Task A_guide_mode_PHD2_does_not_have_is_refused_before_it_is_sent()
    {
        using var client = await Connect();

        await Should.ThrowAsync<PhdException>(() => client.SetDecGuideModeAsync("Sideways"));

        _phd.Asked.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_guide_mode_that_is_not_one_of_PHD2s_is_not_taken()
    {
        _phd.Answer = request => [Raw(request, "\"Both\"")];
        using var client = await Connect();

        await Should.ThrowAsync<PhdException>(() => client.GetDecGuideModeAsync());
    }

    [Fact]
    public async Task Looping_and_finding_a_star_gives_where_it_is()
    {
        _phd.Answer = request => request["method"]!.ToString() switch
        {
            "loop" => [Raw(request, "0")],
            "find_star" => [Raw(request, "[512.5,300.25]")],
            _ => []
        };
        using var client = await Connect();

        await client.LoopAsync();
        (await client.FindStarAsync()).ShouldBe((512.5, 300.25));
    }

    [Fact]
    public async Task A_picture_is_passed_on_with_its_frame_number_and_the_loop_that_PHD2_had_answered_before_it()
    {
        static string Picture(int frame) => $$"""{"Event":"LoopingExposures","Frame":{{frame}}}""";
        var asked = 0;
        // Before its answer PHD2 reports a picture it took before it was asked.
        _phd.Answer = request => ++asked == 2
            ?
            [
                Picture(4),
                $$"""{"jsonrpc":"2.0","error":{"code":1,"message":"busy"},"id":{{request["id"]}}}""",
                Picture(5)
            ]
            : [Picture(asked), Raw(request, "0"), Picture(asked + 1)];
        using var client = await Connect();
        var pictures = new ConcurrentQueue<PhdPicture>();
        client.Picture += pictures.Enqueue;

        var first = await client.LoopAsync();
        SessionHarness.Until(() => pictures.Count == 2, "the pictures of the first loop");
        await Should.ThrowAsync<PhdException>(() => client.LoopAsync());
        SessionHarness.Until(() => pictures.Count == 4, "the pictures of the loop that was refused");
        var third = await client.LoopAsync();
        SessionHarness.Until(() => pictures.Count == 6, "the pictures of the third loop");

        first.ShouldNotBe(0);
        third.ShouldNotBe(first);
        pictures.ShouldBe([new(1, 0), new(2, first), new(4, first), new(5, first), new(3, first), new(4, third)]);
    }

    [Fact]
    public async Task A_picture_without_a_frame_number_is_passed_on_without_one()
    {
        using var client = await Connect();
        var pictures = new ConcurrentQueue<PhdPicture>();
        client.Picture += pictures.Enqueue;

        _phd.Send("""{"Event":"LoopingExposures"}""");
        _phd.Send("""{"Event":"LoopingExposures","Frame":null}""");
        _phd.Send("""{"Event":"LoopingExposures","Frame":"seven"}""");
        _phd.Send("""{"Event":"LoopingExposures","Frame":8}""");
        SessionHarness.Until(() => pictures.Count == 4, "the pictures");

        pictures.Select(p => p.Frame).ShouldBe([null, null, null, 8]);
    }

    [Fact]
    public async Task No_star_found_says_so()
    {
        _phd.Answer = request => [$$"""{"jsonrpc":"2.0","error":{"code":1,"message":"no star found"},"id":{{request["id"]}}}"""];
        using var client = await Connect();

        var none = await Should.ThrowAsync<PhdException>(() => client.FindStarAsync());

        none.Message.ShouldContain("no star found");
        none.Failure.ShouldBe(PhdFailure.NoStar);
    }

    // -32601 and its like are of the request itself: PHD2 did not look for a star at all.
    [Theory]
    [InlineData("\"error\":{\"code\":-32601,\"message\":\"method not found\"}", null)]
    [InlineData("\"result\":null", PhdFailure.NoStar)]
    public async Task Only_a_search_that_PHD2_made_can_find_no_star(string answer, PhdFailure? failure)
    {
        _phd.Answer = request => [$$"""{"jsonrpc":"2.0",{{answer}},"id":{{request["id"]}}}"""];
        using var client = await Connect();

        (await Should.ThrowAsync<PhdException>(() => client.FindStarAsync())).Failure.ShouldBe(failure);
    }

    [Fact]
    public async Task Guiding_does_not_recalibrate_and_waits_to_settle()
    {
        _phd.Answer = request => request["method"]!.ToString() == "guide"
            ? [FakePhd.Result(request, 0), """{"Event":"SettleDone","Status":0}"""]
            : [];
        using var client = await Connect();

        await client.GuideAsync(1.5, 10, 60);

        var asked = _phd.Asked.Single();
        asked["method"]!.ToString().ShouldBe("guide");
        asked["params"]!["recalibrate"]!.GetValue<bool>().ShouldBeFalse();
        ((double)asked["params"]!["settle"]!["pixels"]!).ShouldBe(1.5);
        ((double)asked["params"]!["settle"]!["time"]!).ShouldBe(10);
        ((double)asked["params"]!["settle"]!["timeout"]!).ShouldBe(60);
    }

    [Fact]
    public async Task Guiding_that_does_not_settle_says_why()
    {
        _phd.Answer = request =>
            [FakePhd.Result(request, 0), """{"Event":"SettleDone","Status":1,"Error":"star lost"}"""];
        using var client = await Connect();

        (await Should.ThrowAsync<PhdException>(() => client.GuideAsync(1, 1, 5))).Message.ShouldContain("star lost");
    }

    // Which kind a settle that failed is: what PHD2 sends once it has answered guide, and whether guiding was stopped
    // there. Only a stop of the guiding that this guide began counts. PHD2 may report the stop of the guiding before
    // it, which a loop asked for here ended, as late as after its answer to guide. And whether that guiding had begun.
    [Theory]
    [InlineData("StartGuiding,SettleBegin", "timed-out waiting for guider to settle", PhdFailure.NotSettled, true)]
    [InlineData("StartGuiding,SettleBegin,GuidingStopped", "Guiding stopped", PhdFailure.GuidingStopped, true)]
    [InlineData("StartGuiding,SettleBegin,GuidingStopped", "Nachf\u00fchrung angehalten",
        PhdFailure.GuidingStopped, true)]
    [InlineData("StartGuiding,GuidingStopped", "Nachf\u00fchrung angehalten", PhdFailure.GuidingStopped, true)]
    [InlineData("SettleBegin,GuidingStopped", "Nachf\u00fchrung angehalten", PhdFailure.GuidingStopped, true)]
    [InlineData("StartGuiding,SettleBegin", "Guiding stopped", PhdFailure.GuidingStopped, true)]
    [InlineData("GuidingStopped,StartGuiding,SettleBegin", "Zeit abgelaufen", PhdFailure.NotSettled, true)]
    [InlineData("GuidingStopped", "Zeit abgelaufen", PhdFailure.NotSettled, false)]
    public async Task A_settle_that_fails_says_whether_guiding_was_stopped_in_PHD2(
        string events, string error, PhdFailure kind, bool began)
    {
        _phd.Answer = request =>
        [
            FakePhd.Result(request, 0),
            .. events.Split(',').Select(name => $$"""{"Event":"{{name}}"}"""),
            new JsonObject { ["Event"] = "SettleDone", ["Status"] = 1, ["Error"] = error }.ToJsonString()
        ];
        using var client = await Connect();

        var failed = await Should.ThrowAsync<PhdException>(() => client.GuideAsync(1, 1, 5));

        (failed.Failure, failed.GuidingBegan).ShouldBe((kind, began));
        failed.Message.ShouldBe($"PHD2 did not settle: {error}");
    }

    [Fact]
    public async Task A_guide_that_PHD2_refuses_is_not_a_settle_that_failed()
    {
        _phd.Answer = request =>
            [$$"""{"jsonrpc":"2.0","error":{"code":1,"message":"not calibrated"},"id":{{request["id"]}}}"""];
        using var client = await Connect();

        (await Should.ThrowAsync<PhdException>(() => client.GuideAsync(1, 1, 5))).Failure.ShouldBeNull();
    }

    [Fact]
    public async Task Stop_capture_is_sent()
    {
        _phd.Answer = request => [FakePhd.Result(request, 0)];
        using var client = await Connect();

        await client.StopCaptureAsync();

        _phd.Asked.Single()["method"]!.ToString().ShouldBe("stop_capture");
    }

    [Fact]
    public async Task What_PHD2_reports_by_itself_is_passed_on()
    {
        using var client = await Connect();
        var notices = new ConcurrentQueue<PhdEvent>();
        var samples = new ConcurrentQueue<PhdSample>();
        client.Notice += notices.Enqueue;
        client.Sample += samples.Enqueue;

        _phd.Send("""{"Event":"GuideStep","Timestamp":1766150000.5,"RADistanceRaw":0.5,"DECDistanceRaw":-0.25}""");
        _phd.Send("""{"Event":"StarLost","Status":"too dim"}""");
        _phd.Send("""{"Event":"LockPositionLost"}""");
        _phd.Send("""{"Event":"GuidingStopped"}""");
        _phd.Send("""{"Event":"AppState","State":"LostLock"}""");
        _phd.Send("""{"Event":"Alert","Msg":"Camera disconnected","Type":"error"}""");
        SessionHarness.Until(() => notices.Count == 5, "the notices");

        samples.Single().ShouldBe(new PhdSample(1766150000.5, 0.5, -0.25));
        notices.ToArray().ShouldBe(
        [
            new(PhdEventKind.StarLost, "too dim"),
            new(PhdEventKind.LockPositionLost, ""),
            new(PhdEventKind.GuidingStopped, ""),
            new(PhdEventKind.AppState, "LostLock"),
            new(PhdEventKind.Alert, "Camera disconnected")
        ]);
    }

    [Fact]
    public async Task What_PHD2_reports_is_told_as_it_came_for_the_log_without_the_name_of_its_computer()
    {
        using var client = await Connect();
        var reports = new ConcurrentQueue<PhdReport>();
        client.Report += reports.Enqueue;

        _phd.Send(
            """
            {"Event":"StarLost","Timestamp":1.5,"Host":"OBSERVATORY","Inst":1,"Frame":7,"SNR":4.25,"Status":"Star lost - low HFD"}
            """);
        _phd.Send("""{"Event":"SettleDone","Host":"OBSERVATORY","Status":1,"Error":"timed-out waiting"}""");
        _phd.Send("""{"Event":"Alert","Host":"OBSERVATORY","Msg":"Camera\ndisconnected","Type":"error"}""");
        _phd.Send("""{"Event":"GuideStep","RADistanceRaw":1,"DECDistanceRaw":2}""");
        // Nothing PHD2 is known to send; the connection is not to be lost by it.
        _phd.Send("""{"Event":"Unknown","Nothing":null,"Nested":{"A":1}}""");
        _phd.Send("""{"Event":"LoopingExposuresStopped"}""");
        SessionHarness.Until(() => reports.Any(r => r.Name == "LoopingExposuresStopped"), "the reports");

        // The version is sent as the connection is made, and may come before anyone listens. So it is kept.
        client.Version.ShouldBe("2.6");
        reports.Where(r => r.Name != "Version").ShouldBe(
        [
            new("StarLost", "Frame 7, SNR 4.25, Status Star lost - low HFD", "Star lost - low HFD"),
            new("SettleDone", "Status 1, Error timed-out waiting", "1"),
            new("Alert", "Msg Camera disconnected, Type error"),
            new("Unknown", "Nothing , Nested {   \"A\": 1 }"),
            new("LoopingExposuresStopped", "")
        ]);
    }

    [Fact]
    public async Task A_guide_step_gives_how_good_the_star_is()
    {
        using var client = await Connect();
        var samples = new ConcurrentQueue<PhdSample>();
        client.Sample += samples.Enqueue;

        _phd.Send(
            """
            {"Event":"GuideStep","Timestamp":5,"RADistanceRaw":1,"DECDistanceRaw":2,"StarMass":812,"SNR":6.5,"HFD":1.25}
            """);
        SessionHarness.Until(() => !samples.IsEmpty, "a sample");

        samples.Single().ShouldBe(new PhdSample(5, 1, 2, 6.5, 812, 1.25));
    }

    [Fact]
    public async Task The_exposure_is_read_in_milliseconds_and_an_answer_that_is_none_is_an_error()
    {
        var answer = "2500";
        _phd.Answer = request => request["method"]!.ToString() == "get_exposure" ? [Raw(request, answer)] : [];
        using var client = await Connect();

        (await client.GetExposureAsync()).ShouldBe(2500);

        answer = "null";
        (await Should.ThrowAsync<PhdException>(() => client.GetExposureAsync())).Message
            .ShouldBe("PHD2 did not say how long it exposes");
    }

    [Fact]
    public async Task A_refusal_keeps_PHD2s_code()
    {
        _phd.Answer = request =>
            [$$"""{"jsonrpc":"2.0","error":{"code":3,"message":"no star found"},"id":{{request["id"]}}}"""];
        using var client = await Connect();

        (await Should.ThrowAsync<PhdException>(() => client.FindStarAsync())).Code.ShouldBe(3);
    }

    // A port that refuses: held, so that no other test's stand-in is given it, by a socket that does not listen.
    private static Socket Refusing(out int port)
    {
        var held = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        held.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        port = ((IPEndPoint)held.LocalEndPoint!).Port;
        return held;
    }

    [Fact]
    public async Task A_connection_refused_can_be_said_without_the_name_or_address_of_the_computer()
    {
        using var held = Refusing(out var port);

        var refused = await Should.ThrowAsync<PhdException>(() => Phd2Client.ConnectAsync("127.0.0.1", port));

        refused.Message.ShouldContain("127.0.0.1");
        refused.Unnamed.ShouldStartWith("PHD2 did not answer: ");
        refused.Unnamed.ShouldNotContain("127.0.0.1");
    }

    [Fact]
    public async Task A_guide_step_without_a_time_gives_not_a_number_for_it()
    {
        using var client = await Connect();
        var samples = new ConcurrentQueue<PhdSample>();
        client.Sample += samples.Enqueue;

        _phd.Send("""{"Event":"GuideStep","RADistanceRaw":1,"DECDistanceRaw":2}""");
        SessionHarness.Until(() => !samples.IsEmpty, "a sample");

        double.IsNaN(samples.Single().Timestamp).ShouldBeTrue();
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
        using var held = Refusing(out var port);
        using var feed = new PhdFeed(TimeProvider.System);

        _ = feed.Connect(new PhdSettings { Host = "127.0.0.1", Port = port });

        SessionHarness.Until(() => feed.Read().Link == PhdLink.Failed, "the failure", 60);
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
