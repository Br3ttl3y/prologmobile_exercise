using PrologMobile.API.Exceptions;
using PrologMobile.API.Models;
namespace PrologMobile.API;

/// <summary>
/// The contract the rest of the application codes against: everything needed to pull
/// inventory records from upstream, with no HTTP details leaking out.
/// (The "repository face" of the vendor SDK — aggregation depends only on this.)
/// </summary>
public interface IInventoryApiClient
{
    /// <summary>
    /// Fetches every record from the paginated upstream API and returns them de-duplicated,
    /// along with completeness metadata. Throws <see cref="InventoryApiException"/> when the
    /// upstream cannot deliver a usable dataset; cancellation propagates as
    /// <see cref="OperationCanceledException"/> (caller-gone is not an upstream failure).
    /// </summary>
    Task<InventoryDataset> FetchAllAsync(CancellationToken cancellationToken = default);
}
