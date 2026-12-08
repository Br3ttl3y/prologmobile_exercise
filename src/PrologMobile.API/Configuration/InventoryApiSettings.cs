using PrologMobile.API.Exceptions;
using PrologMobile.API.Infrastructure;
namespace PrologMobile.API.Configuration;

/// <summary>
/// Plain configuration for <see cref="PrologMobileInventoryClient"/>. Validated at
/// initialization: an invalid settings object cannot be constructed, so every client that
/// holds one is guaranteed to be able to run. Deliberately a POCO with no framework
/// dependencies: the host application owns "where do these values come from" (appsettings,
/// environment variables, secrets) and translates them into this object at its composition root.
/// </summary>
public sealed class InventoryApiSettings
{
    /// <summary>Absolute base address of the upstream server, e.g. "https://stg.prologmobile.com". The SDK owns the API path.</summary>
    public string BaseUrl { get; }

    /// <summary>Value sent in the x-api-key request header.</summary>
    public string ApiKey { get; }

    /// <summary>Records per page requested from upstream. The API accepts 1-25.</summary>
    public int PageSize { get; }

    /// <summary>Safety cap on pages fetched in one run — the one stop condition the upstream cannot influence.</summary>
    public int MaxPages { get; }

    /// <summary>Retries after the initial attempt for transient failures (429 / 5xx / transport errors).</summary>
    public int MaxRetries { get; }

    /// <summary>Initial retry delay in ms; doubles per attempt (exponential backoff with jitter). Never below 1 ms.</summary>
    public int InitialRetryDelayMs { get; }

    /// <summary>Upper bound for any single computed retry delay, in ms. Never below the initial delay.</summary>
    public int MaxRetryDelayMs { get; }

    /// <summary>Upper bound for an upstream-supplied Retry-After value, in ms. A lying header cannot hang the client.</summary>
    public int MaxRetryAfterMs { get; }

    /// <summary>Minimum interval between consecutive upstream requests, in ms. The upstream rate limit is 5 req / 10 s, so the default of 2000 ms keeps one fetch under budget.</summary>
    public int MinRequestIntervalMs { get; }

    /// <summary>Validates and stores the client configuration; an invalid value throws <see cref="InventoryApiSettingsException"/> at construction, so an unusable object cannot exist.</summary>
    public InventoryApiSettings(
        string baseUrl,
        string apiKey,
        int pageSize = 25,
        int maxPages = 1_000,
        int maxRetries = 3,
        int initialRetryDelayMs = 500,
        int maxRetryDelayMs = 5_000,
        int maxRetryAfterMs = 30_000,
        int minRequestIntervalMs = 2_000)
    {
        if (string.IsNullOrWhiteSpace(baseUrl) ||
            !Uri.TryCreate(baseUrl, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            throw new InventoryApiSettingsException(Resources.SettingsBaseUrlInvalid);
        }

        BaseUrl = baseUrl;
        ApiKey = string.IsNullOrWhiteSpace(apiKey)
            ? throw new InventoryApiSettingsException(Resources.SettingsApiKeyRequired)
            : apiKey;
        PageSize = pageSize is >= 1 and <= 25
            ? pageSize
            : throw new InventoryApiSettingsException(Resources.SettingsPageSizeOutOfRange);
        MaxPages = maxPages >= 1
            ? maxPages
            : throw new InventoryApiSettingsException(Resources.SettingsMaxPagesOutOfRange);
        MaxRetries = maxRetries is >= 0 and <= 10
            ? maxRetries
            : throw new InventoryApiSettingsException(Resources.SettingsMaxRetriesOutOfRange);

        var initialDelay = Math.Max(initialRetryDelayMs, 1);
        InitialRetryDelayMs = initialDelay;
        MaxRetryDelayMs = Math.Max(maxRetryDelayMs, initialDelay);
        MaxRetryAfterMs = Math.Max(maxRetryAfterMs, 0);
        MinRequestIntervalMs = Math.Max(minRequestIntervalMs, 0);
    }
}
