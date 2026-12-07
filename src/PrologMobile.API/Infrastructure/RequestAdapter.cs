using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using PrologMobile.API.Exceptions;
using PrologMobile.API.Models;

namespace PrologMobile.API.Infrastructure;

/// <summary>
/// Adapts the upstream wire format to SDK types: turns a 200 response body into a
/// <see cref="RecordsPage"/>. All tolerance for irregular data lives here — the rest of the
/// SDK never sees raw JSON. A 200 with unparseable JSON is surfaced, not retried: a static
/// dataset that returns garbage once will return the same garbage again.
/// </summary>
internal static class RequestAdapter
{
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        // Upstream numbers may arrive as strings; accept both without failing the page.
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
    };

    /// <summary>
    /// Parses a 200 response body into a page. An absent "records" key is an empty page (the
    /// edge net), not a failure. Throws <see cref="InventoryApiException"/> when the body is
    /// not valid JSON.
    /// </summary>
    internal static RecordsPage Parse(string rawBody, int pageNumber)
    {
        try
        {
            var page = JsonSerializer.Deserialize<RecordsPage>(rawBody, Json)
                ?? throw new JsonException(Resources.BodyDeserializedToNull);

            // Absent "records" key → treat as an empty page (the edge net), not a failure.
            page.Records ??= [];
            return page;
        }
        catch (JsonException ex)
        {
            throw new InventoryApiException(
                string.Format(CultureInfo.InvariantCulture, Resources.MalformedJsonBody, pageNumber, Truncate(rawBody)),
                inner: ex);
        }
    }

    /// <summary>Bodies are truncated before they cross a boundary into error messages or logs.</summary>
    internal static string Truncate(string value, int max = 200)
        => value.Length <= max ? value : value[..max] + "…";
}
