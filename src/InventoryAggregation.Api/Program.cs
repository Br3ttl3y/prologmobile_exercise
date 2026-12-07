using InventoryAggregation.Api.Options;
using InventoryAggregation.Api.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Options;
using PrologMobile.API;
using PrologMobile.API.Configuration;
using PrologMobile.API.Exceptions;

var builder = WebApplication.CreateBuilder(args);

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
    missing.Add("InventoryApi__ApiKey (set it as an environment variable — never commit the key itself)");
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
        maxRetryAfterMs: o.MaxRetryAfterMs);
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

var app = builder.Build();

app.MapGet("/api/inventory/summary", async (IInventoryApiClient client, IInventoryAggregator aggregator, CancellationToken ct) =>
{
    // The composition root names the concrete service — it is stateless, so there is nothing to register.
    var service = new InventorySummaryService();

    try
    {
        return Results.Ok(await service.GetSummaryAsync(client, aggregator, ct));
    }
    catch (InventoryApiException ex)
    {
        // 502 = "our upstream failed". A 500 would mean *we* failed — callers route their own
        // retry policy differently depending on which side broke.
        return Results.Problem(
            detail: ex.Detail ?? ex.Message,
            title: "Upstream inventory API unavailable",
            statusCode: StatusCodes.Status502BadGateway);
    }
});

// OpenAPI document endpoint (/openapi/v1.json) so the API is self-documenting.
app.MapOpenApi();

app.Run();

// Marker type so integration tests can use WebApplicationFactory<Program>.
public partial class Program { }
