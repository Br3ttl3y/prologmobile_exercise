namespace InventoryAggregation.Api.Models;

/// <summary>Aggregated inventory for a single category.</summary>
public sealed record CategorySummary(
    string Category,
    decimal TotalInventoryValue,
    int AvailableRecordCount,
    RecordReference MostRecentlyUpdated,
    IReadOnlyList<ItemDto> Items);

/// <summary>Compact reference to the most recently updated record in a category.</summary>
public sealed record RecordReference(long Id, string Name, DateTimeOffset? LastUpdated);

/// <summary>An individual available (quantity &gt; 0) record within a category.</summary>
public sealed record ItemDto(long Id, string Name, decimal Price, int Quantity, DateTimeOffset? LastUpdated);

/// <summary>The full aggregated result for all categories.</summary>
public sealed record InventorySummary(IReadOnlyList<CategorySummary> Categories);

/// <summary>
/// The HTTP response body. In addition to the per-category aggregation it carries a small
/// amount of dataset metadata so callers can see how complete the upstream data was.
/// See README ("Response shape") for the rationale.
/// </summary>
public sealed record InventorySummaryResponse(
    DateTimeOffset GeneratedAt,
    int RecordsFetchedRaw,
    int UniqueRecords,
    int? UpstreamReportedTotal,
    IReadOnlyList<string> Warnings,
    IReadOnlyList<CategorySummary> Categories);
