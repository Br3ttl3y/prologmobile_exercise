namespace PrologMobile.API.Models;

/// <summary>The result of a full upstream fetch, including completeness metadata.</summary>
/// <param name="Records">All unique records (by id), in stable id order. Records with no usable id sort first (their Id is 0).</param>
/// <param name="RawFetchedCount">Total records received from upstream, duplicates included — raw vs. unique is what makes the de-duplication visible to callers.</param>
/// <param name="ReportedTotalRecords">The latest totalRecords value the upstream envelope claimed, if it ever made one.</param>
/// <param name="PagesFetched">How many pages were actually fetched.</param>
/// <param name="Warnings">Human-readable notes on anything unusual: duplicate ids, safety cap reached, count mismatches. May be empty when nothing noteworthy happened.</param>
public sealed record InventoryDataset(
    IReadOnlyList<InventoryRecord> Records,
    int RawFetchedCount,
    int? ReportedTotalRecords,
    int PagesFetched,
    IReadOnlyList<string> Warnings);
