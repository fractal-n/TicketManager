using TicketManager.Application.Issues;
using TicketManager.Domain.Issues;

namespace TicketManager.Application.Boards;

/// <summary>One column of the board: a status and the issues sitting in it.</summary>
/// <remarks>
/// No count field. It would be a second source for <c>Items.Count</c>, and the two can only ever
/// agree or be a bug — the mockup's column badge is the array's length.
/// </remarks>
public sealed record BoardColumn(IssueStatus Status, IReadOnlyList<IssueSummary> Items);

/// <summary>
/// A project's board: one column per status, in workflow order, each ordered by <c>CreatedAt</c> then
/// <c>Id</c>.
/// </summary>
/// <remarks>
/// Deliberately <b>not</b> a <c>PagedResponse</c>. The envelope in docs/architecture.md § Contracts is
/// the shape every <i>list</i> response takes; a board is columns, and wrapping it would put a page
/// number on something with no single sequence to page through.
/// </remarks>
public sealed record BoardResponse(string ProjectKey, IReadOnlyList<BoardColumn> Columns);
