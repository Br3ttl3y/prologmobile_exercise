# PrologMobile Inventory Aggregation

An ASP.NET Core Web API that fetches **all** records from a paginated upstream inventory API,
de-duplicates them, and aggregates total inventory value by category behind one endpoint:

```
GET /api/inventory/summary
```

## Solution layout

| Project | Role | Fakes at this wall in tests |
|---|---|---|
| `src/PrologMobile.API` | Vendor SDK: the HTTP client + dataset model. Knows about pagination, rate limits and retries — nothing else. | `ScriptedHttpHandler` (raw HTTP) |
| `src/InventoryAggregation.Api` | The app: options, aggregation, endpoint. Owns the business transformations on irregular upstream data. | `IInventoryApiClient` + a local `HttpListener` for one end-to-end test |

Dependency direction is one-way: app → SDK.

## Building and testing

```
dotnet build InventoryAggregation.sln
dotnet test  InventoryAggregation.sln
```

## Configuring the API key

The app reads its configuration from the `InventoryApi` section — via `appsettings.json`,
environment variables (prefix `InventoryApi__`), user secrets, or any other config provider. The
key is required; set it locally and never commit a real one.

### Running locally

**User secrets (recommended — works from Visual Studio F5, VS Code F5, and `dotnet run`):**

```bash
dotnet user-secrets set "InventoryApi:ApiKey" "<your key>" --project src/InventoryAggregation.Api
```

The id is committed in the project file (`UserSecretsId`); the values live per-machine under
`%USERPROFILE%` and are never committed. The app loads them only in the Development environment,
so they can never leak into a production build. Note the colon-form key: it must sit under the
`InventoryApi` section for options binding to see it (JSON config keys are used verbatim).

Verify with:

```bash
dotnet user-secrets list --project src/InventoryAggregation.Api
```

**From the command line** (PowerShell):

```powershell
$env:InventoryApi__ApiKey = "<your key>"
dotnet run --project src/InventoryAggregation.Api
```

**With VS Code (F5):** create a `.env` file at the repo root (already gitignored) and press F5 —
the launch config loads it via `envFile`:

```
InventoryApi__BaseUrl=https://stg.prologmobile.com
InventoryApi__ApiKey=<your key>
```

| Key | Default | Meaning |
|---|---|---|
| `InventoryApi__BaseUrl` | — | Upstream base URL. Absolute `http(s)`; validated at startup. |
| `InventoryApi__ApiKey` | — | **Required.** Sent as the `x-api-key` header on every request. |
| `InventoryApi__PageSize` | `25` | Records per page. The upstream accepts 1–25. |
| `InventoryApi__MaxPages` | `1000` | Safety cap on full pages; hitting it produces a loud warning, not silent truncation. |
| `InventoryApi__MaxRetries` | `3` | Retries per page request for transient failures (429 / 5xx / transport). |
| `InventoryApi__InitialRetryDelayMs` | `500` | Base delay for exponential backoff. |
| `InventoryApi__MaxRetryDelayMs` | `5000` | Cap on the growing backoff delay. |
| `InventoryApi__MaxRetryAfterMs` | `30000` | Cap on an upstream-supplied `Retry-After`; a lying header cannot hang the client. |
| `InventoryApi__MinRequestIntervalMs` | `2000` | Proactive pacing: consecutive requests stay at least this far apart, keeping one fetch under the upstream's 5 req / 10 s budget instead of leaning on 429s to teach us. Set to `0` in tests. |
| `InventoryApi__HttpTimeoutSeconds` | `15` | Per-request timeout. Validated at startup (≤ 0 would throw on every request). |

Invalid combinations fail **at startup**, not as an unhandled 500 on the first request.

## Response shape

```json
{
  "generatedAt": "2026-12-07T08:00:00Z",
  "recordsFetchedRaw": 160,
  "uniqueRecords": 157,
  "upstreamReportedTotal": 157,
  "warnings": [],
  "categories": [
    {
      "category": "Electronics",
      "totalInventoryValue": 1234.56,
      "availableRecordCount": 42,
      "mostRecentlyUpdated": { "id": 1001, "name": "Widget", "lastUpdated": "..." },
      "items": [ { "id": 1001, "name": "Widget", "price": 9.5, "quantity": 2, "lastUpdated": "..." } ]
    }
  ]
}
```

`recordsFetchedRaw` counts every record received (page boundaries overlap, so records repeat);
`uniqueRecords` is the de-duplicated count. `warnings` carries human-readable notes on anything
unusual — overlapping ids, an id-less record seen twice at a page edge, a completeness mismatch
between our count and the upstream's claimed total, or hitting the safety cap. A clean run leaves
it empty; callers can always tell a problem apart from a normal finish.

Category labels are normalized for grouping (trimmed, case-insensitive) but displayed trimmed in
their original casing — upstream data is irregular by design, and the app layer absorbs that.

Upstream failures surface as `502` Problem+JSON with a generic title; upstream detail (status
codes, body fragments) stays server-side in the logs and never reaches callers.

## Resilience model

The SDK's retry taxonomy, per page request:

- **429 / 5xx** — the upstream's state (overloaded or broken right now): back off exponentially
  with jitter and retry, honoring `Retry-After` when offered (both the seconds and HTTP-date
  forms), capped by `MaxRetryAfterMs`.
- **Transport failure / timeout** — unknown state, but this is a GET and GETs are idempotent:
  repeating is safe.
- **Other 4xx** — our request is the problem; same bytes in, same answer out: fail fast, no retry.
- **Cancellation** — never retried; it propagates to the caller.

Termination of the page loop trusts only what the upstream cannot lie about: an **empty page** or a
**short page** (fewer records than requested) stops it. The reported total is cross-checked
afterwards, never consumed blindly — an under-reporting upstream would otherwise silently truncate
the fetch.

## Testing

Each project fakes at its own wall:

- `tests/PrologMobile.API.Tests` — consumption logic over a scripted `HttpMessageHandler`:
  termination design, de-duplication of overlapping page boundaries (keyed by id, unkeyed by
  content), the retry taxonomy, pacing, Retry-After forms, timeouts. No network.
- `tests/InventoryAggregation.Tests` — endpoint tests through the real host
  (`WebApplicationFactory`, configured per test via `UseSetting`): a deterministic upstream
  failure → 502, an invalid setting → startup failure, and one successful end-to-end run against a
  local `HttpListener` serving real JSON on a loopback port.
