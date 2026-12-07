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

    /// <summary>Records without a usable id: kept verbatim, never de-duplicated.</summary>
    public List<InventoryRecord> UnkeyedRecords { get; } = [];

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

    /// <summary>Total unique records collected so far (keyed + unkeyed).</summary>
    public int UniqueCount => KeyedRecords.Count + UnkeyedRecords.Count;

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

    /// <summary>Finalizes the fetch into the immutable dataset, in stable id order.</summary>
    internal InventoryDataset Build()
    {
        var records = KeyedRecords.Values
            .Concat(UnkeyedRecords)
            .OrderBy(r => r.Id)
            .ToList();

        return new InventoryDataset(records, RawFetchedCount, ReportedTotalRecords, PagesFetched, Warnings);
    }
}
