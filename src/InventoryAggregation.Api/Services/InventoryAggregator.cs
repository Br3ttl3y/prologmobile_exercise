using InventoryAggregation.Api.Models;
using PrologMobile.API;
using PrologMobile.API.Models;

namespace InventoryAggregation.Api.Services;

public sealed class InventoryAggregator : IInventoryAggregator
{
    public InventorySummary Aggregate(IEnumerable<InventoryRecord> records)
    {
        var groups = new Dictionary<string, List<InventoryRecord>>(StringComparer.Ordinal);

        foreach (var record in records)
        {
            // Rule 1: zero-quantity records are not available stock and contribute nothing.
            if (record.Quantity <= 0)
                continue;

            // The upstream data is inconsistent about category casing and padding
            // ("  Home & Kitchen " vs "HOME & KITCHEN"), so we group by a normalized key.
            var key = NormalizeCategory(record.Category ?? string.Empty);
            if (!groups.TryGetValue(key, out var bucket))
                groups[key] = bucket = new List<InventoryRecord>();
            bucket.Add(record);
        }

        var categories = groups.Values
            .Select(BuildSummary)
            .OrderByDescending(c => c.TotalInventoryValue)
            .ThenBy(c => c.Category, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new InventorySummary(categories);
    }

    private static CategorySummary BuildSummary(List<InventoryRecord> records)
    {
        var totalValue = records.Aggregate(0m, (sum, r) => sum + r.Price * r.Quantity);

        // Deterministic "most recent": latest lastUpdated wins; exact ties broken by highest id.
        // The display label follows the most recently updated record's raw category string,
        // so readers see the upstream casing of the freshest data point in that group.
        var mostRecent = records
            .OrderByDescending(r => r.LastUpdated ?? DateTimeOffset.MinValue)
            .ThenByDescending(r => r.Id)
            .First();

        return new CategorySummary(
            Category: mostRecent.Category,
            TotalInventoryValue: totalValue,
            AvailableRecordCount: records.Count,
            MostRecentlyUpdated: new RecordReference(mostRecent.Id, mostRecent.Name, mostRecent.LastUpdated),
            Items: records
                .OrderByDescending(r => r.LastUpdated ?? DateTimeOffset.MinValue)
                .ThenByDescending(r => r.Id)
                .Select(r => new ItemDto(r.Id, r.Name, r.Price, r.Quantity, r.LastUpdated))
                .ToList());
    }

    /// <summary>
    /// Canonical grouping key: trimmed, internal whitespace collapsed, lower-cased.
    /// "  Home &amp; Kitchen ", "HOME &amp; KITCHEN" and "home &amp; kitchen" all map to "home &amp; kitchen".
    /// </summary>
    internal static string NormalizeCategory(string category)
        => string.Join(" ", category.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToLowerInvariant();
}
