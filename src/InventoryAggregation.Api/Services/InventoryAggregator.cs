using InventoryAggregation.Api.Models;
using PrologMobile.API;
using PrologMobile.API.Models;

namespace InventoryAggregation.Api.Services;

/// <summary>The reference <see cref="IInventoryAggregator"/>: normalization of the upstream's irregular category labels and per-category value aggregation.</summary>
public sealed class InventoryAggregator : IInventoryAggregator
{
    /// <inheritdoc />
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
        // The display label follows the most recently updated record's category — trimmed of the
        // padding the upstream is inconsistent about, with a fallback when it sent none at all.
        var mostRecent = records
            .OrderByDescending(r => r.LastUpdated ?? DateTimeOffset.MinValue)
            .ThenByDescending(r => r.Id)
            .First();

        return new CategorySummary(
            Category: DisplayLabel(mostRecent.Category),
            TotalInventoryValue: totalValue,
            AvailableRecordCount: records.Count,
            MostRecentlyUpdated: new RecordReference(mostRecent.Id, mostRecent.Name, mostRecent.LastUpdated),
            Items: records
                .OrderByDescending(r => r.LastUpdated ?? DateTimeOffset.MinValue)
                .ThenByDescending(r => r.Id)
                .Select(r => new ItemDto(r.Id, r.Name, r.Price, r.Quantity, r.LastUpdated))
                .ToList());
    }

    /// <summary>Fallback label when upstream sent no category at all (a JSON null slips past the non-nullable property).</summary>
    private const string UncategorizedLabel = "Uncategorized";

    /// <summary>
    /// Display label for a category: trimmed of the padding the upstream is inconsistent about, with
    /// a fallback for records that arrive with no category at all. Grouping still uses the normalized
    /// key — this only fixes what the reader sees, never how records are grouped.
    /// </summary>
    private static string DisplayLabel(string raw) => string.IsNullOrWhiteSpace(raw) ? UncategorizedLabel : raw.Trim();

    /// <summary>
    /// Canonical grouping key: trimmed, internal whitespace collapsed, lower-cased.
    /// "  Home &amp; Kitchen ", "HOME &amp; KITCHEN" and "home &amp; kitchen" all map to "home &amp; kitchen".
    /// </summary>
    internal static string NormalizeCategory(string category)
        => string.Join(" ", category.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToLowerInvariant();
}
