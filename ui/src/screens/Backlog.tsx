import { useEffect, useState } from "react";
import { useSearchParams } from "react-router-dom";
import { api } from "../api/client";
import type {
  IssuePriority,
  IssueSearchQuery,
  IssueSort,
  IssueStatus,
  IssueSummary,
  IssueType,
} from "../api/types";
import { useAuth } from "../auth/AuthContext";
import { PRIORITIES, STATUSES, TYPES, statusLabel } from "../domain/workflow";
import { IssueTable } from "../ui/IssueTable";

const PAGE_SIZE = 10;

export function Backlog() {
  const { users } = useAuth();
  const [parameters, setParameters] = useSearchParams();
  const [items, setItems] = useState<IssueSummary[]>([]);
  const [total, setTotal] = useState(0);
  const [error, setError] = useState<string | null>(null);

  // Guarded because the query string is user-typed. Without it ?page=abc puts NaN in the request and
  // "Showing NaN-NaN of 12" on the screen, which reads as a broken app rather than a bad URL.
  const requested = Number(parameters.get("page"));
  const page = Number.isInteger(requested) && requested > 0 ? requested : 1;

  useEffect(() => {
    // Built from what is actually set. Sending a filter empty is a 400 on this API, not "no filter",
    // so an unset select must contribute no parameter at all. -> api/client.ts, queryString.
    const query: IssueSearchQuery = {
      q: parameters.get("q") ?? undefined,
      type: (parameters.get("type") as IssueType | null) ?? undefined,
      status: (parameters.get("status") as IssueStatus | null) ?? undefined,
      assigneeId: parameters.get("assigneeId") ?? undefined,
      priority: (parameters.get("priority") as IssuePriority | null) ?? undefined,
      sort: (parameters.get("sort") as IssueSort | null) ?? undefined,
      page,
      pageSize: PAGE_SIZE,
    };

    let cancelled = false;
    setError(null);

    api
      .searchIssues(query)
      .then((result) => {
        if (cancelled) return;
        setItems(result.items);
        setTotal(result.totalCount);
      })
      .catch((failure: unknown) => {
        if (cancelled) return;
        setError(failure instanceof Error ? failure.message : String(failure));
      });

    return () => {
      cancelled = true;
    };
  }, [parameters, page]);

  // Any filter change resets to page 1: keeping the page number across a narrower filter lands the
  // reader on an empty page and reads as no results.
  function setFilter(name: string, value: string) {
    const next = new URLSearchParams(parameters);
    if (value === "") {
      next.delete(name);
    } else {
      next.set(name, value);
    }
    next.delete("page");
    setParameters(next);
  }

  function goToPage(target: number) {
    const next = new URLSearchParams(parameters);
    next.set("page", String(target));
    setParameters(next);
  }

  const first = total === 0 ? 0 : (page - 1) * PAGE_SIZE + 1;
  const last = Math.min(page * PAGE_SIZE, total);
  const lastPage = Math.max(1, Math.ceil(total / PAGE_SIZE));

  return (
    <>
      <div className="page-header">
        <div>
          <h1>Backlog</h1>
          <p>
            Ordered by creation date. Importance is expressed through Priority rather than position
            - there is no manual ranking.
          </p>
        </div>
      </div>

      <div className="toolbar">
        <select
          aria-label="Filter by status"
          value={parameters.get("status") ?? ""}
          onChange={(event) => setFilter("status", event.target.value)}
        >
          <option value="">All statuses</option>
          {STATUSES.map((option) => (
            <option key={option} value={option}>
              {statusLabel(option)}
            </option>
          ))}
        </select>

        <select
          aria-label="Filter by type"
          value={parameters.get("type") ?? ""}
          onChange={(event) => setFilter("type", event.target.value)}
        >
          <option value="">All types</option>
          {TYPES.map((option) => (
            <option key={option} value={option}>
              {option}
            </option>
          ))}
        </select>

        <select
          aria-label="Filter by assignee"
          value={parameters.get("assigneeId") ?? ""}
          onChange={(event) => setFilter("assigneeId", event.target.value)}
        >
          <option value="">All assignees</option>
          {users.map((candidate) => (
            <option key={candidate.id} value={candidate.id}>
              {candidate.displayName}
            </option>
          ))}
          <option value="unassigned">Unassigned</option>
        </select>

        <select
          aria-label="Filter by priority"
          value={parameters.get("priority") ?? ""}
          onChange={(event) => setFilter("priority", event.target.value)}
        >
          <option value="">All priorities</option>
          {PRIORITIES.map((option) => (
            <option key={option} value={option}>
              {option}
            </option>
          ))}
        </select>

        <select
          aria-label="Sort by"
          value={parameters.get("sort") ?? ""}
          onChange={(event) => setFilter("sort", event.target.value)}
        >
          <option value="">Newest first</option>
          <option value="Oldest">Oldest first</option>
          <option value="Priority">Priority</option>
        </select>

        <button className="btn btn-subtle" onClick={() => setParameters(new URLSearchParams())}>
          Clear filters
        </button>
      </div>

      {error !== null && <div className="error">{error}</div>}

      <div className="panel">
        <IssueTable items={items} users={users} />

        <div className="pager">
          <span data-testid="pager-range">
            Showing {first}&ndash;{last} of {total}
          </span>
          <span className="spacer" />
          <button className="btn" disabled={page <= 1} onClick={() => goToPage(page - 1)}>
            Previous
          </button>
          <button className="btn" disabled={page >= lastPage} onClick={() => goToPage(page + 1)}>
            Next
          </button>
        </div>
      </div>
    </>
  );
}
