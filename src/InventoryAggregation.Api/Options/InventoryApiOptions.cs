namespace InventoryAggregation.Api.Options;

/// <summary>
/// Configuration for talking to the upstream Inventory API. Bound from the "InventoryApi"
/// configuration section (appsettings.json, environment variables, or user secrets).
/// The API key itself is never committed: see README ("Configuring the API key").
/// </summary>
public sealed class InventoryApiOptions
{
    /// <summary>Name of the configuration section this options object binds from.</summary>
    public const string SectionName = "InventoryApi";

    /// <summary>Base address of the upstream API (trailing slash OK).</summary>
    public string BaseUrl { get; init; } = string.Empty;

    /// <summary>Value sent in the x-api-key request header. Injected via environment variable or user secrets.</summary>
    public string ApiKey { get; init; } = string.Empty;

    /// <summary>Records per page requested from upstream (the API accepts 1-25).</summary>
    public int PageSize { get; init; } = 25;

    /// <summary>Number of retries after the initial attempt for transient failures (429 / 5xx / transport errors).</summary>
    public int MaxRetries { get; init; } = 3;

    /// <summary>Initial retry delay in ms; doubles on each subsequent attempt (exponential backoff with jitter).</summary>
    public int InitialRetryDelayMs { get; init; } = 500;

    /// <summary>Upper bound for any single retry delay, in ms.</summary>
    public int MaxRetryDelayMs { get; init; } = 5_000;

    /// <summary>Safety cap on pages fetched in a single run, guarding against a pathological upstream loop.</summary>
    public int MaxPages { get; init; } = 1_000;

    /// <summary>Upper bound for an upstream-supplied Retry-After value, in ms. A lying header cannot hang the client.</summary>
    public int MaxRetryAfterMs { get; init; } = 30_000;

    /// <summary>Minimum interval between consecutive upstream requests, in ms (the 5 req / 10 s budget).</summary>
    public int MinRequestIntervalMs { get; init; } = 2_000;

    /// <summary>Per-request timeout in seconds. Bounds "hangs": an unresponsive upstream becomes a retryable failure instead of a stuck request.</summary>
    public int HttpTimeoutSeconds { get; init; } = 15;
}
