using InventoryAggregation.Api.Options;
using InventoryAggregation.Api.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration.UserSecrets;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PrologMobile.API;
using PrologMobile.API.Configuration;
using PrologMobile.API.Exceptions;
using PrologMobile.API.Models;

var builder = WebApplication.CreateBuilder(args);

// Local-development secrets: `dotnet user-secrets set InventoryApi__ApiKey *** (see README).
// The id comes from the project's UserSecretsId (csproj), so no real key ever needs to be
// committed. Development-only by convention — production is expected to supply environment
// variables, which win over this source anyway.
if (builder.Environment.IsDevelopment())
    builder.Configuration.AddUserSecrets<Program>();

// ---------------------------------------------------------------------------
// Composition root — the only place in the system that names concrete types.
// Everything else answers "what do you need?"; this file answers "who builds it?".
// ---------------------------------------------------------------------------

// Fail fast, fail loud: refuse to boot without the configuration we need, with a message
// that says exactly what is missing and where it comes from.
var config = builder.Configuration.GetSection(InventoryApiOptions.SectionName);
var missing = new List<string>();
if (string.IsNullOrWhiteSpace(config["BaseUrl"]))
    missing.Add("InventoryApi__BaseUrl");
if (string.IsNullOrWhiteSpace(config["ApiKey"]))
    missing.Add("InventoryApi__ApiKey (set it as an environment variable or user secret — see README; never commit the key itself)");
// A timeout that cannot bound a request is as bad as none at all; one above 5 minutes would tie up
// callers far longer than any retry policy would.
if (int.TryParse(config["HttpTimeoutSeconds"], out var timeoutSeconds) && timeoutSeconds is < 1 or > 300)
    missing.Add("InventoryApi__HttpTimeoutSeconds (must be between 1 and 300 seconds)");
if (missing.Count > 0)
    throw new InvalidOperationException($"Missing required configuration: {string.Join(", ", missing)}.");

// App-world configuration, bound from appsettings.json + environment variables.
builder.Services.AddOptions<InventoryApiOptions>()
    .Bind(builder.Configuration.GetSection(InventoryApiOptions.SectionName));

// The translation point: app-world options → SDK-world settings, one line per value.
// The SDK never sees "configuration" as a concept — it receives plain values.
builder.Services.AddSingleton<InventoryApiSettings>(sp =>
{
    var o = sp.GetRequiredService<IOptions<InventoryApiOptions>>().Value;
    // Settings validates itself at construction — an invalid combination fails here, not mid-request.
    return new InventoryApiSettings(
        o.BaseUrl,
        o.ApiKey,
        pageSize: o.PageSize,
        maxPages: o.MaxPages,
        maxRetries: o.MaxRetries,
        initialRetryDelayMs: o.InitialRetryDelayMs,
        maxRetryDelayMs: o.MaxRetryDelayMs,
        maxRetryAfterMs: o.MaxRetryAfterMs,
        minRequestIntervalMs: o.MinRequestIntervalMs);
});

// Typed client via the factory: the HttpClient wrapper is cheap and transient; the underlying
// handler pool is managed and rotated by the factory (bounds both socket exhaustion and DNS staleness).
// The per-request timeout turns "the upstream hung" into a retryable failure instead of a stuck request.
builder.Services.AddHttpClient<IInventoryApiClient, PrologMobileInventoryClient>((sp, client) =>
{
    var o = sp.GetRequiredService<IOptions<InventoryApiOptions>>().Value;
    client.Timeout = TimeSpan.FromSeconds(o.HttpTimeoutSeconds);
});

// Problem domain: one instance per request (scoped). Stateless, so nothing leaks between users.
builder.Services.AddScoped<IInventoryAggregator, InventoryAggregator>();

// First-party OpenAPI document generation (Microsoft.AspNetCore.OpenApi 10.x) — the endpoint is self-documenting.
builder.Services.AddOpenApi();

// Declare the logging dependency explicitly: startup logging below is a real requirement, and some
// test hosts (WebApplicationFactory) build their host without the default logging registrations.
builder.Services.AddLogging();
// The host normally registers ILogger as part of its defaults; some test hosts build the container without it.
// Declare the dependency explicitly; in normal hosting this simply adds an equivalent logger.
builder.Services.AddSingleton<ILogger>(sp => sp.GetRequiredService<ILoggerFactory>().CreateLogger("InventoryAggregation.Startup"));

var app = builder.Build();

// Fail fast on settings too: force the lazy factory to run at startup so an invalid combination
// (e.g. PageSize=30) dies here — before any request could turn it into an unhandled 500.
app.Services.GetRequiredService<InventoryApiSettings>();

var logger = app.Services.GetRequiredService<ILogger>();

// ---------------------------------------------------------------------------
// Shared in-flight fetch: the summary is process-wide state, not per-caller state.
// Without this, N concurrent callers would make N× upstream traffic against the same
// 5 req / 10 s budget — the rate limit belongs to the upstream, not to one request.
// ---------------------------------------------------------------------------
Task<InventoryDataset>? inFlightFetch = null;
object fetchGate = new();

async Task<InventoryDataset> SharedFetchAsync(IInventoryApiClient client, CancellationToken ct)
{
    // Fast path: a fetch is already running — join it instead of starting another one.
    if (inFlightFetch is { } existing)
        return await existing.WaitAsync(ct);

    Task<InventoryDataset> current;
    lock (fetchGate)
        current = inFlightFetch ??= client.FetchAllAsync(default);

    try
    {
        return await current.WaitAsync(ct);
    }
    finally
    {
        // Clear on completion so the NEXT request starts a fresh fetch: a stale summary is worse
        // than no summary, and the next caller's data must reflect upstream's current state.
        // Only clear if the field still points at OUR task — a newer fetch may have started meanwhile.
        lock (fetchGate)
            if (ReferenceEquals(inFlightFetch, current))
                inFlightFetch = null;
    }
}

app.MapGet("/api/inventory/summary", async (IInventoryApiClient client, IInventoryAggregator aggregator, CancellationToken ct) =>
{
    // The composition root names the concrete service — it is stateless, so there is nothing to register.
    var service = new InventorySummaryService();

    try
    {
        return Results.Ok(service.BuildResponse(await SharedFetchAsync(client, ct), aggregator));
    }
    catch (InventoryApiException ex)
    {
        // 502 = "our upstream failed". A 500 would mean *we* failed — callers route their own
        // retry policy differently depending on which side broke. The full exception (including any
        // upstream detail) goes to the logs; the response carries only fixed, SDK-generated text —
        // never raw upstream bytes.
        logger.LogWarning(ex, "Upstream inventory fetch failed for /api/inventory/summary; returning 502.");
        return Results.Problem(
            detail: ex.StatusCode is int status ? $"Upstream returned HTTP {status}." : "The upstream returned an unusable response.",
            title: "Upstream inventory API unavailable",
            statusCode: StatusCodes.Status502BadGateway);
    }
});

// OpenAPI document endpoint (/openapi/v1.json) so the API is self-documenting.
app.MapOpenApi();

app.Run();

// Marker type so integration tests can use WebApplicationFactory<Program>.
/// <summary>Marker type so integration tests can construct the host via <c>WebApplicationFactory&lt;Program&gt;</c>; the real entry point is the top-level statements above.</summary>
public partial class Program { }
