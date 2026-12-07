using System.Globalization;
using PrologMobile.API.Models;
namespace PrologMobile.API.Infrastructure;

/// <summary>
/// The mutable context shared by the template steps while a dataset is being fetched, and the
/// builder that turns it into the final immutable <see cref="InventoryDataset"/>.
/// </summary>
public sealed class InventoryDatasetBuilder
{
    /// <summary>Records keyed by id — page boundaries overlap, so ids repeat across pages.</summary>
    public Dictionary<long, InventoryRecord> KeyedRecords { get; } = new();

    /// <summary>Ids seen more than once — reported at the end so the overlap is visible, not hidden.</summary>
    public SortedSet<long> DuplicateIds { get; } = new();

    /// <summary>Human-readable notes on anything unusual.</summary>
    public List<string> Warnings { get; } = [];

    /// <summary>Total records received from upstream, duplicates included.</summary>
    public int RawFetchedCount { get; private set; }

    /// <summary>Pages successfully fetched so far.</summary>
    public int PagesFetched { get; private set; }

    /// <summary>The latest total the upstream envelope claimed, if it ever made one.</summary>
    public int? ReportedTotalRecords { get; private set; }

    /// <summary>Extra copies of id-less records dropped as content duplicates (page boundaries overlap).</summary>
    public int UnkeyedDuplicateCount { get; private set; }

    /// <summary>Total unique records collected so far (keyed + unkeyed).</summary>
    public int UniqueCount => KeyedRecords.Count + _unkeyedRecords.Count;

    // Id-less records are de-duplicated by content: without an id there is no other identity to
    // merge on, and page boundaries overlap, so the same record can arrive at two page edges.
    private readonly Dictionary<string, InventoryRecord> _unkeyedRecords = new(StringComparer.Ordinal);

    /// <summary>
    /// Adds a record that has no usable id (id ≤ 0). A content duplicate — same name, category,
    /// price and quantity seen again at an overlapping page edge — is dropped; a newer copy of the
    /// same content wins (the same merge rule as keyed records). Returns true if this was the first
    /// copy seen.
    /// </summary>
    public bool TryAddUnkeyed(InventoryRecord record)
    {
        var key = UnkeyedKey(record);
        if (_unkeyedRecords.TryGetValue(key, out var existing))
        {
            UnkeyedDuplicateCount++;
            if (PreferNewer(record, existing))
                _unkeyedRecords[key] = record;
            return false;
        }

        _unkeyedRecords.Add(key, record);
        return true;
    }

    /// <summary>Bookkeeping for one successfully fetched page: raw count, latest total claim, pages fetched.</summary>
    internal void NoteFetchedPage(RecordsPage page)
    {
        RawFetchedCount += page.Records.Count;
        if (page.TotalRecords is int claimed)
            ReportedTotalRecords = claimed;
        PagesFetched++;
    }

    /// <summary>Marks a duplicate id as seen more than once.</summary>
    internal void NoteDuplicate(long id) => DuplicateIds.Add(id);

    /// <summary>Finalizes the fetch into the immutable dataset, in stable id order (id-less records sort first — their Id is 0).</summary>
    internal InventoryDataset Build()
    {
        var records = KeyedRecords.Values
            .Concat(_unkeyedRecords.Values)
            .OrderBy(r => r.Id)
            .ToList();

        return new InventoryDataset(records, RawFetchedCount, ReportedTotalRecords, PagesFetched, Warnings);
    }

    /// <summary>A duplicate wins only if it has a timestamp and the existing record doesn't, or its timestamp is newer.</summary>
    internal static bool PreferNewer(InventoryRecord candidate, InventoryRecord existing)
        => candidate.LastUpdated is not null &&
           (existing.LastUpdated is null || candidate.LastUpdated > existing.LastUpdated);

    /// <summary>
    /// Content identity for records without a usable id: name, category, price and quantity — the
    /// fields that make two records distinguishable. lastUpdated is intentionally excluded: it is a
    /// version signal (as it is for keyed records), not part of the identity. NUL separators keep
    /// arbitrary field values from colliding with each other.
    /// </summary>
    private static string UnkeyedKey(InventoryRecord record) =>
        string.Join('\u0000', record.Name, record.Category,
            record.Price.ToString(CultureInfo.InvariantCulture), record.Quantity);
}
