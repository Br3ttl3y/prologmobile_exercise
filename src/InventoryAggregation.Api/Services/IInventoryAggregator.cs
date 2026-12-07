using InventoryAggregation.Api.Models;
using PrologMobile.API;
using PrologMobile.API.Models;

namespace InventoryAggregation.Api.Services;

/// <summary>
/// Pure transformation from raw inventory records to per-category summaries.
/// No HTTP, no I/O: fully unit-testable in isolation.
/// </summary>
public interface IInventoryAggregator
{
    InventorySummary Aggregate(IEnumerable<InventoryRecord> records);
}
