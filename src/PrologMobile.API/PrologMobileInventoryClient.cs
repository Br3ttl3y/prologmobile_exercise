using System.Globalization;
using System.Net;
using PrologMobile.API.Configuration;
using PrologMobile.API.Exceptions;
using PrologMobile.API.Infrastructure;
using PrologMobile.API.Models;

namespace PrologMobile.API;

/// <summary>
/// Client for the upstream PrologMobile Inventory API. Encapsulates every quirk of that API:
/// offset pagination with overlapping page boundaries, a rate limit (5 req / 10 s), an
/// untrusted pagination envelope, and inconsistent data quality.
///
/// The fetch itself follows the method template in <see cref="InventoryApiClientBase"/>;
/// this class supplies each concern for THIS upstream:
///   contract    — GET api/records?page=N&amp;pageSize=M with the x-api-key header
///   resilience  — retry 429 / 5xx / transport failures (exponential backoff + jitter, honors Retry-After)
///   adaptation  — <see cref="RequestAdapter"/>
///   consistency — de-duplication across overlapping page boundaries by id
///   termination — short page / empty page / unique count reaching the upstream's claim
///   trust       — MaxPages safety cap + completeness cross-check (their totals are never consumed blindly)
/// </summary>
public sealed class PrologMobileInventoryClient : InventoryApiClientBase
{
    private readonly Uri _baseUri;

    public PrologMobileInventoryClient(HttpClient http, InventoryApiSettings settings)
        : base(http, settings)
    {
        // Settings guarantees BaseUrl is an absolute http(s) URI — validated at initialization.
        _baseUri = new Uri(settings.BaseUrl);
    }

    // ------------------------------------------------------------------
    // Contract: how the upstream is addressed
    // ------------------------------------------------------------------

    protected override Func<HttpRequestMessage> CreatePageRequest(int pageNumber)
    {
        var url = new Uri(_baseUri, $"api/records?page={pageNumber}&pageSize={Settings.PageSize}");

        // A fresh message per attempt: HttpClient forbids resending the same request instance.
        return () =>
        {
            var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.TryAddWithoutValidation("x-api-key", Settings.ApiKey);
            return request;
        };
    }

    // ------------------------------------------------------------------
    // Resilience: the retry policy
    // ------------------------------------------------------------------

