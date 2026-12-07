using InventoryAggregation.Api.Models;
using InventoryAggregation.Api.Services;
using PrologMobile.API;
using PrologMobile.API.Models;

namespace InventoryAggregation.Tests;

/// <summary>Data-model operation tests: the pure transformation from raw records to per-category summaries.</summary>
public class AggregatorTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 11, 23, 12, 0, 0, TimeSpan.Zero);

    private static InventoryRecord Rec(long id, string category, int quantity, decimal price, DateTimeOffset? updated = null) =>
        new() { Id = id, Name = $"Item {id}", Category = category, Price = price, Quantity = quantity, LastUpdated = updated };

    [Fact]
    public void CasingAndPaddingVariantsGroupIntoOneCategory_ValueIsSummed()
    {
        var aggregator = new InventoryAggregator();

        var summary = aggregator.Aggregate(new[]
        {
            Rec(1, "  home & kitchen ", quantity: 2, price: 10m, updated: BaseTime.AddDays(-1)),
            Rec(2, "HOME & KITCHEN", quantity: 3, price: 5m, updated: BaseTime), // freshest → display label + MostRecentlyUpdated
            Rec(3, "home & kitchen", quantity: 0, price: 999m),                 // zero quantity → excluded entirely
        });

        var category = Assert.Single(summary.Categories);
        Assert.Equal("HOME & KITCHEN", category.Category);          // label follows the most recent record's raw string
        Assert.Equal(35m, category.TotalInventoryValue);            // 2×10 + 3×5; the zero-quantity record contributes nothing
        Assert.Equal(2, category.AvailableRecordCount);
        Assert.Equal(2, category.MostRecentlyUpdated.Id);           // newest lastUpdated wins
    }

    [Fact]
    public void CategoriesAreSortedByTotalValueDescending()
    {
        var aggregator = new InventoryAggregator();

        var summary = aggregator.Aggregate(new[]
        {
            Rec(1, "toys", quantity: 1, price: 50m),
            Rec(2, "electronics", quantity: 2, price: 60m), // 120 > 50 → first
        });

        Assert.Equal(new[] { "electronics", "toys" }, summary.Categories.Select(c => c.Category));
    }

    [Fact]
    public void ZeroAndNegativeQuantityRecordsAreExcluded()
    {
        var aggregator = new InventoryAggregator();

        var summary = aggregator.Aggregate(new[]
        {
            Rec(1, "outdoor", quantity: 0, price: 100m),
            Rec(2, "outdoor", quantity: -3, price: 100m),
        });

        Assert.Empty(summary.Categories); // a category with no available stock does not appear at all
    }

    [Fact]
    public void ItemsAreOrderedNewestFirst_WithIdTieBreak()
    {
        var aggregator = new InventoryAggregator();

        var summary = aggregator.Aggregate(new[]
        {
            Rec(1, "toys", quantity: 1, price: 1m, updated: BaseTime),
            Rec(2, "toys", quantity: 1, price: 1m, updated: BaseTime.AddDays(-1)),
            Rec(3, "toys", quantity: 1, price: 1m, updated: null), // missing timestamp sorts last
        });

        var items = Assert.Single(summary.Categories).Items;
        Assert.Equal(new long[] { 1, 2, 3 }, items.Select(i => i.Id));
    }

    [Fact]
    public void EmptyInputYieldsAnEmptySummary()
    {
        Assert.Empty(new InventoryAggregator().Aggregate(Array.Empty<InventoryRecord>()).Categories);
    }
}
