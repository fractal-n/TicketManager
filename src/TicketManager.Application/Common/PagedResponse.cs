namespace TicketManager.Application.Common;

/// <summary>A page of results. Every list response is enveloped in this shape.</summary>
public sealed record PagedResponse<T>(
    IReadOnlyList<T> Items,
    int Page,
    int PageSize,
    int TotalCount
);
