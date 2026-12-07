using InventoryAggregation.Api.Models;
using PrologMobile.API;

namespace InventoryAggregation.Api.Services;

/// <summary>Composes the fetch (client) and aggregation steps behind a single call for the endpoint.</summary>
public interface IInventorySummaryService
{
    Task<InventorySummaryResponse> GetSummaryAsync(
        IInventoryApiClient client,
        IInventoryAggregator aggregator,
        CancellationToken cancellationToken = default);
}
