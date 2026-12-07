using System.Text.Json.Serialization;
using PrologMobile.API.Infrastructure;

namespace PrologMobile.API.Models;

/// <summary>
/// One page of records plus the pagination envelope from the upstream API.
/// Every field is nullable because the envelope is not guaranteed to be present
/// or consistent on every response — the client treats missing metadata as "absent",
/// never as zero.
/// </summary>
public sealed class RecordsPage
{
    /// <summary>The page's records. An absent key deserializes to the empty list, and <see cref="RequestAdapter.Parse"/> normalizes an explicit null to it as well.</summary>
    [JsonPropertyName("records")]
    public List<InventoryRecord> Records { get; set; } = [];

    /// <summary>Upstream's claim of how many unique records exist in total. Unverified — used only as a cross-check.</summary>
    [JsonPropertyName("totalRecords")]
    public int? TotalRecords { get; set; }

    /// <summary>Upstream's claim of the page count. Weakest signal in the envelope; not used for loop control.</summary>
    [JsonPropertyName("totalPages")]
    public int? TotalPages { get; set; }
}
