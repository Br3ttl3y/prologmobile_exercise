using InventoryAggregation.Api.Models;
using PrologMobile.API;
using PrologMobile.API.Models;

namespace InventoryAggregation.Api.Services;

/// <summary>
/// Composes the fetch (client) and aggregation steps behind a single call for the endpoint.
/// Stateless by design: both collaborators are per-call inputs — they travel with the request
/// instead of living on the instance, so nothing is shared and nothing can leak between calls.
/// </summary>
public sealed class InventorySummaryService : IInventorySummaryService
{
    /// <summary>Fetches the full dataset through <paramref name="client"/> and aggregates it with <paramref name="aggregator"/> — the self-contained path. The endpoint normally uses <see cref="BuildResponse"/> so concurrent callers share one in-flight fetch.</summary>
    public async Task<InventorySummaryResponse> GetSummaryAsync(
        IInventoryApiClient client,
        IInventoryAggregator aggregator,
        CancellationToken cancellationToken = default)
    {
        var dataset = await client.FetchAllAsync(cancellationToken);
        return BuildResponse(dataset, aggregator);
    }

    /// <summary>Aggregates an already-fetched dataset into the response (the endpoint fetches through a shared in-flight run).</summary>
    public InventorySummaryResponse BuildResponse(InventoryDataset dataset, IInventoryAggregator aggregator)
    {
        var summary = aggregator.Aggregate(dataset.Records);

        return new InventorySummaryResponse(
            GeneratedAt: DateTimeOffset.UtcNow,
            RecordsFetchedRaw: dataset.RawFetchedCount,
            UniqueRecords: dataset.Records.Count,
            UpstreamReportedTotal: dataset.ReportedTotalRecords,
            Warnings: dataset.Warnings,
            Categories: summary.Categories);
    }
}
