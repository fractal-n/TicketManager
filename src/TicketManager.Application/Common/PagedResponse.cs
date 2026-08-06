namespace TicketManager.Application.Common;

/// <summary>A page of results. Every list response is enveloped in this shape.</summary>
/// <param name="Items">The rows on this page.</param>
/// <param name="Page">1-based index of the page returned.</param>
/// <param name="PageSize">
/// The page size in effect. On the responses that are enveloped but not paged, this is the number of
/// items returned rather than a limit.
/// </param>
/// <param name="TotalCount">
/// How many rows matched in total, before paging — not the length of <c>items</c>. The number of
/// pages is this divided by <c>pageSize</c>, rounded up.
/// </param>
public sealed record PagedResponse<T>(
    IReadOnlyList<T> Items,
    int Page,
    int PageSize,
    int TotalCount
);
