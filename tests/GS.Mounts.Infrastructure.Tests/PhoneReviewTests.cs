// Copyright(C) 2019-2026 Rob Morgan (robert.morgan.e@gmail.com). Licensed under the GNU GPL v3 or later.
using System.Net;
using System.Net.Sockets;
using System.Text;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Infrastructure.Alerts.Phone;
using GS.Mounts.Infrastructure.Logging;
using GS.Mounts.Infrastructure.Settings;
using GS.Mounts.Infrastructure.Support;
using GS.Mounts.Infrastructure.Tests.Fakes;
using Shouldly;

namespace GS.Mounts.Infrastructure.Tests;

/// <summary>What the review of phone alerts found in the channels and the files.</summary>
public sealed class PhoneReviewTests
{
    private static readonly DateTime When = new(2026, 12, 23, 7, 14, 2, DateTimeKind.Utc);

    // An answer's body that would go on for fifty megabytes, counting what was taken of it.
    private sealed class Endless : HttpContent
    {
        public long Written;

        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context)
        {
            var block = new byte[16 * 1024];
            while (Written < 50_000_000)
            {
                await stream.WriteAsync(block);
                Written += block.Length;
            }
        }

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }
    }

    private sealed class Stub : HttpMessageHandler
    {
        public HttpRequestMessage? Request;
        public Func<HttpResponseMessage> Answer = () => new(HttpStatusCode.OK) { Content = new StringContent("{}") };

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Request = request;
            return Task.FromResult(Answer());
        }
    }

    private readonly Stub _http = new();
    private readonly DpapiSecretStore _secrets = new(null);
    private PhoneAlertSettings _settings = new()
    {
        Ntfy = new NtfyChannel(true, "https://ntfy.sh", "obs"), Pushover = new PushoverChannel(true),
        Webhook = new WebhookChannel { On = true }
    };

    public PhoneReviewTests()
    {
        _secrets.Set(SecretNames.PushoverApp, "app");
        _secrets.Set(SecretNames.PushoverUser, "user");
        _secrets.Set(SecretNames.WebhookUrl, "https://hook.test/x");
    }

    private static OutgoingAlert Alert(PhoneEvent what = PhoneEvent.Raised, AlertSeverity severity = AlertSeverity.Error) =>
        new(what, AlertGroup.LinkLost, "slot1.link", severity, 1, "GS Mount 1", "GS Mount 1 · Link", "Lost", null, 1,
            When, When, 7);

    // Answers every connection with the same words, and counts them.
    private static (TcpListener Listener, int Port, Func<int> Met) Answering(string answer)
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var met = 0;
        _ = Task.Run(async () =>
        {
            try
            {
                while (true)
                {
                    using var client = await listener.AcceptTcpClientAsync();
                    Interlocked.Increment(ref met);
                    var stream = client.GetStream();
                    _ = await stream.ReadAsync(new byte[8192]);
                    await stream.WriteAsync(Encoding.ASCII.GetBytes(answer));
                }
            }
            catch (Exception e) when (e is SocketException or ObjectDisposedException or IOException)
            {
            }
        });
        return (listener, ((IPEndPoint)listener.LocalEndpoint).Port, () => Volatile.Read(ref met));
    }

    [Theory]
    [InlineData("301 Moved Permanently")]
    [InlineData("307 Temporary Redirect")]
    public async Task A_redirect_is_not_delivery_and_is_not_followed(string status)
    {
        var target = Answering("HTTP/1.1 200 OK\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
        var first = Answering($"HTTP/1.1 {status}\r\nLocation: http://127.0.0.1:{target.Port}/obs\r\n"
                              + "Content-Length: 0\r\nConnection: close\r\n\r\n");
        _settings = _settings with { Ntfy = new NtfyChannel(true, $"http://127.0.0.1:{first.Port}", "obs") };
        using var http = HttpSender.NewClient();

        var result = await new NtfySender(http, () => _settings, _secrets).SendAsync(Alert(), default);

        result.Outcome.ShouldBe(SendOutcome.Refused);
        result.Problem!.ShouldContain("redirect");
        target.Met().ShouldBe(0);
        first.Listener.Stop();
        target.Listener.Stop();
    }

    [Fact]
    public async Task A_huge_answer_is_not_taken_in()
    {
        var bodies = new List<Endless>();
        _http.Answer = () =>
        {
            bodies.Add(new Endless());
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = bodies[^1] };
        };

        (await new NtfySender(new HttpClient(_http), () => _settings, _secrets).SendAsync(Alert(), default))
            .Outcome.ShouldBe(SendOutcome.Sent);
        (await new PushoverSender(new HttpClient(_http), () => _settings, _secrets).SendAsync(Alert(), default))
            .Outcome.ShouldBe(SendOutcome.Sent);

        bodies.ShouldAllBe(b => b.Written < 1_000_000);
    }

    [Fact]
    public async Task The_ntfy_test_goes_at_normal_priority()
    {
        await new NtfySender(new HttpClient(_http), () => _settings, _secrets)
            .SendAsync(Alert(PhoneEvent.Test, AlertSeverity.Info), default);

        _http.Request!.Headers.GetValues("Priority").Single().ShouldBe("3");
    }

    [Fact]
    public async Task A_very_long_wait_asked_for_is_not_taken_at_its_word()
    {
        _http.Answer = () =>
        {
            var answer = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
            answer.Headers.RetryAfter = new(TimeSpan.FromDays(30));
            return answer;
        };

        var result = await new WebhookSender(new HttpClient(_http), () => _settings, _secrets)
            .SendAsync(Alert(), default);

        result.NotBeforeUtc!.Value.ShouldBeLessThan(DateTime.UtcNow.AddHours(1.1));
    }

    [Fact]
    public void The_ntfy_topic_is_not_written_to_the_log()
    {
        var server = new ServerSettings
        {
            PhoneAlerts = new PhoneAlertSettings { Ntfy = new NtfyChannel(true, Topic: "gsm-quiet-topic") }
        };

        SettingsLines.Of(server).ShouldNotContain(l => l.ToString()!.Contains("gsm-quiet-topic"));
    }

    [Fact]
    public void A_snapshot_cannot_send_to_the_phone_it_came_from()
    {
        using var data = new TempDirectory();
        using var root = new TempDirectory();
        File.WriteAllText(data.File("settings.json"), """
            { "schemaVersion": 3, "server": { "phoneAlerts":
              { "on": true, "ntfy": { "on": true, "server": "https://ntfy.sh", "topic": "gsm-quiet-topic" } } },
              "slots": [] }
            """);
        using var service = new SnapshotService(
            data.Path, root.Path, new SnapshotEnvironment("1", "w", "n", () => null), (_, _) => { });

        var made = service.Take("support")!;

        var text = File.ReadAllText(Path.Combine(made, "settings.json"));
        text.ShouldNotContain("gsm-quiet-topic");
        System.Text.Json.Nodes.JsonNode.Parse(text)!["server"]!["phoneAlerts"]!["on"]!.GetValue<bool>().ShouldBeFalse();
    }
}
