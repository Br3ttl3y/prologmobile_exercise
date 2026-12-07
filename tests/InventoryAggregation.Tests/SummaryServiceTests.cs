using InventoryAggregation.Api.Services;
using PrologMobile.API;
using PrologMobile.API.Exceptions;
using PrologMobile.API.Models;

namespace InventoryAggregation.Tests;

/// <summary>Tests the composition step: fetch (faked at the client boundary) + aggregation → response.</summary>
public class SummaryServiceTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 11, 23, 12, 0, 0, TimeSpan.Zero);

    /// <summary>Fakes the vendor SDK at its contract boundary — no HTTP involved.</summary>
    private sealed class FakeInventoryApiClient(InventoryDataset? dataset, Exception? error) : IInventoryApiClient
    {
        public Task<InventoryDataset> FetchAllAsync(CancellationToken cancellationToken = default)
        {
            if (error is not null) return Task.FromException<InventoryDataset>(error);

            var result = dataset ?? new InventoryDataset(Array.Empty<InventoryRecord>(), 0, null, 0, Array.Empty<string>());
            return cancellationToken.IsCancellationRequested ? Task.FromCanceled<InventoryDataset>(cancellationToken) : Task.FromResult(result);
        }
    }

    [Fact]
    public async Task ResponseCarriesCompletenessMetadataAndAggregatedCategories()
    {
        var dataset = new InventoryDataset(
            Records: new[] { new InventoryRecord { Id = 1, Name = "Widget", Category = "toys", Price = 5m, Quantity = 2 } },
            RawFetchedCount: 3,           // raw includes the duplicate
            ReportedTotalRecords: 157,    // upstream's claim
            PagesFetched: 2,
            Warnings: new[] { "Upstream returned 1 duplicate id(s) across page boundaries (42); kept the most recent lastUpdated for each." });

        var response = await new InventorySummaryService()
            .GetSummaryAsync(new FakeInventoryApiClient(dataset, null), new InventoryAggregator());

        Assert.Equal(3, response.RecordsFetchedRaw);
        Assert.Equal(1, response.UniqueRecords);
        Assert.Equal(157, response.UpstreamReportedTotal);
        Assert.Single(response.Warnings);
        Assert.Single(response.Categories);
        Assert.Equal(10m, response.Categories[0].TotalInventoryValue); // 2 × 5
    }

    [Fact]
    public async Task ClientFailuresPropagateToTheCaller_WhereTheyBecomeA502()
    {
        var failure = new InventoryApiException("Upstream did not deliver page 3 after 4 attempt(s).");

        Assert.Same(
            failure,
            await Assert.ThrowsAsync<InventoryApiException>(
                () => new InventorySummaryService().GetSummaryAsync(new FakeInventoryApiClient(null, failure), new InventoryAggregator())));
    }

    [Fact]
    public async Task CancellationIsForwardedToTheClient()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel(); // pre-cancelled: a well-behaved client surfaces this instead of returning data

        // The point is that the token flows through to FetchAllAsync and comes back out as cancellation — not swallowed.
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => new InventorySummaryService().GetSummaryAsync(new FakeInventoryApiClient(null, null), new InventoryAggregator(), cts.Token));
    }
}
