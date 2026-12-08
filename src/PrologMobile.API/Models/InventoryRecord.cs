using System.Text.Json.Serialization;

namespace PrologMobile.API.Models;

/// <summary>
/// A single inventory record as returned by the upstream Inventory API.
/// These properties mirror the upstream JSON contract (see [JsonPropertyName] attributes);
/// application code should treat them as untrusted input, not as domain invariants.
/// </summary>
public sealed record InventoryRecord
{
    /// <summary>Upstream record id. Zero or negative means the upstream omitted a usable one; such records are de-duplicated by content instead.</summary>
    [JsonPropertyName("id")]
    public long Id { get; init; }

    /// <summary>Product name as reported upstream (untrusted input).</summary>
    [JsonPropertyName("name")]
    public string Name { get; init; } = string.Empty;

    /// <summary>Raw category string. Upstream casing and padding are inconsistent ("  Home &amp; Kitchen " vs "HOME &amp; KITCHEN"); normalization is the consuming application's job.</summary>
    [JsonPropertyName("category")]
    public string Category { get; init; } = string.Empty;

    /// <summary>Unit price as reported upstream (untrusted input).</summary>
    [JsonPropertyName("price")]
    public decimal Price { get; init; }

    /// <summary>On-hand quantity as reported upstream. Zero or negative means not available stock.</summary>
    [JsonPropertyName("quantity")]
    public int Quantity { get; init; }

    /// <summary>Nullable: upstream timestamps are not guaranteed to be present or well-formed.</summary>
    [JsonPropertyName("lastUpdated")]
    public DateTimeOffset? LastUpdated { get; init; }
}
