using System.Text.Json.Serialization;

namespace PrologMobile.API.Models;

/// <summary>
/// A single inventory record as returned by the upstream Inventory API.
/// These properties mirror the upstream JSON contract (see [JsonPropertyName] attributes);
/// application code should treat them as untrusted input, not as domain invariants.
/// </summary>
public sealed record InventoryRecord
{
    [JsonPropertyName("id")]
    public long Id { get; init; }

    [JsonPropertyName("name")]
    public string Name { get; init; } = string.Empty;

    /// <summary>Raw category string. Upstream casing and padding are inconsistent ("  Home &amp; Kitchen " vs "HOME &amp; KITCHEN"); normalization is the consuming application's job.</summary>
    [JsonPropertyName("category")]
    public string Category { get; init; } = string.Empty;

    [JsonPropertyName("price")]
    public decimal Price { get; init; }

    [JsonPropertyName("quantity")]
    public int Quantity { get; init; }

    /// <summary>Nullable: upstream timestamps are not guaranteed to be present or well-formed.</summary>
    [JsonPropertyName("lastUpdated")]
    public DateTimeOffset? LastUpdated { get; init; }
}
