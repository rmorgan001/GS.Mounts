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

    private Func<HttpResponseMessage> Limited(string? reset, TimeSpan? retryAfter = null) => () =>
    {
        var answer = new HttpResponseMessage(HttpStatusCode.TooManyRequests) { Content = new StringContent("{}") };
        if (reset is not null) answer.Headers.TryAddWithoutValidation("X-Limit-App-Reset", reset);
        if (retryAfter is { } wait) answer.Headers.RetryAfter = new(wait);
        return answer;
    };

    [Fact]
    public async Task A_reset_time_years_away_is_not_taken_at_its_word()
    {
        _http.Answer = Limited(new DateTimeOffset(2100, 1, 1, 0, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds().ToString());

        var result = await new PushoverSender(new HttpClient(_http), () => _settings, _secrets)
            .SendAsync(Alert(), default);

        result.Outcome.ShouldBe(SendOutcome.RateLimited);
        result.NotBeforeUtc!.Value.ShouldBeLessThan(DateTime.UtcNow.AddHours(1.1));
    }

    [Theory]
    [InlineData(3)]
    [InlineData(20)]
    [InlineData(31)]
    public async Task Pushover_s_month_is_waited_out_and_not_tried_every_hour(int days)
    {
        var reset = DateTimeOffset.UtcNow.AddDays(days).ToUnixTimeSeconds();
        _http.Answer = Limited(reset.ToString());

        var result = await new PushoverSender(new HttpClient(_http), () => _settings, _secrets)
            .SendAsync(Alert(), default);

        result.Outcome.ShouldBe(SendOutcome.RateLimited);
        result.NotBeforeUtc.ShouldBe(DateTimeOffset.FromUnixTimeSeconds(reset).UtcDateTime);
    }

    [Fact]
    public async Task A_reset_time_past_any_month_is_not_taken_at_its_word()
    {
        _http.Answer = Limited(DateTimeOffset.UtcNow.AddDays(33).ToUnixTimeSeconds().ToString());

        var result = await new PushoverSender(new HttpClient(_http), () => _settings, _secrets)
            .SendAsync(Alert(), default);

        result.NotBeforeUtc!.Value.ShouldBeLessThan(DateTime.UtcNow.AddHours(1.1));
    }

    [Theory]
    [InlineData("99999999999999999")]
    [InlineData("-99999999999999999")]
    [InlineData("soon")]
    public async Task A_reset_time_that_cannot_be_read_counts_as_none(string reset)
    {
        _http.Answer = Limited(reset, TimeSpan.FromMinutes(3));

        var result = await new PushoverSender(new HttpClient(_http), () => _settings, _secrets)
            .SendAsync(Alert(), default);

        result.Outcome.ShouldBe(SendOutcome.RateLimited);
        result.NotBeforeUtc!.Value.ShouldBeInRange(DateTime.UtcNow.AddMinutes(2.5), DateTime.UtcNow.AddMinutes(3.5));
    }

    [Fact]
    public async Task Only_Pushover_is_asked_for_its_reset_time()
    {
        _http.Answer = Limited(DateTimeOffset.UtcNow.AddMinutes(40).ToUnixTimeSeconds().ToString(), TimeSpan.FromMinutes(3));

        var result = await new WebhookSender(new HttpClient(_http), () => _settings, _secrets)
            .SendAsync(Alert(), default);

        result.NotBeforeUtc!.Value.ShouldBeLessThan(DateTime.UtcNow.AddMinutes(3.5));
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

    private const string WithTopic = """
        { "schemaVersion": 3, "server": { "phoneAlerts":
          { "on": true, "ntfy": { "on": true, "server": "https://ntfy.sh", "topic": "gsm-quiet-topic" } } },
          "slots": [] }
        """;

    private static string Packaged(string zip, string entry)
    {
        using var read = System.IO.Compression.ZipFile.OpenRead(zip);
        using var reader = new StreamReader(read.GetEntry(entry)!.Open());
        return reader.ReadToEnd();
    }

    [Fact]
    public void A_support_package_leaves_the_topic_out_of_logs_written_before_it_was_left_out()
    {
        using var data = new TempDirectory();
        using var root = new TempDirectory();
        using var logs = new TempDirectory();
        File.WriteAllText(data.File("settings.json"), WithTopic);
        // As a build from before the fix began its log, and went on.
        File.WriteAllLines(logs.File("GSSessionLog2026-12-23-10.txt"),
        [
            "2026-12-23 10:00:00.000|00001|0|Server|Server|Information|1|set_PhoneAlerts.Ntfy.Server|https://ntfy.sh",
            "2026-12-23 10:00:00.000|00002|0|Server|Server|Information|1|set_PhoneAlerts.Ntfy.Topic|gsm-older-topic",
            "2026-12-23 10:00:00.000|00003|0|Server|Server|Information|1|set_Lan.AccessToken|tk_abc|def",
            "2026-12-23 10:00:01.000|00004|0|Server|Server|Error|1|Send|https://ntfy.sh/gsm-quiet-topic said no",
            "2026-12-23 10:00:02.000|00005|1|Telescope|Mount|Information|1|set_Tracking|True"
        ]);
        using var service = new SnapshotService(
            data.Path, root.Path, new SnapshotEnvironment("1", "w", "n", () => null), (_, _) => { });

        var text = Packaged(service.Package(logs.Path), "Logs/GSSessionLog2026-12-23-10.txt");

        text.ShouldNotContain("gsm-older-topic");
        text.ShouldNotContain("gsm-quiet-topic");
        text.ShouldNotContain("tk_abc");
        text.ShouldNotContain("def");
        var lines = text.Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Length > 0).ToList();
        lines.Count.ShouldBe(5);
        lines[0].ShouldEndWith("|set_PhoneAlerts.Ntfy.Server|https://ntfy.sh");
        lines[1].ShouldEndWith("|set_PhoneAlerts.Ntfy.Topic|");
        lines[3].ShouldEndWith(" said no");
        lines[4].ShouldEndWith("|set_Tracking|True");
    }

    [Fact]
    public void A_support_package_does_not_take_an_old_copy_of_the_settings_as_it_is()
    {
        using var data = new TempDirectory();
        using var root = new TempDirectory();
        using var logs = new TempDirectory();
        // A copy made by a build from before the fix, and no new one can be made.
        Directory.CreateDirectory(Path.Combine(root.Path, "LatestSettings"));
        File.WriteAllText(Path.Combine(root.Path, "LatestSettings", "settings.json"), WithTopic.Replace(
            "\"phoneAlerts\"", "\"accessCodeHash\": \"HASH\", \"phoneAlerts\""));
        File.WriteAllText(Path.Combine(root.Path, "LatestSettings", "sites.json"), "not json: gsm-quiet-topic");
        var failed = new List<string>();
        using var service = new SnapshotService(
            data.Path, root.Path, new SnapshotEnvironment("1", "w", "n", () => null),
            (bad, said) => { if (bad) failed.Add(said); });

        string zip;
        // Held so that it can be read and the folder it is in cannot be replaced.
        using (File.Open(Path.Combine(root.Path, "LatestSettings", "settings.json"), FileMode.Open, FileAccess.Read,
                   FileShare.Read))
            zip = service.Package(logs.Path);

        failed.ShouldContain(f => f.Contains("Snapshot (support) failed"));
        var text = Packaged(zip, "LatestSettings/settings.json");
        text.ShouldNotContain("gsm-quiet-topic");
        text.ShouldNotContain("HASH");
        System.Text.Json.Nodes.JsonNode.Parse(text)!["server"]!["phoneAlerts"]!["on"]!.GetValue<bool>().ShouldBeFalse();
        using var read = System.IO.Compression.ZipFile.OpenRead(zip);
        read.GetEntry("LatestSettings/sites.json").ShouldBeNull("what cannot be read cannot be cleared");
    }
}
