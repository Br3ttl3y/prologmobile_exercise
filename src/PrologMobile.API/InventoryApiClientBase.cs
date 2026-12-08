using PrologMobile.API.Configuration;
using PrologMobile.API.Infrastructure;
using PrologMobile.API.Models;
namespace PrologMobile.API;

/// <summary>
/// The method template for pulling a full dataset from a paginated upstream. The skeleton in
/// <see cref="FetchAllAsync"/> is fixed; each distributed-systems concern is one overridable
/// step, so the handling of every concern is visible in exactly one place:
///
///   CreatePageRequest  — contract:      how the upstream is addressed (url, headers)
///   SendWithRetryAsync — resilience:    which failures are retried, with what backoff
///   ParsePage          — adaptation:    wire format → SDK types, tolerance for irregular data
///   MergeRecords       — consistency:   de-duplication across overlapping page boundaries
///   HasMorePages       — termination:   the stop conditions the upstream can influence
///   VerifyCompleteness — trust:         the stops and checks it cannot (safety cap, completeness)
///
/// A different provider with the same shape plugs in by subclassing and overriding steps —
/// without touching the skeleton.
/// </summary>
public abstract class InventoryApiClientBase : IInventoryApiClient
{
    /// <summary>The HTTP transport used to reach upstream. Host-owned (e.g. via AddHttpClient) so timeouts and handlers are configured at the composition root.</summary>
    protected HttpClient Http { get; }

    /// <summary>Validated configuration for this client instance.</summary>
    protected InventoryApiSettings Settings { get; }

    /// <summary>Initializes the template with its transport and validated settings. Protected: this class is an extension base, not instantiated directly.</summary>
    protected InventoryApiClientBase(HttpClient http, InventoryApiSettings settings)
    {
        Http = http;
        Settings = settings;
    }

    /// <inheritdoc />
    public async Task<InventoryDataset> FetchAllAsync(CancellationToken cancellationToken = default)
    {
        var state = new InventoryDatasetBuilder();
        var stoppedByCondition = false;
        var pageNumber = 1;

        // do-while: page one is always attempted, even if everything says "there is nothing".
        do
        {
            cancellationToken.ThrowIfCancellationRequested();

            Func<HttpRequestMessage> createRequest = CreatePageRequest(pageNumber);
            var body = await SendWithRetryAsync(createRequest, pageNumber, cancellationToken);
            var page = ParsePage(body, pageNumber);

            state.NoteFetchedPage(page);
            MergeRecords(state, page, pageNumber);

            if (!HasMorePages(state, page, pageNumber))
            {
                stoppedByCondition = true;
                break;
            }

            pageNumber++;
        } while (pageNumber <= Settings.MaxPages);

        // Exited without a condition stop: the safety cap fired — the one stop the upstream cannot influence.
        VerifyCompleteness(state, reachedSafetyCap: !stoppedByCondition);
        return state.Build();
    }

    /// <summary>Contract: returns a factory that produces one fresh request per attempt — HttpClient forbids resending the same message instance.</summary>
    protected abstract Func<HttpRequestMessage> CreatePageRequest(int pageNumber);

    /// <summary>Resilience: sends a page request with the retry policy (fresh message per attempt); returns the raw 200 body.</summary>
    protected abstract Task<string> SendWithRetryAsync(Func<HttpRequestMessage> createRequest, int pageNumber, CancellationToken cancellationToken);

    /// <summary>Adaptation: parses a raw 200 body into a page.</summary>
    protected abstract RecordsPage ParsePage(string rawBody, int pageNumber);

    /// <summary>Consistency: folds one fetched page into the dataset (de-duplication).</summary>
    protected abstract void MergeRecords(InventoryDatasetBuilder state, RecordsPage page, int pageNumber);

    /// <summary>Termination: whether another page should be attempted.</summary>
    protected abstract bool HasMorePages(InventoryDatasetBuilder state, RecordsPage currentPage, int pageNumber);

    /// <summary>Trust: post-loop checks — safety cap notice, completeness against the upstream's claim, duplicate report.</summary>
    protected abstract void VerifyCompleteness(InventoryDatasetBuilder state, bool reachedSafetyCap);
}
