// Copyright(C) 2019-2026 Rob Morgan (robert.morgan.e@gmail.com). Licensed under the GNU GPL v3 or later.
using System.Globalization;
using System.Net;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;

namespace GS.Mounts.Infrastructure.Alerts.Phone;

/// <summary>
/// What the channels share: a time limit, and answers turned into outcomes. No problem text is made from an address
/// or an exception, either of which may hold a token.
/// </summary>
public abstract class HttpSender(
    HttpClient http, Func<PhoneAlertSettings> settings, ISecretStore secrets, TimeProvider? time) : IAlertSender
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);
    // The longest a service's own "wait this long" is taken for.
    private static readonly TimeSpan LongestWait = TimeSpan.FromHours(1);
    // Pushover's allowance is by the month: the second it names for its return is believed up to this far ahead.
    private static readonly TimeSpan LongestReset = TimeSpan.FromDays(32);
    // No answer that is read needs more.
    private const int MostAnswer = 64 * 1024;

    private readonly TimeProvider _time = time ?? TimeProvider.System;

    /// <inheritdoc />
    public abstract ChannelSet Channel { get; }

    /// <summary>The settings as they stand.</summary>
    protected PhoneAlertSettings Settings => settings();

    /// <summary>The saved secrets.</summary>
    protected ISecretStore Secrets => secrets;

    /// <inheritdoc />
    public abstract Task<SendResult> SendAsync(OutgoingAlert alert, CancellationToken token);

    /// <inheritdoc />
    public virtual Task<SendResult> CancelAsync(string receipt, CancellationToken token) =>
        Task.FromResult(new SendResult(SendOutcome.Sent));

    /// <summary>The client the channels send with. It follows no redirect, which would lose the message.</summary>
    public static HttpClient NewClient() => new(new SocketsHttpHandler { AllowAutoRedirect = false });

    /// <summary>A refusal for a setting or secret that is missing.</summary>
    protected static SendResult Missing(string what) => new(SendOutcome.Refused, $"The {what} is missing");

    /// <summary>Sends a request, and reads the answer with <paramref name="sent"/> if the service took it.</summary>
    protected async Task<SendResult> Post(
        Func<HttpRequestMessage> make, string who, CancellationToken token,
        Func<HttpResponseMessage, CancellationToken, Task<SendResult>>? sent = null,
        Func<HttpResponseMessage, CancellationToken, Task<string?>>? why = null)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(Timeout);
        try
        {
            using var request = make();
            using var answer = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, limit.Token)
                .ConfigureAwait(false);
            if (answer.IsSuccessStatusCode)
                return sent is null || !await Readable(answer, limit.Token).ConfigureAwait(false)
                    ? new(SendOutcome.Sent)
                    : await sent(answer, limit.Token).ConfigureAwait(false);
            // Following would turn the message into an empty request, or take its secrets elsewhere.
            if ((int)answer.StatusCode is >= 300 and < 400)
                return new(SendOutcome.Refused,
                    $"{who} redirects to another address: give the address that it redirects to");
            var said = why is null || !await Readable(answer, limit.Token).ConfigureAwait(false)
                ? null
                : await why(answer, limit.Token).ConfigureAwait(false);
            var problem = $"{who} says: {said ?? "HTTP " + (int)answer.StatusCode}";
            return answer.StatusCode switch
            {
                HttpStatusCode.TooManyRequests => new(SendOutcome.RateLimited, problem, NotBeforeUtc: Reset(answer)),
                HttpStatusCode.RequestTimeout or >= HttpStatusCode.InternalServerError => new(SendOutcome.Retry, problem),
                _ => new(SendOutcome.Refused, problem)
            };
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            return new(SendOutcome.Retry, $"No answer from {who} in {Timeout.TotalSeconds:0} s");
        }
        catch (HttpRequestException)
        {
            return new(SendOutcome.Retry, $"{who} could not be reached");
        }
        catch (Exception e) when (e is UriFormatException or InvalidOperationException or FormatException)
        {
            return new(SendOutcome.Refused, $"The address or a value for {who} cannot be used");
        }
    }

    // Takes in the answer's body, unless it is more than any service has to say.
    private static async Task<bool> Readable(HttpResponseMessage answer, CancellationToken token)
    {
        try
        {
            await answer.Content.LoadIntoBufferAsync(MostAnswer, token).ConfigureAwait(false);
            return true;
        }
        catch (HttpRequestException)
        {
            return false;
        }
    }

    // Pushover names the second its month's allowance comes back, which is waited for: trying every hour until then
    // would only be refused. Others may say how long to wait, which is not taken for more than an hour. A second
    // further off than any month is taken for an hour too, and one that is no time at all counts as none given.
    private DateTime Reset(HttpResponseMessage answer)
    {
        var now = _time.GetUtcNow().UtcDateTime;
        var latest = now + LongestWait;
        if (Channel == ChannelSet.Pushover && answer.Headers.TryGetValues("X-Limit-App-Reset", out var values)
            && long.TryParse(values.First(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var second)
            && second >= 0 && second <= DateTimeOffset.MaxValue.ToUnixTimeSeconds())
        {
            var reset = DateTimeOffset.FromUnixTimeSeconds(second).UtcDateTime;
            return reset - now <= LongestReset ? reset : latest;
        }
        var wait = answer.Headers.RetryAfter?.Delta ?? TimeSpan.FromMinutes(10);
        return wait < LongestWait ? now + wait : latest;
    }

    /// <summary>The message with its details, the text of both.</summary>
    protected static string Text(OutgoingAlert alert) =>
        string.IsNullOrWhiteSpace(alert.Details) ? alert.Message : $"{alert.Message}\n{alert.Details}";

    /// <summary>No longer than <paramref name="most"/> characters.</summary>
    protected static string Cut(string text, int most) => text.Length <= most ? text : text[..(most - 1)] + "…";
}
