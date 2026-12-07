using InventoryAggregation.Api.Models;
using PrologMobile.API;
using PrologMobile.API.Models;

namespace InventoryAggregation.Api.Services;

/// <summary>Composes the fetch (client) and aggregation steps behind a single call for the endpoint.</summary>
public interface IInventorySummaryService
{
    Task<InventorySummaryResponse> GetSummaryAsync(
        IInventoryApiClient client,
        IInventoryAggregator aggregator,
        CancellationToken cancellationToken = default);

    /// <summary>Aggregates an already-fetched dataset into the response (the endpoint fetches through a shared in-flight run).</summary>
    InventorySummaryResponse BuildResponse(InventoryDataset dataset, IInventoryAggregator aggregator);
}
