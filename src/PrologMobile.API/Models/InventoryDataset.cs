namespace PrologMobile.API.Models;

/// <summary>The result of a full upstream fetch, including completeness metadata.</summary>
public sealed record InventoryDataset(
    /// <summary>All unique records (by id), in stable id order. Records with no usable id sort first (their Id is 0).</summary>
    IReadOnlyList<InventoryRecord> Records,

    /// <summary>Total records received from upstream, duplicates included — raw vs. unique is what makes the de-duplication visible to callers.</summary>
    int RawFetchedCount,

    /// <summary>The latest totalRecords value the upstream envelope claimed, if it ever made one.</summary>
    int? ReportedTotalRecords,

    /// <summary>How many pages were actually fetched.</summary>
    int PagesFetched,

    /// <summary>Human-readable notes on anything unusual: duplicate ids, safety cap reached, count mismatches. May be empty when nothing noteworthy happened.</summary>
    IReadOnlyList<string> Warnings);
