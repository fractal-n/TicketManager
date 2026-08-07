using TicketManager.Application.Issues;
using TicketManager.Domain.Issues;

namespace TicketManager.Application.Boards;

/// <summary>One column of the board: a status and the issues sitting in it.</summary>
/// <remarks>The column's count is the length of <c>items</c>; there is no separate count field.</remarks>
public sealed record BoardColumn(IssueStatus Status, IReadOnlyList<IssueSummary> Items);

// Not a PagedResponse - a board has no single sequence to page through. -> docs/architecture.md § Contracts.

/// <summary>A project's board, as columns rather than a paged list.</summary>
/// <remarks>
/// One column per status in workflow order, every column present even when empty, each ordered oldest
/// first. Returns the whole board — there is no paging and no filtering here.
/// </remarks>
public sealed record BoardResponse(string ProjectKey, IReadOnlyList<BoardColumn> Columns);
