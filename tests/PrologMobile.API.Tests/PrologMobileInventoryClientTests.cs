using System.Net;
using PrologMobile.API.Configuration;
using PrologMobile.API.Exceptions;
using PrologMobile.API.Infrastructure;
using PrologMobile.API.Models;

namespace PrologMobile.API.Tests;

/// <summary>
/// Consumption-logic tests for the vendor SDK: pagination termination, de-duplication of
/// overlapping page boundaries, and the retry taxonomy — all faked at the HTTP boundary.
/// </summary>
public class PrologMobileInventoryClientTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 11, 23, 12, 0, 0, TimeSpan.Zero);

    /// <summary>Fast settings: 1 ms backoff so the retry tests run in milliseconds.</summary>
    private static InventoryApiSettings Settings(int pageSize = 25, int maxRetries = 3, int maxPages = 100) =>
        new(
            "https://upstream.test",
            "test-key",
            pageSize: pageSize,
            maxPages: maxPages,
            maxRetries: maxRetries,
            initialRetryDelayMs: 1,
            maxRetryDelayMs: 2,
            minRequestIntervalMs: 0); // tests run in milliseconds, not the production 2 s pacing

    private static PrologMobileInventoryClient Client(ScriptedHttpHandler handler, InventoryApiSettings? settings = null)
        => Client(new HttpClient(handler), settings);

    /// <summary>Accepts a preconfigured HttpClient (the timeout test needs to set the per-request timeout).</summary>
    private static PrologMobileInventoryClient Client(HttpClient http, InventoryApiSettings? settings = null)
        => new(http, settings ?? Settings());

    private static InventoryRecord Rec(long id, int quantity = 1, decimal price = 10m, DateTimeOffset? updated = null) =>
        new() { Id = id, Name = $"Item {id}", Category = "Electronics", Price = price, Quantity = quantity, LastUpdated = updated ?? BaseTime };

    private static RecordsPage Page(int? totalRecords, params InventoryRecord[] records) =>
        new() { Records = records.ToList(), TotalRecords = totalRecords };

    // -------------------------------------------------------------------------
    // Termination design
    // -------------------------------------------------------------------------

    [Fact]
    public async Task ShortPageStopsTheLoop_NoFurtherRequestsAreMade()
    {
        var handler = new ScriptedHttpHandler(
            ScriptedHttpHandler.Page(Page(null, Enumerable.Range(1, 25).Select(i => Rec(i)).ToArray())),   // full page
            ScriptedHttpHandler.Page(Page(null, Rec(26)))
        );

        var dataset = await Client(handler).FetchAllAsync();

        Assert.Equal(2, dataset.PagesFetched);
        Assert.Equal(2, handler.RequestUris.Count); // no third request was made
    }

    [Fact]
    public async Task EmptyPageIsTheEdgeNet()
    {
        var handler = new ScriptedHttpHandler(
            ScriptedHttpHandler.Page(Page(null, Enumerable.Range(1, 25).Select(i => Rec(i)).ToArray())), // full page
            ScriptedHttpHandler.Page(new RecordsPage())
        );

        var dataset = await Client(handler).FetchAllAsync();

        Assert.Equal(2, dataset.PagesFetched);
        Assert.Contains(dataset.Warnings, w => w == string.Format(Resources.EmptyPageWarning, 2));
    }

    [Fact]
    public async Task MissingRecordsKeyIsTreatedAsAnEmptyPage()
    {
        var handler = new ScriptedHttpHandler(
            ScriptedHttpHandler.Page(rawBody: "{\"totalPages\": 3}")
        );

        var dataset = await Client(handler).FetchAllAsync();

        Assert.Empty(dataset.Records);
        Assert.Contains(dataset.Warnings, w => w == string.Format(Resources.EmptyPageWarning, 1));
    }

    [Fact]
    public async Task UnderreportedTotalNoLongerStopsTheFetch()
    {
        // A full page whose envelope claims the total equals what we just collected. The claim is a
        // cross-check only — it can no longer stop the loop, so the next (short) page is still fetched.
        var handler = new ScriptedHttpHandler(
            ScriptedHttpHandler.Page(Page(totalRecords: 3, records: Enumerable.Range(1, 3).Select(i => Rec(i)).ToArray())), // full page; claims "only 3 total"
            ScriptedHttpHandler.Page(Page(null, Rec(4), Rec(5)))   // would be dropped if the claim stopped us
        );

        var dataset = await Client(handler, Settings(pageSize: 3)).FetchAllAsync();

        Assert.Equal(2, dataset.PagesFetched);           // fetched past the claimed total
        Assert.Equal(5, dataset.Records.Count);          // nothing was dropped
        Assert.Contains(dataset.Warnings, w => w == string.Format(Resources.CompletenessCheckWarning, 5, 3)); // mismatch reported afterwards
    }

    [Fact]
    public async Task MaxPagesCapIsTheLoudSafetyNet()
    {
        // An upstream that serves full pages forever: only the cap can stop us.
        var handler = new ScriptedHttpHandler(
            Enumerable.Range(0, 3).Select(i =>
                ScriptedHttpHandler.Page(Page(null, Enumerable.Range(i * 25 + 1, 25).Select(id => Rec(id)).ToArray()))).ToArray()
        );

        var dataset = await Client(handler, Settings(maxPages: 3)).FetchAllAsync();

        Assert.Equal(75, dataset.Records.Count);
        Assert.Contains(dataset.Warnings, w => w == string.Format(Resources.SafetyCapWarning, 3, 3));
    }

    // -------------------------------------------------------------------------
    // De-duplication of overlapping page boundaries
    // -------------------------------------------------------------------------

    [Fact]
    public async Task OverlappingPageBoundariesAreDeDuplicated_AndRawVsUniqueIsReported()
    {
        var page2 = new List<InventoryRecord> { Rec(25) }; // id 25 repeats from the previous page's last slot
        page2.AddRange(Enumerable.Range(26, 24).Select(i => Rec(i)));

        var handler = new ScriptedHttpHandler(
            ScriptedHttpHandler.Page(Page(null, Enumerable.Range(1, 25).Select(i => Rec(i)).ToArray())), // page 1: ids 1-25
            ScriptedHttpHandler.Page(Page(null, page2.ToArray())),                               // page 2: 25 records (id 25 + ids 26-49)
            ScriptedHttpHandler.Page(Page(null, Rec(50), Rec(51), Rec(52)))
        );

        var dataset = await Client(handler).FetchAllAsync();

        Assert.Equal(52, dataset.Records.Count);      // unique
        Assert.Equal(53, dataset.RawFetchedCount);    // raw: 25 + 25 + 3, duplicates included
        Assert.Contains(dataset.Warnings, w => w == string.Format(Resources.DuplicateIdsWarning, 1, "25"));

        // Records come back in stable id order.
        var ids = dataset.Records.Select(r => r.Id).ToList();
        Assert.Equal(ids.OrderBy(i => i), ids);
    }

    [Fact]
    public async Task DuplicateKeepsTheNewestLastUpdated()
    {
        var older = Rec(1, updated: BaseTime.AddDays(-1));
        var newer = Rec(1, updated: BaseTime);

        // pageSize 2 so page 1 (two records) is a FULL page and the loop continues to page 2.
        var handler = new ScriptedHttpHandler(
            ScriptedHttpHandler.Page(Page(null, older, Rec(2))), // full page: id 1 (older copy) + id 2
            ScriptedHttpHandler.Page(Page(null, newer))
        );

        var dataset = await Client(handler, Settings(pageSize: 2)).FetchAllAsync();

        Assert.Equal(2, dataset.Records.Count);                  // both pages were fetched; id 1 de-duplicated to one
        var record = Assert.Single(dataset.Records, r => r.Id == 1);
        Assert.Equal(BaseTime, record.LastUpdated);              // the newer copy won the merge
    }

    [Fact]
    public async Task PostLoopCompletenessCheckFlagsCountMismatches()
    {
        // Envelope claims 100 records; we only collected 24 (short page). The mismatch is reported, not hidden.
        var handler = new ScriptedHttpHandler(
            ScriptedHttpHandler.Page(Page(totalRecords: 100, records: Enumerable.Range(1, 24).Select(i => Rec(i)).ToArray()))
        );

        var dataset = await Client(handler).FetchAllAsync();

        Assert.Contains(dataset.Warnings, w => w == string.Format(Resources.CompletenessCheckWarning, 24, 100));
    }

    // -------------------------------------------------------------------------
    // Retry taxonomy: their state (retry) vs our fault (fail fast) vs caller gone (stop)
    // -------------------------------------------------------------------------

    [Fact]
    public async Task Transient500IsRetried_ThenSucceeds()
    {
        var handler = new ScriptedHttpHandler(
            ScriptedHttpHandler.Status(HttpStatusCode.InternalServerError),
            ScriptedHttpHandler.Page(Page(null, Rec(1)))
        );

        var dataset = await Client(handler).FetchAllAsync();

        Assert.Single(dataset.Records);
        Assert.Equal(2, handler.RequestUris.Count); // one retry happened
    }

    [Fact]
    public async Task RateLimitHonorsRetryAfter()
    {
        var handler = new ScriptedHttpHandler(
            ScriptedHttpHandler.RateLimitAfterSeconds(1),
            ScriptedHttpHandler.Page(Page(null, Rec(1)))
        );

        var started = DateTimeOffset.UtcNow;
        await Client(handler).FetchAllAsync();
        var elapsed = DateTimeOffset.UtcNow - started;

        Assert.True(elapsed >= TimeSpan.FromMilliseconds(900), $"Expected ~1 s Retry-After wait, got {elapsed.TotalMilliseconds} ms.");
    }

    [Fact]
    public async Task Permanent4xxFailsFast_WithoutRetry()
    {
        var handler = new ScriptedHttpHandler(ScriptedHttpHandler.Status(HttpStatusCode.BadRequest));

        var ex = await Assert.ThrowsAsync<InventoryApiException>(() => Client(handler).FetchAllAsync());

        Assert.Equal(400, ex.StatusCode);
        Assert.Single(handler.RequestUris); // no retry for a permanent failure
    }

    [Fact]
    public async Task MalformedJsonOn200ThrowsATypedException()
    {
        var handler = new ScriptedHttpHandler(ScriptedHttpHandler.Page(rawBody: "this is not json"));

        var ex = await Assert.ThrowsAsync<InventoryApiException>(() => Client(handler).FetchAllAsync());

        Assert.Null(ex.StatusCode); // no status involved — the body itself was the problem
        Assert.Equal(string.Format(Resources.MalformedJsonBody, 1, "this is not json"), ex.Message);
    }

    [Fact]
    public async Task TransportFailuresAreRetried_ThenSurfaceWithTheLastFailure()
    {
        var handler = new ScriptedHttpHandler(
            ScriptedHttpHandler.TransportFailure(),
            ScriptedHttpHandler.TransportFailure(),
            ScriptedHttpHandler.TransportFailure(),
            ScriptedHttpHandler.TransportFailure()
        );

        var ex = await Assert.ThrowsAsync<InventoryApiException>(() => Client(handler).FetchAllAsync());

        Assert.Null(ex.StatusCode);
        Assert.NotNull(ex.InnerException);
        Assert.Equal(4, handler.RequestUris.Count);
    }

    [Fact]
    public async Task CancellationPropagates_ItIsNotAnUpstreamFailure()
    {
        var handler = new ScriptedHttpHandler(ScriptedHttpHandler.Page(Page(null, Rec(1))));
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAsync<OperationCanceledException>(() => Client(handler).FetchAllAsync(cts.Token));
    }

    // -------------------------------------------------------------------------
    // Contract details
    // -------------------------------------------------------------------------

    [Fact]
    public async Task ApiKeyRidesInTheHeader_OnEveryRequest()
    {
        var handler = new ScriptedHttpHandler(ScriptedHttpHandler.Page(Page(null, Rec(1))));

        await Client(handler).FetchAllAsync();

        Assert.True(handler.LastRequest!.Headers.TryGetValues("x-api-key", out var values));
        Assert.Equal("test-key", values.First());
    }

    [Fact]
    public void SettingsRejectAnEmptyApiKey()
    {
        var ex = Assert.Throws<InventoryApiSettingsException>(() => new InventoryApiSettings(
            "https://upstream.test", string.Empty));
        Assert.Equal(Resources.SettingsApiKeyRequired, ex.Message);
    }

    [Fact]
    public void SettingsRejectAPageSizeOutsideTheUpstreamLimit()
    {
        Assert.Throws<InventoryApiSettingsException>(() => new InventoryApiSettings("https://upstream.test", "test-key", pageSize: 26));
        Assert.Throws<InventoryApiSettingsException>(() => new InventoryApiSettings("https://upstream.test", "test-key", pageSize: 0));
    }

    // -------------------------------------------------------------------------
    // Resilience: Retry-After date form, backoff fallback, proactive pacing, timeouts
    // -------------------------------------------------------------------------

    [Fact]
    public async Task RateLimitHonorsTheDateFormOfRetryAfter_CappedAtMaxRetryAfterMs()
    {
        var handler = new ScriptedHttpHandler(
            ScriptedHttpHandler.RateLimitAfterDate(DateTimeOffset.UtcNow.AddSeconds(60)), // asks for a 60 s wait...
            ScriptedHttpHandler.Page(Page(null, Rec(1)))
        );

        // ...but the cap is 500 ms: a lying header cannot hang the client.
        var settings = new InventoryApiSettings("https://upstream.test", "test-key", maxRetries: 3,
            initialRetryDelayMs: 1, maxRetryDelayMs: 2, maxRetryAfterMs: 500, minRequestIntervalMs: 0);

        var started = Environment.TickCount64;
        await Client(new HttpClient(handler), settings).FetchAllAsync();
        var elapsedMs = Environment.TickCount64 - started;

        Assert.InRange(elapsedMs, 200L, 10_000L); // waited ~500 ms (the cap) — not 60 s
    }

    [Fact]
    public async Task RateLimitWithoutRetryAfterFallsBackToBackoff()
    {
        var handler = new ScriptedHttpHandler(
            ScriptedHttpHandler.Status(HttpStatusCode.TooManyRequests), // 429 with no Retry-After header
            ScriptedHttpHandler.Page(Page(null, Rec(1)))
        );

        var dataset = await Client(handler).FetchAllAsync(); // Settings() has 1 ms backoff — milliseconds, not minutes

        Assert.Single(dataset.Records);
        Assert.Equal(2, handler.RequestUris.Count); // retried via the exponential-backoff path
    }

    [Fact]
    public async Task RequestsArePacedAtTheConfiguredInterval()
    {
        // Proactive pacing: with a 300 ms minimum interval, the second request cannot leave before ~300 ms.
        var settings = new InventoryApiSettings("https://upstream.test", "test-key", pageSize: 2, minRequestIntervalMs: 300);
        var handler = new ScriptedHttpHandler(
            ScriptedHttpHandler.Page(Page(null, Rec(1), Rec(2))), // full page (pageSize 2) → fetch continues
            ScriptedHttpHandler.Page(Page(null, Rec(3)))          // short page → stops the loop
        );

        var started = Environment.TickCount64;
        await Client(new HttpClient(handler), settings).FetchAllAsync();
        var elapsedMs = Environment.TickCount64 - started;

        Assert.True(elapsedMs >= 200, $"Expected ~300 ms of pacing before the second request, got {elapsedMs} ms.");
    }

    [Fact]
    public async Task TimeoutsAreRetriedThenSurfaceAsAnInventoryApiException()
    {
        // The upstream never answers within the per-request timeout: every attempt times out, and after
        // MaxRetries retries the failure surfaces as a typed exception (GET is idempotent — retrying was safe).
        var handler = new ScriptedHttpHandler(
            ScriptedHttpHandler.DelayedPage(TimeSpan.FromMilliseconds(600), Page(null, Rec(1))),
            ScriptedHttpHandler.DelayedPage(TimeSpan.FromMilliseconds(600), Page(null, Rec(1))),
            ScriptedHttpHandler.DelayedPage(TimeSpan.FromMilliseconds(600), Page(null, Rec(1))),
            ScriptedHttpHandler.DelayedPage(TimeSpan.FromMilliseconds(600), Page(null, Rec(1)))
        );

        var http = new HttpClient(handler) { Timeout = TimeSpan.FromMilliseconds(300) };
        var ex = await Assert.ThrowsAsync<InventoryApiException>(() => Client(http).FetchAllAsync());

        Assert.Null(ex.StatusCode); // timeout — no HTTP status involved
        Assert.Equal(4, handler.RequestUris.Count); // initial attempt + 3 retries
    }

    // -------------------------------------------------------------------------
    // De-duplication of id-less (unkeyed) records across overlapping pages
    // -------------------------------------------------------------------------

    private static InventoryRecord Unkeyed() => new()
    {
        Name = "Mystery Item", Category = "Electronics", Price = 5m, Quantity = 2, LastUpdated = BaseTime
    };

    [Fact]
    public async Task UnkeyedRecordsAreDeDuplicatedByContentAcrossOverlappingPages()
    {
        // The same id-less record (distinct instances, identical content) sits at the edge of two overlapping pages:
        // it must be counted once.
        var handler = new ScriptedHttpHandler(
            ScriptedHttpHandler.Page(Page(null, Unkeyed(), Rec(1), Rec(2))), // full page (pageSize 3) → continue
            ScriptedHttpHandler.Page(Page(null, Unkeyed(), Rec(3)))          // overlapping edge: the same record again
        );

        var dataset = await Client(handler, Settings(pageSize: 3)).FetchAllAsync();

        Assert.Equal(4, dataset.Records.Count);   // unkeyed + ids 1, 2, 3 — one copy of the id-less record
        Assert.Equal(5, dataset.RawFetchedCount); // raw: 3 + 2, duplicate included
        Assert.Contains(dataset.Warnings, w => w == string.Format(Resources.UnkeyedDedupWarning, 1));
    }

    [Fact]
    public async Task UnkeyedRecordsWithDifferentContentAreAllKept()
    {
        // Two id-less records that differ in content are NOT duplicates — both must survive.
        var copyA = new InventoryRecord { Name = "Mystery Item A", Category = "Electronics", Price = 5m, Quantity = 1, LastUpdated = BaseTime };
        var copyB = new InventoryRecord { Name = "Mystery Item B", Category = "Electronics", Price = 9m, Quantity = 3, LastUpdated = BaseTime };

        var handler = new ScriptedHttpHandler(
            ScriptedHttpHandler.Page(Page(null, copyA, copyB)) // short page → stops the loop
        );

        var dataset = await Client(handler).FetchAllAsync();

        Assert.Equal(2, dataset.Records.Count);
    }
}
