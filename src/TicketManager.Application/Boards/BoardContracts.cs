using TicketManager.Application.Issues;
using TicketManager.Domain.Issues;

namespace TicketManager.Application.Boards;

// No count field. It would be a second source for Items.Count, and the two can only ever agree or be
// a bug - the mockup's column badge is the array's length.

/// <summary>One column of the board: a status and the issues sitting in it.</summary>
/// <remarks>The column's count is the length of <c>items</c>; there is no separate count field.</remarks>
public sealed record BoardColumn(IssueStatus Status, IReadOnlyList<IssueSummary> Items);

// Deliberately NOT a PagedResponse. The envelope in docs/architecture.md § Contracts is the shape
// every LIST response takes; a board is columns, and wrapping it would put a page number on something
// with no single sequence to page through.

/// <summary>A project's board, as columns rather than a paged list.</summary>
/// <remarks>
/// One column per status in workflow order, every column present even when empty, each ordered oldest
/// first. Returns the whole board — there is no paging and no filtering here.
/// </remarks>
public sealed record BoardResponse(string ProjectKey, IReadOnlyList<BoardColumn> Columns);
