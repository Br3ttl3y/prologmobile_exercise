namespace PrologMobile.API.Exceptions;

/// <summary>
/// Raised when the upstream Inventory API cannot deliver a usable dataset: an unrecoverable
/// HTTP status, exhausted retries, or an unparseable response body. The consuming application
/// maps this to a 502 response so its callers never see an unhandled exception.
/// </summary>
public sealed class InventoryApiException : Exception
{
    /// <summary>Creates the exception for a failed upstream fetch. <paramref name="message"/> is caller-safe; <paramref name="statusCode"/> and <paramref name="detail"/> carry upstream context for logging.</summary>
    public InventoryApiException(string message, int? statusCode = null, string? detail = null, Exception? inner = null)
        : base(message, inner)
    {
        StatusCode = statusCode;
        Detail = detail;
    }

    /// <summary>HTTP status returned by upstream, if any (null for pure transport failures and malformed bodies).</summary>
    public int? StatusCode { get; }

    /// <summary>Upstream error body or underlying failure text, safe to surface to callers.</summary>
    public string? Detail { get; }
}
