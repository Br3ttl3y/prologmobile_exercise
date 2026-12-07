using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using PrologMobile.API.Models;

namespace PrologMobile.API.Tests;

/// <summary>
/// A hand-rolled HttpMessageHandler that plays back a scripted sequence of responses —
/// the SDK's tests fake HTTP at this boundary and never touch the network.
/// Every request URI is recorded so tests can assert exactly how many calls were made.
/// Responses observe the cancellation token like a real handler: HttpClient.Timeout works by
/// cancelling a linked token, so a delay that ignored it would never time out.
/// </summary>
internal sealed class ScriptedHttpHandler : HttpMessageHandler
{
    private readonly Queue<Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>>> _script;

    public List<string> RequestUris { get; } = [];
    public HttpRequestMessage? LastRequest { get; private set; }

    public ScriptedHttpHandler(params Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>>[] script)
        => _script = new(script);

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        RequestUris.Add(request.RequestUri?.ToString() ?? "<null>");
        LastRequest = request;
        if (_script.Count == 0)
            throw new InvalidOperationException("Scripted handler ran out of responses — the client fetched more pages than were scripted.");
        return _script.Dequeue()(request, cancellationToken);
    }

    /// <summary>A 200 OK carrying a serialized page (or an arbitrary raw body for malformed-JSON tests).</summary>
    public static Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> Page(RecordsPage? page = null, string? rawBody = null) =>
        (_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(rawBody ?? JsonSerializer.Serialize(page), Encoding.UTF8, "application/json"),
        });

    /// <summary>A non-200 status with an optional body.</summary>
    public static Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> Status(HttpStatusCode code, string body = "") =>
        (_, _) => Task.FromResult(new HttpResponseMessage(code) { Content = new StringContent(body, Encoding.UTF8, "application/json") });

    /// <summary>A 429 that tells the client to wait N seconds (tests Retry-After honoring).</summary>
    public static Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> RateLimitAfterSeconds(int seconds) =>
        (_, _) => Task.FromResult(new HttpResponseMessage((HttpStatusCode)429)
        {
            Headers = { RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(seconds)) },
        });

    /// <summary>A 429 that specifies Retry-After in HTTP-date form (tests the date branch of the retry policy).</summary>
    public static Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> RateLimitAfterDate(DateTimeOffset date) =>
        (_, _) => Task.FromResult(new HttpResponseMessage((HttpStatusCode)429)
        {
            Headers = { RetryAfter = new RetryConditionHeaderValue(date) },
        });

    /// <summary>A 200 OK that only answers after a delay (tests the per-request timeout path).</summary>
    public static Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> DelayedPage(TimeSpan delay, RecordsPage? page = null, string? rawBody = null) =>
        async (_, cancellationToken) =>
        {
            await Task.Delay(delay, cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(rawBody ?? JsonSerializer.Serialize(page), Encoding.UTF8, "application/json"),
            };
        };

    /// <summary>A transport-level failure: the server is not accepting connections (connection refused).</summary>
    public static Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> TransportFailure() =>
        (_, _) => throw new HttpRequestException("connection refused");
}