    /// <summary>
    /// Sends a page request with the retry taxonomy:
    ///   - 429 / 5xx: their state (overloaded or broken right now) → back off and retry,
    ///     honoring Retry-After when offered;
    ///   - transport failure / timeout: unknown state, but this is a GET and GETs are
    ///     idempotent → repeating is safe;
    ///   - other 4xx: our request is the problem — same bytes in, same answer out → fail fast.
    /// Cancellation is never retried — it propagates.
    /// </summary>
    protected override async Task<string> SendWithRetryAsync(
        Func<HttpRequestMessage> createRequest, int pageNumber, CancellationToken cancellationToken)
    {
        Exception? lastFailure = null;
        TimeSpan? forcedDelay = null;
        var attempt = 0;

        // do-while: the first attempt always happens; retries are bounded by MaxRetries.
        do
        {
            if (attempt > 0)
            {
                // Cancellation during backoff propagates: caller-gone is not an upstream failure.
                await Task.Delay(forcedDelay ?? ComputeBackoff(attempt - 1), cancellationToken);
                forcedDelay = null;
            }

            HttpResponseMessage response;
            try
            {
                using var request = createRequest();
                response = await Http.SendAsync(request, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (HttpRequestException ex)
            {
                // Transport failure: the server is not accepting connections right now. Retry.
                lastFailure = ex;
                attempt++;
                continue;
            }
            catch (TaskCanceledException ex)
            {
                // Timeout: unknown state — but this is a GET, and GETs are idempotent, so repeating is safe. Retry.
                lastFailure = new TimeoutException(
                    string.Format(CultureInfo.InvariantCulture, Resources.RequestTimedOut, pageNumber), ex);
                attempt++;
                continue;
            }

            using (response)
            {
                if (response.StatusCode == HttpStatusCode.OK)
                    return await response.Content.ReadAsStringAsync(cancellationToken);

                var status = response.StatusCode;
                if (status == HttpStatusCode.TooManyRequests || status >= HttpStatusCode.InternalServerError)
                {
                    // Their state: overloaded or broken right now. Retry — and honor their pace when offered.
                    lastFailure = new InventoryApiException(
                        string.Format(CultureInfo.InvariantCulture, Resources.UpstreamReturnedStatus, status.ToString(), pageNumber),
                        (int)status);

                    if (response.Headers.RetryAfter?.Delta is TimeSpan delta && delta > TimeSpan.Zero)
                        forcedDelay = TimeSpan.FromMilliseconds(Math.Min(delta.TotalMilliseconds, Settings.MaxRetryAfterMs));

                    attempt++;
                    continue;
                }

                // Other 4xx: our request is the problem. Same bytes in, same answer out — fail fast.
                var body = await response.Content.ReadAsStringAsync(cancellationToken);
                throw new InventoryApiException(
                    string.Format(CultureInfo.InvariantCulture, Resources.UpstreamReturnedStatus, status.ToString(), pageNumber),
                    (int)status,
                    RequestAdapter.Truncate(body));
            }
        } while (attempt <= Settings.MaxRetries);

        throw new InventoryApiException(
            string.Format(CultureInfo.InvariantCulture, Resources.RetriesExhausted, pageNumber, Settings.MaxRetries + 1, lastFailure?.Message),
            inner: lastFailure);
    }

    // ------------------------------------------------------------------
    // Adaptation: wire format → SDK types
    // ------------------------------------------------------------------

    protected override RecordsPage ParsePage(string rawBody, int pageNumber)
        => RequestAdapter.Parse(rawBody, pageNumber);

    // ------------------------------------------------------------------
    // Consistency: de-duplication across overlapping page boundaries
    // ------------------------------------------------------------------

    /// <summary>
    /// Idempotent ingestion: page boundaries overlap, so ids repeat. Deterministic merge rule:
    /// newest lastUpdated wins; a missing timestamp loses to a present one; both missing →
    /// first-seen wins.
    /// </summary>
    protected override void MergeRecords(InventoryDatasetBuilder state, RecordsPage page, int pageNumber)
    {
        foreach (var record in page.Records)
        {
            if (record.Id <= 0)
            {
                state.UnkeyedRecords.Add(record);
                continue;
            }

            if (state.KeyedRecords.TryGetValue(record.Id, out var existing))
            {
                state.NoteDuplicate(record.Id);
                if (PreferNewer(record, existing))
                    state.KeyedRecords[record.Id] = record;
            }
            else
            {
                state.KeyedRecords[record.Id] = record;
            }
        }
    }

    /// <summary>A duplicate wins only if it has a timestamp and the existing record doesn't, or its timestamp is newer.</summary>
    private static bool PreferNewer(InventoryRecord candidate, InventoryRecord existing)
        => candidate.LastUpdated is not null &&
           (existing.LastUpdated is null || candidate.LastUpdated > existing.LastUpdated);

    // ------------------------------------------------------------------
    // Termination: the stop conditions the upstream can influence
    // ------------------------------------------------------------------

    /// <summary>
    /// The loop stops on the first of:
    ///   1. an empty page (also covers out-of-range pages) — edge net for exact-multiple totals
    ///   2. our unique count reaching their reported total — cross-check, not blind trust
    ///   3. a short page (fewer records than requested) — primary stop: this was the last page
    /// </summary>
    protected override bool HasMorePages(InventoryDatasetBuilder state, RecordsPage currentPage, int pageNumber)
    {
        // Stop 1: empty page — the well is dry.
        if (currentPage.Records.Count == 0)
        {
            state.Warnings.Add(string.Format(CultureInfo.InvariantCulture, Resources.EmptyPageWarning, pageNumber));
            return false;
        }

        // Stop 2: cross-check — our own unique count reached their reported total.
        if (state.ReportedTotalRecords is int claimed && state.UniqueCount >= claimed)
        {
            state.Warnings.Add(string.Format(CultureInfo.InvariantCulture, Resources.ReportedTotalReachedWarning, claimed, pageNumber));
            return false;
        }

        // Stop 3: short page — fewer records than requested, so this was the last page.
        return currentPage.Records.Count >= Settings.PageSize;
    }

    // ------------------------------------------------------------------
    // Trust: the stops and checks the upstream cannot influence
    // ------------------------------------------------------------------

    /// <summary>
    /// Post-loop verification: a safety-cap notice when no other stop condition fired, a
    /// completeness check of their claim against our own count (never consumed blindly), and
    /// the duplicate report.
    /// </summary>
    protected override void VerifyCompleteness(InventoryDatasetBuilder state, bool reachedSafetyCap)
    {
        if (reachedSafetyCap)
            state.Warnings.Add(string.Format(CultureInfo.InvariantCulture, Resources.SafetyCapWarning, Settings.MaxPages, state.PagesFetched));

        if (state.ReportedTotalRecords is int claimedTotal && state.UniqueCount != claimedTotal)
            state.Warnings.Add(string.Format(CultureInfo.InvariantCulture, Resources.CompletenessCheckWarning, state.UniqueCount, claimedTotal));

        if (state.DuplicateIds.Count > 0)
        {
            var sample = string.Join(", ", state.DuplicateIds.Take(DuplicateSampleSize));
            if (state.DuplicateIds.Count > DuplicateSampleSize)
                sample += "…";

            state.Warnings.Add(string.Format(CultureInfo.InvariantCulture, Resources.DuplicateIdsWarning, state.DuplicateIds.Count, sample));
        }
    }

    // ------------------------------------------------------------------
    // Backoff
    // ------------------------------------------------------------------

    /// <summary>
    /// Exponential backoff with jitter: the base doubles per attempt (capped at MaxRetryDelayMs),
    /// plus additive jitter of up to 1/<see cref="JitterDivisor"/> (25%) so synchronized clients
    /// don't retry the upstream in lockstep.
    /// </summary>
    private TimeSpan ComputeBackoff(int retryIndex)
    {
        var baseDelay = Settings.InitialRetryDelayMs * (1 << Math.Min(retryIndex, MaxBackoffDoublings));
        var capped = Math.Min(baseDelay, Settings.MaxRetryDelayMs);
        // capped ≥ 1 is guaranteed by InventoryApiSettings validation, so the Next range is always valid.
        var jitter = Random.Shared.Next(0, capped / JitterDivisor + 1);
        return TimeSpan.FromMilliseconds(capped + jitter);
    }

    /// <summary>
    /// Upper bound on doublings: 2^6 × InitialRetryDelayMs already reaches MaxRetryDelayMs for any
    /// sane settings — and capping the shift keeps the intermediate product from overflowing int.
    /// </summary>
    private const int MaxBackoffDoublings = 6;

    /// <summary>Jitter divisor: the random spread adds up to 1/4 (25%) of the capped delay.</summary>
    private const int JitterDivisor = 4;

    /// <summary>How many duplicate ids to quote in a warning before eliding with "…".</summary>
    private const int DuplicateSampleSize = 10;
}
